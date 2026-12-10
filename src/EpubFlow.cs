using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace Dafdefet
{
    sealed class EpubFlow
    {
        private static readonly Regex spaces = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex strongLetter = new Regex(@"[\p{L}]", RegexOptions.Compiled);
        private static readonly Regex rtlLetter = new Regex(@"[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufefc]", RegexOptions.Compiled);
        private static readonly HashSet<string> ignored = new HashSet<string>
        {
            "script", "style", "iframe", "object", "embed", "audio", "video", "canvas", "input", "button"
        };
        private static readonly HashSet<string> containers = new HashSet<string>
        {
            "div", "section", "article", "aside", "main", "blockquote", "figure", "header", "footer",
            "table", "thead", "tbody", "tfoot", "tr", "td", "th", "dl"
        };
        private static readonly HashSet<string> paragraphs = new HashSet<string>
        {
            "p", "h1", "h2", "h3", "h4", "h5", "h6", "pre", "dt", "dd", "figcaption", "address"
        };

        private readonly EpubBook book;
        private readonly string file;
        private readonly Action<string> navigate;
        private readonly Action<Image, BitmapSource> showImage;
        private readonly Preferences prefs;
        private readonly List<Image> illustrations = new List<Image>();
        private readonly List<Tuple<Paragraph, double>> headings = new List<Tuple<Paragraph, double>>();
        private readonly Brush accent;
        private readonly bool rtl;
        public FlowDocument Document { get; private set; }
        public Dictionary<string, FrameworkContentElement> Anchors { get; private set; }
        public bool HasIllustrations { get { return illustrations.Count != 0; } }
        public bool IsHighlighted { get; set; }

        public EpubFlow(EpubBook book, int index, XElement body, Preferences prefs, Brush paperText, Brush accent,
            Action<string> navigate, Action<Image, BitmapSource> showImage = null)
        {
            this.book = book;
            this.file = book.Chapters[index].Path;
            this.prefs = prefs;
            this.accent = accent;
            this.navigate = navigate;
            this.showImage = showImage;
            rtl = Direction(body, book.IsRtl);
            Anchors = new Dictionary<string, FrameworkContentElement>(StringComparer.Ordinal);
            Document = new FlowDocument
            {
                FontSize = prefs.TextSize, FontFamily = new FontFamily(prefs.Font), Foreground = paperText,
                LineHeight = prefs.TextSize * prefs.LineSpacing, LineStackingStrategy = LineStackingStrategy.MaxHeight,
                PagePadding = new Thickness(35, 25, 35, 35), ColumnWidth = double.PositiveInfinity,
                FlowDirection = Flow(rtl), TextAlignment = TextAlignment.Left
            };
            AddBlocks(Document.Blocks, body.Nodes(), rtl);
        }

        public static bool IsHidden(XElement element)
        {
            var style = EpubBook.Attribute(element, "style").Replace(" ", "").ToLowerInvariant();
            return ignored.Contains(element.Name.LocalName) || element.Attribute("hidden") != null ||
                style.Contains("display:none") || style.Contains("visibility:hidden");
        }

        private bool Direction(XElement node, bool fallback)
        {
            if (prefs.Direction != "auto") return prefs.Direction == "rtl";
            if (node != null)
            {
                var direction = EpubBook.Attribute(node, "dir").ToLowerInvariant();
                if (direction == "rtl") return true;
                if (direction == "ltr") return false;
                if (node.Name.LocalName == "body" && node.Parent != null)
                {
                    var parentDirection = EpubBook.Attribute(node.Parent, "dir").ToLowerInvariant();
                    if (parentDirection == "rtl") return true;
                    if (parentDirection == "ltr") return false;
                }
                var letter = strongLetter.Match(string.Concat(node.DescendantNodes().OfType<XText>()
                    .Where(t => !t.Ancestors().Any(IsHidden)).Take(24).Select(t => t.Value)));
                if (letter.Success) return rtlLetter.IsMatch(letter.Value);
            }
            return fallback;
        }

        private void AddBlocks(BlockCollection blocks, IEnumerable<XNode> nodes, bool inheritedRtl)
        {
            Paragraph loose = null;
            foreach (var node in nodes)
            {
                var element = node as XElement;
                var name = element == null ? "" : element.Name.LocalName.ToLowerInvariant();
                if (element != null && IsHidden(element)) continue;
                if (paragraphs.Contains(name))
                {
                    loose = null;
                    var direction = Direction(element, inheritedRtl);
                    var block = Paragraph(element, direction);
                    if (name.Length == 2 && name[0] == 'h' && char.IsDigit(name[1]))
                    {
                        block.FontWeight = FontWeights.Bold;
                        var scale = name == "h1" ? 1.55 : 1.26;
                        block.FontSize = prefs.TextSize * scale;
                        headings.Add(Tuple.Create(block, scale));
                        block.Margin = new Thickness(0, 17, 0, 10);
                        block.KeepWithNext = true;
                    }
                    if (name == "pre") block.FontFamily = new FontFamily("Consolas");
                    AddInlines(block.Inlines, element.Nodes(), direction, name == "pre");
                    blocks.Add(block);
                }
                else if (containers.Contains(name))
                {
                    loose = null;
                    var direction = EpubBook.Attribute(element, "dir").Length == 0 ? inheritedRtl : Direction(element, inheritedRtl);
                    var section = new Section { FlowDirection = Flow(direction) };
                    if (name == "blockquote")
                    {
                        section.Margin = new Thickness(18, 7, 18, 7);
                        section.FontStyle = FontStyles.Italic;
                    }
                    Anchor(element, section);
                    AddBlocks(section.Blocks, element.Nodes(), direction);
                    blocks.Add(section);
                }
                else if (name == "ul" || name == "ol")
                {
                    loose = null;
                    var list = new System.Windows.Documents.List
                    {
                        FlowDirection = Flow(inheritedRtl), MarkerStyle = name == "ol" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(15, 0, 15, 12)
                    };
                    Anchor(element, list);
                    foreach (var entry in element.Elements().Where(e => e.Name.LocalName == "li" && !IsHidden(e)))
                    {
                        var item = new ListItem();
                        Anchor(entry, item);
                        AddBlocks(item.Blocks, entry.Nodes(), inheritedRtl);
                        list.ListItems.Add(item);
                    }
                    blocks.Add(list);
                }
                else if (name == "hr")
                {
                    loose = null;
                    blocks.Add(new Paragraph(new Run("•  •  •")) { TextAlignment = TextAlignment.Center, Foreground = accent });
                }
                else if (element != null || (node is XText && !string.IsNullOrWhiteSpace(((XText)node).Value)))
                {
                    if (loose == null)
                    {
                        loose = Paragraph(null, inheritedRtl);
                        blocks.Add(loose);
                    }
                    AddInlines(loose.Inlines, new[] { node }, inheritedRtl, false);
                }
            }
        }

        private Paragraph Paragraph(XElement element, bool direction)
        {
            var block = new Paragraph
            {
                FlowDirection = Flow(direction), TextAlignment = TextAlignment.Left,
                Margin = new Thickness(0, 0, 0, 13)
            };
            Anchor(element, block);
            return block;
        }

        private void AddInlines(InlineCollection inlines, IEnumerable<XNode> nodes, bool inheritedRtl, bool pre)
        {
            foreach (var node in nodes)
            {
                var text = node as XText;
                if (text != null)
                {
                    var phrase = pre ? text.Value : spaces.Replace(text.Value, " ");
                    if (phrase == " " && inlines.FirstInline == null) continue;
                    if (phrase.Length > 0) inlines.Add(new Run(phrase));
                    continue;
                }
                var element = node as XElement;
                if (element == null || IsHidden(element)) continue;
                var name = element.Name.LocalName.ToLowerInvariant();
                if (name == "br")
                {
                    inlines.Add(new LineBreak());
                    continue;
                }
                if (name == "img" || name == "svg" || name == "image")
                {
                    var asset = name == "svg" ? element.Descendants().FirstOrDefault(e => e.Name.LocalName == "image") : element;
                    var source = EpubBook.Attribute(asset, name == "img" ? "src" : "href");
                    var alt = EpubBook.Attribute(asset, "alt");
                    var decodeWidth = prefs.TwoPages ? Math.Max(730, prefs.PageWidth) : prefs.PageWidth * 2;
                    var image = Image(book.ReadImage(EpubBook.Resolve(file, source)), Math.Min(1800, decodeWidth), downscaleOnly: true);
                    if (image != null)
                    {
                        var control = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                            FlowDirection = FlowDirection.LeftToRight,
                            MaxWidth = Math.Max(120, prefs.PageWidth - 115), MaxHeight = 620, ToolTip = alt };
                        if (showImage == null) control.Source = image;
                        else showImage(control, image);
                        illustrations.Add(control);
                        System.Windows.Automation.AutomationProperties.SetName(control, alt);
                        var inline = new InlineUIContainer(control);
                        Anchor(element, inline);
                        inlines.Add(inline);
                    }
                    else if (alt.Length > 0) inlines.Add(new Run(alt));
                    continue;
                }

                Span span;
                var href = EpubBook.Attribute(element, "href");
                if (name == "a" && EpubBook.Resolve(file, href) != null && href.Length > 0)
                {
                    var link = new Hyperlink { Foreground = accent, Cursor = System.Windows.Input.Cursors.Hand };
                    link.Click += delegate { navigate(href); };
                    span = link;
                }
                else span = new Span();
                if (name == "b" || name == "strong") span.FontWeight = FontWeights.Bold;
                if (name == "i" || name == "em" || name == "cite") span.FontStyle = FontStyles.Italic;
                if (name == "u") span.TextDecorations = TextDecorations.Underline;
                if (name == "sup") span.BaselineAlignment = BaselineAlignment.Superscript;
                if (name == "sub") span.BaselineAlignment = BaselineAlignment.Subscript;
                if (name == "code" || name == "kbd") span.FontFamily = new FontFamily("Consolas");
                var direction = EpubBook.Attribute(element, "dir").Length == 0 ? inheritedRtl : Direction(element, inheritedRtl);
                span.FlowDirection = Flow(direction);
                Anchor(element, span);
                AddInlines(span.Inlines, element.Nodes(), direction, pre);
                inlines.Add(span);
            }
        }

        private void Anchor(XElement element, FrameworkContentElement fragment)
        {
            var id = EpubBook.Attribute(element, "id");
            if (id.Length == 0) id = EpubBook.Attribute(element, "name");
            if (id.Length > 0 && !Anchors.ContainsKey(id)) Anchors.Add(id, fragment);
        }

        private static FlowDirection Flow(bool direction) { return direction ? FlowDirection.RightToLeft : FlowDirection.LeftToRight; }

        public void ApplyTypography()
        {
            if (Document.FontSize != prefs.TextSize)
            {
                Document.FontSize = prefs.TextSize;
                foreach (var heading in headings) heading.Item1.FontSize = prefs.TextSize * heading.Item2;
            }
            if (Document.FontFamily.Source != prefs.Font) Document.FontFamily = new FontFamily(prefs.Font);
            Document.LineHeight = prefs.TextSize * prefs.LineSpacing;
        }

        public void FitPageIllustrations(double width, double height)
        {
            foreach (var image in illustrations)
            {
                image.MaxWidth = Math.Max(60, Math.Min(prefs.PageWidth - 110, width));
                image.MaxHeight = Math.Max(75, Math.Min(620, height));
            }
        }

        public static BitmapImage Image(byte[] bytes, int width, bool downscaleOnly = false)
        {
            if (bytes == null) return null;
            try
            {
                // DecodePixelWidth also enlarges smaller sources. Keep inline icons at their native size.
                if (downscaleOnly)
                {
                    using (var metadata = new MemoryStream(bytes, false))
                    {
                        var frame = BitmapFrame.Create(metadata, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                        if (frame.PixelWidth <= width) width = 0;
                    }
                }
                using (var stream = new MemoryStream(bytes))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.DecodePixelWidth = width;
                    image.StreamSource = stream;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (NotSupportedException) { return null; }
            catch (FileFormatException) { return null; }
        }

        public static string SearchText(XElement body)
        {
            return spaces.Replace(string.Join(" ", body.DescendantNodes().OfType<XText>()
                .Where(text => !text.Ancestors().Any(IsHidden)).Select(text => text.Value)), " ").Trim();
        }
    }
}
