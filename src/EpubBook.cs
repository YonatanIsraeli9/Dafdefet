using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Dafdefet
{
    sealed class Chapter
    {
        public string Path;
        public string Title;
    }

    sealed class ContentsEntry
    {
        public int Chapter;
        public string Anchor;
        public string Title;
        public int Depth;
    }

    sealed class EpubBook : IDisposable
    {
        public string Title { get; private set; }
        public string Author { get; private set; }
        public bool IsRtl { get; private set; }
        public IList<Chapter> Chapters { get; private set; }
        public IList<ContentsEntry> Contents { get; private set; }

        private readonly ZipArchive archive;
        private readonly string cover;
        private readonly object archiveLock = new object();

        private sealed class Item
        {
            public string Id, Path, Type, Properties;
        }

        public EpubBook(string file)
        {
            archive = ZipFile.OpenRead(file);
            try
            {
                var container = ReadXml("META-INF/container.xml");
                var packageFile = Resolve("", Attribute(Find(container, "rootfile"), "full-path"));
                var package = ReadXml(packageFile);
                var metadata = Find(package, "metadata");
                var spine = Find(package, "spine");
                Title = Value(Find(metadata, "title"));
                if (Title.Length == 0) Title = System.IO.Path.GetFileNameWithoutExtension(file);
                Author = string.Join(", ", Children(metadata, "creator").Select(Value).Where(value => value.Length > 0));
                var language = Value(Find(metadata, "language")).Split('-', '_')[0].ToLowerInvariant();
                IsRtl = new[] { "he", "iw", "ar", "fa", "ur", "yi", "ps", "dv" }.Contains(language)
                    || Attribute(spine, "page-progression-direction") == "rtl";
                var items = Children(Find(package, "manifest"), "item").Select(e => new Item
                {
                    Id = Attribute(e, "id"), Path = Resolve(packageFile, Attribute(e, "href")),
                    Type = Attribute(e, "media-type"), Properties = Attribute(e, "properties")
                }).Where(item => item.Path != null).ToList();
                var lookup = items.GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.First());
                var order = Children(spine, "itemref").Select(reference => Attribute(reference, "idref"))
                    .Where(lookup.ContainsKey).Select(id => lookup[id])
                    .Where(item => item.Type == "application/xhtml+xml" || item.Type == "text/html")
                    .Where(item => archive.GetEntry(item.Path) != null).ToList();
                if (order.Count == 0) throw new InvalidDataException("לא נמצאו פרקים קריאים בספר EPUB.");
                Chapters = order.Select((item, i) => new Chapter { Path = item.Path, Title = "פרק " + (i + 1) }).ToList();
                Contents = new List<ContentsEntry>();
                var nav = items.FirstOrDefault(item => HasProperty(item, "nav"));
                var ncx = items.FirstOrDefault(item => item.Id == Attribute(spine, "toc") || item.Type == "application/x-dtbncx+xml");
                if (nav != null) TryReadNavigation(nav.Path, false);
                if (Contents.Count == 0 && ncx != null) TryReadNavigation(ncx.Path, true);
                var namedChapters = new HashSet<int>();
                foreach (var entry in Contents)
                    if (namedChapters.Add(entry.Chapter)) Chapters[entry.Chapter].Title = entry.Title;
                if (Contents.Count == 0)
                    for (var i = 0; i < Chapters.Count; i++)
                        Contents.Add(new ContentsEntry { Chapter = i, Title = Chapters[i].Title });

                var coverId = Children(metadata, "meta").FirstOrDefault(node => Attribute(node, "name") == "cover");
                var image = items.FirstOrDefault(item => HasProperty(item, "cover-image")) ??
                    items.FirstOrDefault(item => item.Id == Attribute(coverId, "content"));
                var coverReference = Children(Find(package, "guide"), "reference")
                    .FirstOrDefault(node => Attribute(node, "type").Split(' ').Contains("cover"));
                var coverPage = coverReference == null ? null : Resolve(packageFile, Attribute(coverReference, "href"));
                cover = (image == null ? null : CoverAsset(image.Path, image.Type)) ?? CoverAsset(coverPage, null);
            }
            catch
            {
                archive.Dispose();
                throw;
            }
        }

        private string CoverAsset(string path, string type)
        {
            if (path == null) return null;
            if (type != null && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
                !type.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase)) return path;
            var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (new[] { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tiff", ".webp" }.Contains(extension)) return path;
            try
            {
                var document = ReadXml(path);
                var image = document.Descendants().FirstOrDefault(element =>
                    element.Name.LocalName == "img" || element.Name.LocalName == "image");
                if (image == null) return null;
                var address = Attribute(image, "src");
                return Resolve(path, address.Length == 0 ? Attribute(image, "href") : address);
            }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (XmlException) { return null; }
        }

        public int IndexOf(string path)
        {
            for (var i = 0; i < Chapters.Count; i++)
                if (Chapters[i].Path == path) return i;
            return -1;
        }

        private void TryReadNavigation(string path, bool ncx)
        {
            XDocument xml;
            try { xml = ReadXml(path); }
            catch (IOException) { return; }
            catch (XmlException) { return; }
            if (ncx)
            {
                var map = Find(xml, "navMap");
                if (map == null) return;
                foreach (var node in map.Descendants().Where(e => e.Name.LocalName == "navPoint"))
                    AddContents(path, Attribute(Find(node, "content"), "src"), Value(Find(Find(node, "navLabel"), "text")),
                        node.Ancestors().Count(e => e.Name.LocalName == "navPoint"));
            }
            else
            {
                var nav = xml.Descendants().FirstOrDefault(e => e.Name.LocalName == "nav" &&
                    (Attribute(e, "type").Split(' ').Contains("toc") || Attribute(e, "role") == "doc-toc"));
                if (nav == null) return;
                foreach (var link in nav.Descendants().Where(e => e.Name.LocalName == "a"))
                    AddContents(path, Attribute(link, "href"), Value(link),
                        Math.Max(0, link.Ancestors().TakeWhile(e => e != nav).Count(e => e.Name.LocalName == "ol") - 1));
            }
        }

        private void AddContents(string file, string href, string title, int depth)
        {
            var chapter = IndexOf(Resolve(file, href));
            if (chapter >= 0 && title.Length > 0)
                Contents.Add(new ContentsEntry { Chapter = chapter, Title = title, Anchor = Fragment(href), Depth = Math.Min(depth, 5) });
        }

        public XElement ReadChapter(int index)
        {
            var document = ReadXml(Chapters[index].Path);
            var body = Find(document, "body");
            if (body == null) throw new InvalidDataException("לא נמצא טקסט בפרק זה.");
            return body;
        }

        public byte[] ReadCover()
        {
            return ReadImage(cover, 16 * 1024 * 1024);
        }

        public byte[] ReadImage(string path, int limit = 24 * 1024 * 1024)
        {
            if (path == null) return null;
            lock (archiveLock)
            {
                var entry = archive.GetEntry(path);
                if (entry == null || entry.Length > limit) return null;
                using (var input = entry.Open())
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[16384];
                    int length;
                    while ((length = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (output.Length + length > limit) return null;
                        output.Write(buffer, 0, length);
                    }
                    return output.ToArray();
                }
            }
        }

        private XDocument ReadXml(string path)
        {
            var bytes = ReadImage(path, 16 * 1024 * 1024);
            if (bytes == null) throw new InvalidDataException("חסר רכיב בקובץ EPUB, או שהרכיב גדול מדי.");
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 20 * 1024 * 1024
            };
            using (var input = new MemoryStream(bytes))
            {
                try
                {
                    using (var reader = XmlReader.Create(input, settings))
                        return LoadXml(reader);
                }
                catch (XmlException)
                {
                    input.Position = 0;
                    using (var reader = new StreamReader(input, Encoding.UTF8, true))
                    {
                        var contents = Regex.Replace(reader.ReadToEnd(),
                            @"&([A-Za-z][A-Za-z0-9]{1,31});", match =>
                            {
                                var entity = match.Groups[1].Value;
                                if (new[] { "amp", "lt", "gt", "quot", "apos" }.Contains(entity)) return match.Value;
                                var decoded = System.Net.WebUtility.HtmlDecode(match.Value);
                                return string.Concat(decoded.Select(character => "&#" + (int)character + ";"));
                            });
                        using (var normalized = XmlReader.Create(new StringReader(contents), settings))
                            return LoadXml(normalized);
                    }
                }
            }
        }

        private static XDocument LoadXml(XmlReader reader)
        {
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        public static string Fragment(string href)
        {
            var index = href.IndexOf('#');
            return index < 0 ? "" : Uri.UnescapeDataString(href.Substring(index + 1));
        }

        public static string Resolve(string file, string href)
        {
            if (string.IsNullOrWhiteSpace(href)) return null;
            var address = href.Split('#', '?')[0];
            if (address.Length == 0) return file;
            if (address.StartsWith("/") || address.Contains("\\") || Uri.IsWellFormedUriString(address, UriKind.Absolute))
                return null;
            var lastSlash = file.LastIndexOf('/');
            var parts = new List<string>();
            foreach (var encoded in (file.Substring(0, lastSlash + 1) + address).Split('/'))
            {
                var part = Uri.UnescapeDataString(encoded);
                if (part.Contains("/") || part.Contains("\\") || part.Contains(":")) return null;
                if (part.Length == 0 || part == ".") continue;
                if (part == "..")
                {
                    if (parts.Count == 0) return null;
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(part);
            }
            return string.Join("/", parts);
        }

        private static bool HasProperty(Item item, string property) { return item.Properties.Split(' ').Contains(property); }
        private static string Value(XElement node) { return node == null ? "" : node.Value.Trim(); }
        private static XElement Find(XContainer node, string name)
        {
            return node == null ? null : node.Descendants().FirstOrDefault(e => e.Name.LocalName == name);
        }
        private static IEnumerable<XElement> Children(XElement node, string name)
        {
            return node == null ? Enumerable.Empty<XElement>() : node.Elements().Where(e => e.Name.LocalName == name);
        }
        public static string Attribute(XElement node, string name)
        {
            var attribute = node == null ? null : node.Attributes().FirstOrDefault(a => a.Name.LocalName == name);
            return attribute == null ? "" : attribute.Value;
        }
        public void Dispose()
        {
            lock (archiveLock) archive.Dispose();
        }
    }
}
