using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private const int ThumbnailWidth = 350;
        private const int MaximumCoverBytes = 16 * 1024 * 1024;
        private static readonly Regex HebrewLetters = new Regex("[\u05D0-\u05EA]", RegexOptions.Compiled);
        private static readonly Regex FilenameSpacing = new Regex(@"[_\s]+", RegexOptions.Compiled);
        private readonly SemaphoreSlim coverGeneration = new SemaphoreSlim(1);
        private readonly Dictionary<string, Task<BitmapImage>> pendingCovers = new Dictionary<string, Task<BitmapImage>>();
        private readonly HashSet<string> unavailableCovers = new HashSet<string>();
        private readonly LinearGradientBrush[] coverGradients = new LinearGradientBrush[coverPalettes.GetLength(0)];

        private void RefreshCoverGradients()
        {
            for (var i = 0; i < coverGradients.Length; i++)
            {
                var fill = coverGradients[i];
                if (fill == null) continue;
                fill.GradientStops[0].Color = FilterColor(ParseColor(coverPalettes[i, 0]));
                fill.GradientStops[1].Color = FilterColor(ParseColor(coverPalettes[i, 1]));
            }
        }

        private static string DisplayTitle(Book book)
        {
            return book.Format == "PDF" ? FilenameSpacing.Replace(book.Title, " ").Trim() : book.Title;
        }

        private Border Cover(Book book)
        {
            var variant = int.Parse(book.Id.Substring(0, 2), NumberStyles.HexNumber) % coverPalettes.GetLength(0);
            var fill = coverGradients[variant];
            if (fill == null)
                coverGradients[variant] = fill = new LinearGradientBrush(FilterColor(ParseColor(coverPalettes[variant, 0])),
                    FilterColor(ParseColor(coverPalettes[variant, 1])), 107);
            var corner = new CornerRadius(14, 16, 16, 14);
            var canvas = new Grid();
            var cover = new Border { CornerRadius = corner, Child = canvas, Height = 210, Background = fill };
            var fallback = new Grid();
            var type = Text(book.Format, 10, Color("#EDEAE4"), true);
            type.FlowDirection = FlowDirection.LeftToRight;
            type.Margin = new Thickness(14, 12, 14, 0);
            type.VerticalAlignment = VerticalAlignment.Top;
            type.HorizontalAlignment = HorizontalAlignment.Left;
            fallback.Children.Add(type);
            var title = Text(DisplayTitle(book), 20, Color("#FFFBF0"), true);
            title.FlowDirection = HebrewLetters.IsMatch(title.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            title.TextAlignment = TextAlignment.Left;
            title.TextWrapping = TextWrapping.Wrap;
            title.Margin = new Thickness(16, 21, 16, 23);
            fallback.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(book.Author))
            {
                var author = Text(book.Author, 12, Color("#F1ECE1"));
                author.VerticalAlignment = VerticalAlignment.Bottom;
                author.Margin = new Thickness(16, 0, 16, 13);
                fallback.Children.Add(author);
            }
            canvas.Children.Add(fallback);
            // The pixels have their own left-to-right coordinate space even on the Hebrew shelf.
            var artwork = new Border { FlowDirection = FlowDirection.LeftToRight, CornerRadius = corner,
                Visibility = Visibility.Collapsed };
            canvas.Children.Add(artwork);
            canvas.Children.Add(new Border { Background = Color("#27000000"), BorderBrush = Color("#27FFFFFF"),
                BorderThickness = new Thickness(1, 0, 0, 0), CornerRadius = new CornerRadius(3), Width = 7,
                Margin = new Thickness(4, 3, 4, 3), HorizontalAlignment = HorizontalAlignment.Right,
                IsHitTestVisible = false });

            cover.SizeChanged += delegate
            {
                title.FontSize = Math.Max(14, Math.Min(22, cover.ActualWidth * .105));
                title.MaxHeight = Math.Max(32, Math.Min(title.FontSize * 3.7, cover.ActualHeight - 53));
            };
            RasterSlot artworkRaster = null;
            Action<BitmapImage> showArtwork = image =>
            {
                if (image == null || Prefs.SimpleCovers) return;
                if (artworkRaster == null)
                {
                    var brush = new ImageBrush { Stretch = Stretch.Uniform, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center };
                    artworkRaster = AttachRaster(artwork, bitmap => brush.ImageSource = bitmap);
                    artwork.Background = brush;
                }
                artworkRaster.SetSource(image, Prefs.FilterLevel);
                artwork.Visibility = Visibility.Visible;
                fallback.Visibility = Visibility.Collapsed;
            };
            if (!Prefs.SimpleCovers)
            {
                var image = Thumbnail(book);
                if (image != null) showArtwork(image);
                else cover.Loaded += async delegate
                {
                    var generated = await GetMissingCover(book);
                    if (cover.IsLoaded) showArtwork(generated);
                };
            }
            return cover;
        }

        private BitmapImage Thumbnail(Book book)
        {
            BitmapImage picture;
            if (thumbnails.TryGetValue(book.Id, out picture)) return picture;
            var path = library.CoverPath(book);
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > MaximumCoverBytes) return null;
                picture = EpubFlow.Image(File.ReadAllBytes(path), ThumbnailWidth);
                if (picture != null) CacheThumbnail(book, picture);
                return picture;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private void CacheThumbnail(Book book, BitmapImage picture)
        {
            if (thumbnails.Count >= 48) thumbnails.Clear();
            thumbnails[book.Id] = picture;
        }

        private async Task<BitmapImage> GetMissingCover(Book book)
        {
            if (unavailableCovers.Contains(book.Id) || !library.Data.Books.Contains(book)) return null;
            Task<BitmapImage> job;
            if (pendingCovers.TryGetValue(book.Id, out job)) return await job;
            job = GenerateCover(book);
            pendingCovers[book.Id] = job;
            try
            {
                var image = await job;
                if (image == null) unavailableCovers.Add(book.Id);
                return image;
            }
            finally { pendingCovers.Remove(book.Id); }
        }

        private async Task<BitmapImage> GenerateCover(Book book)
        {
            await coverGeneration.WaitAsync();
            try
            {
                if (!library.Data.Books.Contains(book) || !File.Exists(library.BookPath(book))) return null;
                var existing = Thumbnail(book);
                if (existing != null) return existing;
                var path = library.BookPath(book);
                var image = await Task.Run(async () =>
                {
                    if (book.Format == "PDF")
                    {
                        var pdf = await PdfBook.OpenAsync(path, null);
                        return await pdf.RenderAsync(0, ThumbnailWidth);
                    }
                    using (var epub = new EpubBook(path))
                        return EpubFlow.Image(epub.ReadCover(), ThumbnailWidth);
                });
                if (image == null || !library.Data.Books.Contains(book)) return null;
                existing = Thumbnail(book);
                if (existing != null) return existing;
                StoreCover(book, image);
                return image;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (InvalidDataException) { return null; }
            catch (System.Runtime.InteropServices.COMException) { return null; }
            catch (System.Xml.XmlException) { return null; }
            catch (NotSupportedException) { return null; }
            finally { coverGeneration.Release(); }
        }

        private void StoreCover(Book book, BitmapImage image)
        {
            var path = library.CoverPath(book);
            var temporary = path + ".tmp";
            try
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using (var stream = File.Create(temporary)) encoder.Save(stream);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            unavailableCovers.Remove(book.Id);
            CacheThumbnail(book, image);
        }

        private void SelectCover(Book book)
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "בחירת תמונה לכריכה",
                Filter = "תמונות כריכה|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff" };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                if (new FileInfo(picker.FileName).Length > MaximumCoverBytes)
                    throw new IOException("קובץ התמונה גדול מדי.");
                var image = EpubFlow.Image(File.ReadAllBytes(picker.FileName), ThumbnailWidth);
                if (image == null) throw new IOException("לא ניתן לפתוח את התמונה שנבחרה.");
                StoreCover(book, image);
                shelfCards.Remove(book);
                RenderCards();
                Notify(Prefs.SimpleCovers ? "הכריכה עודכנה ותופיע במצב ״כריכה מקורית״." : "הכריכה עודכנה.");
            }
            catch (Exception ex) { Notify("בחירת הכריכה נכשלה. " + ex.Message); }
        }
    }
}
