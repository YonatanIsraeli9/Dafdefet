using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Dafdefet
{
    public sealed class LibraryData
    {
        public List<Book> Books { get; set; }
        public List<string> Collections { get; set; }
        public Preferences Preferences { get; set; }
        public Dictionary<string, int> ReadingSeconds { get; set; }

        public LibraryData()
        {
            Books = new List<Book>();
            Collections = new List<string>();
            Preferences = new Preferences();
            ReadingSeconds = new Dictionary<string, int>();
        }
    }

    public sealed class Book
    {
        public string Id { get; set; }
        public string Format { get; set; }
        public string Title { get; set; }
        public string Author { get; set; }
        public string Collection { get; set; }
        public int Position { get; set; }
        public int Units { get; set; }
        public double Offset { get; set; }
        public double Horizontal { get; set; }
        public bool FullChapterOffset { get; set; }
        public DateTime Added { get; set; }
        public DateTime LastRead { get; set; }
        public List<Bookmark> Bookmarks { get; set; }
        public Book() { Bookmarks = new List<Bookmark>(); }
    }

    public sealed class Bookmark
    {
        public int Position { get; set; }
        public double Offset { get; set; }
        public double Horizontal { get; set; }
        public bool FullChapterOffset { get; set; }
        public string Label { get; set; }
    }

    public sealed class Preferences
    {
        public string Theme { get; set; }
        public string ShelfSort { get; set; }
        public string Font { get; set; }
        public string Direction { get; set; }
        public int TextSize { get; set; }
        public int PageWidth { get; set; }
        public double LineSpacing { get; set; }
        public bool BlueLightFilter { get; set; }
        public int? BlueLightLevel { get; set; }
        internal int FilterLevel { get { return Math.Max(0, Math.Min(3, BlueLightLevel ?? (BlueLightFilter ? 2 : 0))); } }
        public bool ContinuousEpub { get; set; }
        public bool ContinuousPdf { get; set; }
        public bool TwoPages { get; set; }
        public bool SimpleCovers { get; set; }

        public Preferences()
        {
            Theme = "light";
            ShelfSort = "recent";
            Font = "Segoe UI";
            Direction = "auto";
            TextSize = 22;
            PageWidth = 710;
            LineSpacing = 1.65;
        }
    }

    sealed class Library
    {
        private readonly string root;
        private readonly string state;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };

        public LibraryData Data { get; private set; }
        public bool Recovered { get; private set; }

        public Library(string root)
        {
            this.root = root;
            Directory.CreateDirectory(root);
            state = Path.Combine(root, "library.json");
            Data = Load(state);
            if (Data == null && File.Exists(state))
            {
                Data = Load(state + ".bak");
                File.Copy(state, state + ".damaged-" + DateTime.UtcNow.Ticks, false);
                Recovered = true;
            }
            if (Data == null) Data = new LibraryData();
        }

        private LibraryData Load(string path)
        {
            if (!File.Exists(path)) return null;
            try { return serializer.Deserialize<LibraryData>(File.ReadAllText(path)); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public void Save()
        {
            var temporary = state + ".tmp";
            File.WriteAllText(temporary, serializer.Serialize(Data), new UTF8Encoding(false));
            if (File.Exists(state)) File.Replace(temporary, state, state + ".bak");
            else File.Move(temporary, state);
        }

        public string BookPath(Book book) { return Path.Combine(root, book.Id + "." + book.Format.ToLowerInvariant()); }
        public string CoverPath(Book book) { return Path.Combine(root, book.Id + ".cover"); }

        public Book Import(string path)
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".epub" && extension != ".pdf") throw new InvalidDataException("אפשר לייבא קובצי EPUB ו־PDF בלבד.");
            using (var input = File.OpenRead(path))
            using (var hash = SHA256.Create())
            {
                var id = BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
                var known = Data.Books.FirstOrDefault(existing => existing.Id == id);
                if (known != null)
                {
                    if (!File.Exists(BookPath(known))) Copy(input, BookPath(known));
                    return known;
                }

                var book = new Book
                {
                    Id = id, Title = Path.GetFileNameWithoutExtension(path), Format = extension.Substring(1).ToUpperInvariant(),
                    Author = "", Added = DateTime.UtcNow, Collection = ""
                };
                byte[] cover = null;
                if (extension == ".epub")
                {
                    using (var epub = new EpubBook(path))
                    {
                        book.Title = epub.Title;
                        book.Author = epub.Author;
                        book.Units = epub.Chapters.Count;
                        cover = epub.ReadCover();
                    }
                }
                else
                {
                    var header = new byte[1024];
                    input.Position = 0;
                    var count = input.Read(header, 0, header.Length);
                    if (!Encoding.ASCII.GetString(header, 0, count).Contains("%PDF-"))
                        throw new InvalidDataException("הקובץ אינו PDF תקין.");
                }
                Copy(input, BookPath(book));
                if (cover != null) File.WriteAllBytes(CoverPath(book), cover);
                return book;
            }
        }

        private static void Copy(Stream input, string target)
        {
            if (File.Exists(target)) return;
            var temporary = target + ".part";
            try
            {
                input.Position = 0;
                using (var output = File.Create(temporary)) input.CopyTo(output);
                File.Move(temporary, target);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        public void Remove(Book book)
        {
            var index = Data.Books.IndexOf(book);
            Data.Books.RemoveAt(index);
            try { Save(); }
            catch { Data.Books.Insert(index, book); throw; }
            DeleteCopy(BookPath(book));
            DeleteCopy(CoverPath(book));
        }

        private static void DeleteCopy(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
