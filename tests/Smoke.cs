using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafdefet
{
    static class Smoke
    {
        [STAThread]
        public static int Main(string[] args)
        {
            var output = Path.Combine(Path.GetTempPath(), "Dafdefet-Smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var code = 1;
            app.Dispatcher.BeginInvoke(new Action(async delegate
            {
                try
                {
                    await Run(output);
                    Console.WriteLine("PASS: EPUB, PDF, window placement, continuous scrolling, bookmarks and preferences.");
                    code = 0;
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); }
                finally { app.Shutdown(); }
            }), DispatcherPriority.Normal);
            app.Run();
            try { Directory.Delete(output, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Program.FinishShutdown((uint)code);
            return code;
        }

        private static async Task Run(string output)
        {
            VerifyBlueLightCurve();
            var epubPath = Path.Combine(output, "sample.epub");
            var pdfPath = Path.Combine(output, "sample.pdf");
            CreateEpub(epubPath);
            CreatePdf(pdfPath);
            var location = Path.Combine(output, "library");
            var library = new Library(location);
            var ebook = library.Import(epubPath);
            library.Data.Books.Add(ebook);
            Require(library.Import(epubPath) == ebook, "Duplicate import");
            Require(ebook.Title == "ספר בדיקה" && ebook.Author == "מחבר לדוגמה", "EPUB metadata");
            Require(File.Exists(library.CoverPath(ebook)), "EPUB guide cover extracted from its XHTML wrapper");

            using (var epub = new EpubBook(library.BookPath(ebook)))
            {
                Require(epub.IsRtl && epub.Chapters.Count == 8, "EPUB order and direction");
                Require(epub.Contents.Count == 2 && epub.Contents[1].Anchor == "section", "EPUB 3 contents");
                Require(EpubBook.Resolve("OPS/chapters/a.xhtml", "../img/cover%20a.png") == "OPS/img/cover a.png",
                    "EPUB relative path");
                Require(EpubBook.Resolve("OPS/chapters/a.xhtml", "../../../invalid") == null, "EPUB archive root");
                var body = epub.ReadChapter(1);
                Require(EpubFlow.SearchText(body).Contains("הטקסט השני"), "EPUB search text");
                var flow = new EpubFlow(epub, 1, body, library.Data.Preferences, Brushes.Black, Brushes.Teal, _ => { });
                var text = new TextRange(flow.Document.ContentStart, flow.Document.ContentEnd).Text;
                Require(text.Contains("הטקסט השני") && flow.Anchors.ContainsKey("section"), "EPUB reading layout");
                var illustrated = new EpubFlow(epub, 7, epub.ReadChapter(7), library.Data.Preferences,
                    Brushes.Black, Brushes.Teal, _ => { });
                var inline = (InlineUIContainer)illustrated.Anchors["marker"];
                var marker = (Image)inline.Child;
                var raster = (BitmapSource)marker.Source;
                Require(raster.PixelWidth == 23 && raster.PixelHeight == 16, "EPUB inline PNG decodes at its native size");
                illustrated.FitPageIllustrations(650, 600);
                marker.Measure(new Size(650, 600));
                Require(marker.DesiredSize.Width <= 23.1 && marker.DesiredSize.Height <= 16.1, "Reader layout keeps the marker small");
                Require(EpubFlow.Image(epub.ReadImage("OPS/cover.png"), 48, downscaleOnly: true).PixelWidth == 48,
                    "Large EPUB bitmaps are still downsampled to the decode limit");
            }

            var pdfBook = library.Import(pdfPath);
            library.Data.Books.Add(pdfBook);
            var pdf = await PdfBook.OpenAsync(library.BookPath(pdfBook), null);
            Require(pdf.Count == 5, "PDF page count");
            var first = await pdf.RenderAsync(0, 640);
            var second = await pdf.RenderAsync(1, 640);
            Console.WriteLine("PDF sizes: {0}x{1}, {2}x{3}", first.PixelWidth, first.PixelHeight, second.PixelWidth, second.PixelHeight);
            Require(first.PixelWidth > 0 && second.PixelWidth > 0 &&
                Math.Abs(first.PixelHeight / (double)first.PixelWidth - 1.5) < .02 &&
                Math.Abs(second.PixelHeight / (double)second.PixelWidth - 1.125) < .02, "Native PDF rendering");

            library.Data.Collections.Add("לקריאה");
            ebook.Collection = "לקריאה";
            ebook.Position = 1;
            ebook.Offset = .37;
            ebook.LastRead = DateTime.UtcNow;
            ebook.Bookmarks.Add(new Bookmark { Position = 1, Offset = .37, Label = "סימנייה" });
            library.Data.Preferences.Theme = "dark";
            var historyKey = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            library.Data.ReadingSeconds[historyKey] = 124;
            library.Save();
            library.Save();
            var reopened = new Library(location);
            var saved = reopened.Data.Books.Single(book => book.Format == "EPUB");
            Require(reopened.Data.Books.Count == 2 && saved.Position == 1 && saved.Offset == .37, "Saved reading location");
            Require(saved.Bookmarks.Single().Label == "סימנייה" && saved.Collection == "לקריאה" &&
                reopened.Data.Preferences.Theme == "dark", "Saved bookmarks, collections and preferences");
            Require(reopened.Data.ReadingSeconds[historyKey] == 124, "Saved reading statistics");
            var oldSettings = new System.Web.Script.Serialization.JavaScriptSerializer()
                .Deserialize<Preferences>("{\"BlueLightFilter\":true,\"Warm\":true}");
            Require(oldSettings.FilterLevel == 2 && !oldSettings.ContinuousPdf, "Migrate version 1.5 preferences");
            await VerifyReaderWindow(reopened, saved);

            File.WriteAllText(Path.Combine(location, "library.json"), "{broken");
            var recovered = new Library(location);
            Require(recovered.Recovered && recovered.Data.Books.Count == 2 &&
                recovered.Data.Preferences.ContinuousEpub && recovered.Data.Preferences.ContinuousPdf &&
                recovered.Data.Preferences.FilterLevel == 3, "Backup recovery and new settings");
        }

        private static void VerifyBlueLightCurve()
        {
            const int count = 256;
            var pixels = new byte[count * 4];
            for (var blue = 0; blue < count; blue++)
            {
                pixels[blue * 4] = (byte)blue;
                pixels[blue * 4 + 1] = 99;
                pixels[blue * 4 + 2] = 171;
                pixels[blue * 4 + 3] = 255;
            }
            var original = BitmapSource.Create(count, 1, 96, 96, PixelFormats.Bgra32, null, pixels, count * 4);
            Require(ReferenceEquals(original, BlueLightFilter.Apply(original, 0)), "An inactive filter reuses the original raster");
            for (var level = 1; level <= 3; level++)
            {
                var frame = BlueLightFilter.Apply(original, level);
                frame.CopyPixels(pixels, count * 4, 0);
                var transmission = Color.FromRgb(0, 0, BlueLightFilter.FilterBlue(255, level)).ScB;
                for (var blue = 0; blue < count; blue++)
                {
                    var after = pixels[blue * 4];
                    var legacy = (int)Math.Round(blue + (38 - blue) * (68 / 255.0) * level / 3);
                    var expected = BlueLightFilter.FilterBlue((byte)blue, level);
                    var exact = Color.FromScRgb(1, 0, 0, Color.FromRgb(0, 0, (byte)blue).ScB * transmission).B;
                    Require(after <= Math.Min(blue, legacy) && after == expected && after == exact,
                        string.Format("The filter maps blue {0} at level {1} to {2}, expected {3}, legacy {4}", blue, level, after, expected, legacy));
                    Require(pixels[blue * 4 + 1] == 99 && pixels[blue * 4 + 2] == 171, "The filter preserves red and green");
                }
                Console.WriteLine("Filter level {0}: legacy white blue {1:F0}, linear white blue {2}", level,
                    255 + (38 - 255) * (68 / 255.0) * level / 3, pixels[(count - 1) * 4]);
            }
        }

        private static async Task VerifyReaderWindow(Library library, Book saved)
        {
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var open = typeof(MainWindow).GetMethod("OpenBook", flags);
            var exit = typeof(MainWindow).GetMethod("ExitReader", flags);
            var capture = typeof(MainWindow).GetMethod("CapturePosition", flags);
            var scroller = typeof(MainWindow).GetField("readingScroll", flags);
            var moveBook = typeof(MainWindow).GetMethod("ReorderBook", flags);
            var bookmark = typeof(MainWindow).GetMethod("AddBookmark", flags);
            var area = new System.Drawing.Rectangle(-1920, 44, 1920, 960);
            Require(area.Contains(WindowPlacement.Center(area, 1800, 1215)), "Oversize window on a second monitor");

            var reader = new MainWindow(library, new string[0]);
            reader.Opacity = 0;
            reader.ShowInTaskbar = false;
            reader.Height = 810;
            reader.Show();
            await Ready(reader);
            var handle = new System.Windows.Interop.WindowInteropHelper(reader).Handle;
            var actualWorkArea = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
            var placement = WindowPlacement.Bounds(reader);
            Require(placement.Height > 0 && actualWorkArea.Contains(placement),
                "First launch remains in Windows work area at the active DPI");
            Console.WriteLine("Window {0}, Windows work area {1}", placement, actualWorkArea);
            var headerFrame = (Border)typeof(MainWindow).GetField("header", flags).GetValue(reader);
            int chromeColor;
            if (DwmGetWindowAttribute(handle, 35, out chromeColor, sizeof(int)) == 0)
            {
                var paint = ((SolidColorBrush)headerFrame.Background).Color;
                Require(chromeColor == (paint.R | paint.G << 8 | paint.B << 16), "Windows title bar matches the dark application header");
            }
            var bookMenu = (ContextMenu)typeof(MainWindow).GetMethod("BookMenu", flags).Invoke(reader, new object[] { saved });
            var collectionItem = bookMenu.Items.OfType<MenuItem>().Single(entry => Equals(entry.Header, "העברה לאוסף"));
            bookMenu.PlacementTarget = headerFrame;
            bookMenu.IsOpen = true;
            await Ready(reader);
            collectionItem.IsSubmenuOpen = true;
            await Ready(reader);
            var nestedMenu = collectionItem.Template.FindName("PART_Popup", collectionItem) as Popup;
            var popupBorder = nestedMenu == null ? null : nestedMenu.Child as Border;
            Require(popupBorder != null && popupBorder.Background == bookMenu.Background,
                "Dark collection submenu uses the themed surface");
            bookMenu.IsOpen = false;
            var shelfSettings = typeof(MainWindow).GetMethod("Settings", flags);
            var shelfPane = typeof(MainWindow).GetField("settingsPane", flags);
            shelfSettings.Invoke(reader, new object[] { false });
            await Ready(reader);
            var shelfRoot = (Grid)reader.Content;
            var shelfColor = ((SolidColorBrush)shelfRoot.Background).Color;
            Press(SettingButton((Border)shelfPane.GetValue(reader), "מסנן אור כחול", "חלש"));
            await Ready(reader);
            Require(library.Data.Preferences.FilterLevel == 1 &&
                ((SolidColorBrush)shelfRoot.Background).Color == BlueLightFilter.Apply(shelfColor, 1), "The shelf uses the calibrated filter");
            bookMenu.IsOpen = true;
            await Ready(reader);
            collectionItem.IsSubmenuOpen = true;
            await Ready(reader);
            Require(ReferenceEquals(popupBorder.Background, bookMenu.Background) &&
                ((SolidColorBrush)bookMenu.Background).Color == BlueLightFilter.Apply((Color)ColorConverter.ConvertFromString("#282D3A"), 1),
                "Detached menus use the same palette and filter as the shelf");
            bookMenu.IsOpen = false;
            Press(SettingButton((Border)shelfPane.GetValue(reader), "מסנן אור כחול", "כבוי"));
            await VerifyAppearance(reader, null, "Shelf");
            typeof(MainWindow).GetMethod("CloseSettings", flags).Invoke(reader, null);
            await Ready(reader);
            await VerifyCollectionDialog(reader, library, saved, flags);
            var formats = FindVisual<ComboBox>(reader, element => AutomationProperties.GetName(element) == "סינון לפי פורמט");
            Require(formats != null, "Format control is available");
            formats.IsDropDownOpen = true;
            await Ready(reader);
            var popup = (Popup)formats.Template.FindName("PART_Popup", formats);
            Require(popup != null && popup.IsOpen, "Rounded dropdown opens");
            formats.SelectedIndex = 1;
            formats.IsDropDownOpen = false;
            Require((string)typeof(MainWindow).GetField("format", flags).GetValue(reader) == "EPUB", "Rounded dropdown filters the shelf");
            formats.SelectedIndex = 0;
            await Ready(reader);
            var bookCards = (WrapPanel)typeof(MainWindow).GetField("cards", flags).GetValue(reader);
            VerifyArtworkDirection(reader, (Border)((Border)bookCards.Children[0]).Tag);
            var shelf = (ScrollViewer)typeof(MainWindow).GetField("libraryScroll", flags).GetValue(reader);
            Console.WriteLine("Shelf {0:0} in {1:0}; parts {2}", shelf.ExtentHeight, shelf.ViewportHeight,
                string.Join(", ", ((StackPanel)shelf.Content).Children.OfType<FrameworkElement>().Select(element => element.ActualHeight.ToString("0"))));
            Require(shelf.ExtentHeight <= shelf.ViewportHeight + 2, "Compact maximized shelf fits its first row");
            var wide = reader.Width;
            var high = reader.Height;
            reader.Width = 438;
            reader.Height = 448;
            await Ready(reader);
            var toolbar = (Border)typeof(MainWindow).GetField("header", flags).GetValue(reader);
            var pinnedImport = FindVisual<Button>(toolbar, item => AutomationProperties.GetName(item) == "ייבוא ספרים");
            Require(pinnedImport != null && pinnedImport.ActualWidth >= 30 && shelf.ScrollableWidth == 0,
                "Import stays accessible without horizontal scrolling in a split window");
            reader.Width = wide;
            reader.Height = high;
            await Ready(reader);
            var savedPdf = library.Data.Books.Single(book => book.Format == "PDF");
            for (var i = 0; i < 28 && !File.Exists(library.CoverPath(savedPdf)); i++) await Task.Delay(45);
            Require(File.Exists(library.CoverPath(savedPdf)), "The first PDF page becomes a saved thumbnail");
            moveBook.Invoke(reader, new object[] { savedPdf, saved });
            Require(library.Data.Books[0] == savedPdf && library.Data.Books[1] == saved, "Move a book in manual order");

            await (Task)open.Invoke(reader, new object[] { saved });
            await Ready(reader);
            Require(reader.Title.Contains(saved.Title), "Open EPUB through the application");
            var chapterOnly = (ScrollViewer)scroller.GetValue(reader);
            Require(chapterOnly != null && !(chapterOnly is ContinuousEpubView) && saved.Position == 1,
                "Existing books use chapter-by-chapter mode");
            Require(chapterOnly.VerticalOffset > 0 && Math.Abs(chapterOnly.VerticalOffset / chapterOnly.ScrollableHeight - .37) < .03,
                "Restore reading offset saved by the previous version");
            await VerifyEpubSettings(reader, saved);
            await VerifySettingsDismissal(reader, saved);
            var settings = typeof(MainWindow).GetMethod("Settings", flags);
            var settingsPanel = typeof(MainWindow).GetField("settingsPane", flags);
            var viewer = typeof(MainWindow).GetField("textViewer", flags);
            settings.Invoke(reader, new object[] { true });
            await Ready(reader);
            var livePanel = (Border)settingsPanel.GetValue(reader);
            var textSize = FindVisual<Slider>(livePanel, item => AutomationProperties.GetName(item) == "גודל טקסט EPUB");
            var initialSize = textSize.Value;
            textSize.Value = initialSize + 3;
            for (var i = 0; i < 25 && ((FlowDocumentScrollViewer)viewer.GetValue(reader)).Document.FontSize != initialSize + 3; i++)
                await Task.Delay(50);
            Require(ReferenceEquals(livePanel, settingsPanel.GetValue(reader)) &&
                ((FlowDocumentScrollViewer)viewer.GetValue(reader)).Document.FontSize == initialSize + 3,
                "Reader typography changes while the settings stay open");
            var libraryPath = Path.GetDirectoryName(library.BookPath(saved));
            for (var i = 0; i < 24 && new Library(libraryPath).Data.Preferences.TextSize != initialSize + 3; i++)
                await Task.Delay(50);
            Require(new Library(libraryPath).Data.Preferences.TextSize == initialSize + 3,
                "Live setting saves without confirmation");
            textSize.Value = initialSize;
            for (var i = 0; i < 25 && ((FlowDocumentScrollViewer)viewer.GetValue(reader)).Document.FontSize != initialSize; i++)
                await Task.Delay(50);
            await VerifyAppearance(reader, saved, "EPUB chapter");
            typeof(MainWindow).GetMethod("CloseSettings", flags).Invoke(reader, null);
            capture.Invoke(reader, null);
            var versionedOffset = saved.Offset;
            exit.Invoke(reader, null);

            library.Data.Preferences.ContinuousEpub = true;
            library.Data.Preferences.BlueLightLevel = 2;
            await (Task)open.Invoke(reader, new object[] { saved });
            await Ready(reader);
            var view = (ContinuousEpubView)scroller.GetValue(reader);
            var visible = view.VisibleChapter();
            Require(visible.Index == 1 && visible.Viewer.ActualHeight > view.ViewportHeight * 2,
                "Long chapters lay out fully in the continuous viewport");
            Require(Math.Abs(view.ChapterOffset(visible) - versionedOffset) < .05, "Preserve position when switching scroll modes");
            Require(((SolidColorBrush)((Grid)reader.Content).Background).Color ==
                BlueLightFilter.Apply((Color)ColorConverter.ConvertFromString("#232631"), 2), "The same blue reduction covers the reader");
            await VerifyContentsPanel(reader, saved, view, flags);

            // Scroll normally from the second chapter into the next one, then into a chapter loaded on demand.
            var pages = (StackPanel)view.Content;
            for (var i = 0; i < 40 && view.FindChapter(2) == null; i++)
                await Task.Delay(20);
            var nextChapter = view.FindChapter(2);
            Require(nextChapter != null, "Preload the next EPUB chapter");
            var oldHeight = nextChapter.Viewer.TranslatePoint(new Point(), pages).Y;
            view.ScrollToVerticalOffset(oldHeight + 45);
            await Ready(reader);
            Require(saved.Position == 2 && view.VisibleChapter().Index == 2 && ReferenceEquals(scroller.GetValue(reader), view),
                "Cross chapter boundary within the same scrolling surface");
            view.ScrollToEnd();
            await Ready(reader);
            view.ScrollBy(60);
            for (var i = 0; i < 60 && view.FindChapter(3) == null; i++)
            {
                await Task.Delay(45);
                await Ready(reader);
            }
            var appended = view.FindChapter(3);
            Require(appended != null, "Load another chapter while scrolling");
            var appendedTop = appended.Viewer.TranslatePoint(new Point(), pages).Y;
            view.ScrollToVerticalOffset(appendedTop + 75);
            await Ready(reader);
            Require(saved.Position == 3 && saved.FullChapterOffset && saved.Offset > 0, "Track reading location in appended chapter");
            var savedOffset = saved.Offset;
            bookmark.Invoke(reader, null);
            Require(saved.Bookmarks.Count == 2 && saved.Bookmarks.Last().FullChapterOffset &&
                saved.Bookmarks.Last().Position == 3, "Create a bookmark in continuous mode");
            exit.Invoke(reader, null);

            await (Task)open.Invoke(reader, new object[] { saved });
            await Ready(reader);
            view = (ContinuousEpubView)scroller.GetValue(reader);
            Require(view.VisibleChapter().Index == 3 && Math.Abs(view.ChapterOffset(view.VisibleChapter()) - savedOffset) < .04,
                "Restore the continuous reading location after reopening");
            await VerifyAppearance(reader, saved, "EPUB continuous");
            await VerifySettingsDismissal(reader, saved);
            var navigate = typeof(MainWindow).GetMethod("Navigate", flags);
            await (Task)navigate.Invoke(reader, new object[] { 6, .97, 0.0, null, null, true });
            view = (ContinuousEpubView)scroller.GetValue(reader);
            var nearEnd = view.VisibleChapter();
            Require(nearEnd.Index == 6 && Math.Abs(view.ChapterOffset(nearEnd) - .97) < .005,
                "Restore the end of an EPUB chapter before its neighbor is loaded");
            exit.Invoke(reader, null);
            await VerifyEpubSpread(reader, saved, open, exit, flags);
            library.Data.Preferences.BlueLightLevel = 0;
            await (Task)open.Invoke(reader, new object[] { savedPdf });
            Require(reader.Title.Contains(savedPdf.Title) && !(scroller.GetValue(reader) is ContinuousEpubView),
                "Open PDF with its own viewport");
            var meter = (Slider)typeof(MainWindow).GetField("readerMeter", flags).GetValue(reader);
            var renderVersion = typeof(MainWindow).GetField("renderVersion", flags);
            var beforeMeter = (int)renderVersion.GetValue(reader);
            await Measure(reader, "PDF progress control", () => { meter.Value = 2; meter.Value = 1; }, () => savedPdf.Position == 1);
            Require((int)renderVersion.GetValue(reader) == beforeMeter + 1, "Progress changes in the same input batch open only the final page");
            var header = (Border)typeof(MainWindow).GetField("header", flags).GetValue(reader);
            var spreadToggle = FindVisual<Button>(header, button => AutomationProperties.GetName(button) == "תצוגת שני עמודים");
            Press(spreadToggle);
            var pair = await CheckPdfPages(reader, flags, savedPdf, 1, "עמוד 1", "עמוד 2");
            Require(AutomationProperties.GetItemStatus(spreadToggle) == "פעיל", "PDF toolbar indicates spread mode");
            await VerifyPdfDirection(reader, savedPdf, pair);
            var turn = typeof(MainWindow).GetMethod("MoveUnit", flags);
            turn.Invoke(reader, new object[] { 1 });
            await CheckPdfPages(reader, flags, savedPdf, 2, "עמוד 3", "עמוד 4");
            meter.Value = 4;
            await CheckPdfPages(reader, flags, savedPdf, 4, "עמוד 4", "עמוד 5");
            reader.Width = Math.Min(reader.Width, 1100);
            await Ready(reader);
            var zoom = typeof(MainWindow).GetMethod("ZoomPdf", flags);
            var zoomView = scroller.GetValue(reader);
            var beforeZoom = (Image[])typeof(MainWindow).GetField("pdfPages", flags).GetValue(reader);
            var beforeWidth = beforeZoom[0].Width;
            await Measure(reader, "PDF zoom", () => zoom.Invoke(reader, new object[] { 2.5 }),
                () => ((Image[])typeof(MainWindow).GetField("pdfPages", flags).GetValue(reader))[0].Width > beforeWidth * 2);
            Require(ReferenceEquals(zoomView, scroller.GetValue(reader)), "PDF zoom keeps the scroll view while resolution improves");
            var zoomed = (ScrollViewer)scroller.GetValue(reader);
            zoomed.ScrollToHorizontalOffset(zoomed.ScrollableWidth * .4);
            zoomed.ScrollToVerticalOffset(zoomed.ScrollableHeight * .3);
            await Ready(reader);
            Require(zoomed.HorizontalOffset > 0 && zoomed.VerticalOffset > 0, "Zoomed PDF has a position on both scroll axes");
            await VerifyAppearance(reader, savedPdf, "PDF spread");
            await VerifySettingsDismissal(reader, savedPdf);
            zoom.Invoke(reader, new object[] { .4 });
            reader.Width = wide;
            Press(spreadToggle);
            var page = (await CheckPdfPages(reader, flags, savedPdf, 4, "עמוד 5"))[0];
            Require(AutomationProperties.GetItemStatus(spreadToggle) == "כבוי", "PDF toolbar indicates single page mode");
            await VerifyAppearance(reader, savedPdf, "PDF single page");

            typeof(MainWindow).GetMethod("Settings", flags).Invoke(reader, new object[] { true });
            await Ready(reader);
            var panel = (Border)typeof(MainWindow).GetField("settingsPane", flags).GetValue(reader);
            var original = PaperPixel(reader, page);
            Require(FindVisual<TextBlock>(panel, text => text.Text == "גוון נייר חם") == null, "Retired paper tint control is gone");
            Press(SettingButton(panel, "מסנן אור כחול", "חלש"));
            await Ready(reader);
            var low = PaperPixel(reader, page);
            Press(SettingButton(panel, "מסנן אור כחול", "בינוני"));
            await Ready(reader);
            var medium = PaperPixel(reader, page);
            Press(SettingButton(panel, "מסנן אור כחול", "חזק"));
            await Ready(reader);
            var strong = PaperPixel(reader, page);
            Require(new[] { low, medium, strong }.Select((color, index) => color.R == original.R && color.G == original.G &&
                Math.Abs(color.B - BlueLightFilter.FilterBlue(original.B, index + 1)) <= 1).All(valid => valid),
                "PDF paper uses the calibrated curve and preserves red and green");
            await VerifyContinuousPdf(reader, savedPdf, open, exit, flags, panel);
            exit.Invoke(reader, null);
            await VerifyShelfUpdates(reader, library);
            reader.Close();
        }

        private static async Task VerifyEpubSettings(MainWindow reader, Book book)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(MainWindow);
            var paneField = type.GetField("settingsPane", flags);
            var scroll = type.GetField("readingScroll", flags);
            var flow = type.GetField("flow", flags);
            var document = flow.GetValue(reader);
            var original = (ScrollViewer)scroll.GetValue(reader);
            var before = original.VerticalOffset;
            var position = book.Position;
            type.GetMethod("Settings", flags).Invoke(reader, new object[] { true });
            await Ready(reader);
            var pane = (Border)paneField.GetValue(reader);
            await Measure(reader, "EPUB continuous on",
                () => Press(SettingButton(pane, "גלילה בתצוגה רגילה", "רציפה בין פרקים")),
                () => scroll.GetValue(reader) is ContinuousEpubView);
            var continuous = (ContinuousEpubView)scroll.GetValue(reader);
            var chapter = continuous.VisibleChapter();
            Require(chapter.Index == position && Math.Abs(continuous.ChapterOffset(chapter) * chapter.Viewer.ActualHeight - before) < 1,
                "Switch to continuous EPUB at the current place");
            var reused = ReferenceEquals(document, chapter.Flow);
            await Measure(reader, "EPUB continuous off",
                () => Press(SettingButton(pane, "גלילה בתצוגה רגילה", "בתוך הפרק")),
                () => !(scroll.GetValue(reader) is ContinuousEpubView));
            var current = (ScrollViewer)scroll.GetValue(reader);
            Require(Math.Abs(current.VerticalOffset - before) < 1, "EPUB round-trip keeps the same reading line");
            var textSize = FindVisual<Slider>(pane, item => AutomationProperties.GetName(item) == "גודל טקסט EPUB");
            var initial = textSize.Value;
            await Measure(reader, "EPUB text size", () => textSize.Value = initial + 2,
                () => ((EpubFlow)flow.GetValue(reader)).Document.FontSize == initial + 2);
            var typographyReused = ReferenceEquals(current, scroll.GetValue(reader));
            var paragraphs = ((EpubFlow)flow.GetValue(reader)).Document.Blocks.OfType<Paragraph>().ToArray();
            Require(Math.Abs(paragraphs[0].FontSize - (initial + 2) * 1.55) < .001 && paragraphs[1].FontSize == initial + 2,
                "Reflow keeps the sizing of EPUB headings and body text");
            await Measure(reader, "EPUB text size reset", () => textSize.Value = initial,
                () => ((EpubFlow)flow.GetValue(reader)).Document.FontSize == initial);
            Require(reused && typographyReused && ReferenceEquals(current, scroll.GetValue(reader)),
                "EPUB scrolling modes reuse the chapter and typography reflows the current viewer");
            Require(book.Position == position, "EPUB settings keep the same chapter");
            type.GetMethod("CloseSettings", flags).Invoke(reader, null);
        }

        private static async Task VerifyPdfDirection(MainWindow reader, Book book, Image[] original)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(MainWindow);
            var pages = type.GetField("pdfPages", flags);
            var scroll = type.GetField("readingScroll", flags);
            var position = book.Position;
            type.GetMethod("Settings", flags).Invoke(reader, new object[] { true });
            await Ready(reader);
            var pane = (Border)type.GetField("settingsPane", flags).GetValue(reader);
            var order = FindVisual<ComboBox>(pane, item => AutomationProperties.GetName(item) == "סדר העמודים");
            var selected = order.SelectedIndex;
            await Measure(reader, "PDF page order", () => order.SelectedIndex = 2,
                () => ((StackPanel)((ScrollViewer)scroll.GetValue(reader)).Content).FlowDirection == FlowDirection.LeftToRight);
            var reused = ReferenceEquals(original, pages.GetValue(reader));
            await Measure(reader, "PDF page order reset", () => order.SelectedIndex = selected,
                () => ((StackPanel)((ScrollViewer)scroll.GetValue(reader)).Content).FlowDirection == FlowDirection.RightToLeft);
            Require(reused && ReferenceEquals(original, pages.GetValue(reader)), "PDF page order keeps the rendered images");
            Require(book.Position == position, "Changing PDF order preserves the page");
            type.GetMethod("CloseSettings", flags).Invoke(reader, null);
        }

        private static async Task Measure(MainWindow reader, string name, Action action, Func<bool> changed)
        {
            var busy = typeof(MainWindow).GetField("readerBusy", BindingFlags.Instance | BindingFlags.NonPublic);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            action();
            await Ready(reader);
            while (watch.ElapsedMilliseconds < 5000 && (!changed() || (bool)busy.GetValue(reader)))
            {
                await Task.Delay(1);
                await Ready(reader);
            }
            Require(changed() && !(bool)busy.GetValue(reader), name + " finishes");
            Console.WriteLine("{0}: {1:F1} ms", name, watch.Elapsed.TotalMilliseconds);
        }

        private static async Task VerifyShelfUpdates(MainWindow reader, Library library)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(MainWindow);
            var count = library.Data.Books.Count;
            var simpleCovers = library.Data.Preferences.SimpleCovers;
            library.Data.Preferences.SimpleCovers = true;
            for (var i = 1; i <= 60; i++)
                library.Data.Books.Add(new Book { Id = i.ToString("x64"), Title = (i % 2 == 0 ? "Alpha " : "Beta ") + i,
                    Format = "EPUB", Author = "", Collection = "" });
            type.GetMethod("ShowLibrary", flags).Invoke(reader, null);
            await Ready(reader);
            var root = reader.Content;
            var cards = (WrapPanel)type.GetField("cards", flags).GetValue(reader);
            var query = (TextBox)type.GetField("filterBox", flags).GetValue(reader);
            var session = cards.Children.OfType<Border>().First(card =>
                FindVisual<TextBlock>(card, text => text.Text == "Alpha 2") != null);
            await Measure(reader, "Shelf filter (62 books)", () => query.Text = "Alpha", () => cards.Children.Count == 30);
            Require(cards.Children.Contains(session), "Shelf filtering keeps matching cards");
            await Measure(reader, "Shelf clear filter (62 books)", () => query.Text = "", () => cards.Children.Count == 62);
            var recent = FindVisual<Button>(reader, button => Equals(button.Content, "נקראו לאחרונה"));
            await Measure(reader, "Shelf recent tab (62 books)", () => Press(recent), () =>
                (bool)type.GetField("recentlyOnly", flags).GetValue(reader));
            Require(ReferenceEquals(root, reader.Content) && ReferenceEquals(query, type.GetField("filterBox", flags).GetValue(reader)),
                "Shelf tabs keep the window and search controls");
            library.Data.Books.RemoveRange(count, 60);
            library.Data.Preferences.SimpleCovers = simpleCovers;
            library.Save();
        }

        private static async Task VerifyContentsPanel(MainWindow reader, Book saved, ContinuousEpubView view, BindingFlags flags)
        {
            var originalWidth = reader.Width;
            var originalHeight = reader.Height;
            reader.Width = 1267;
            reader.Height = 680;
            await Ready(reader);
            var readingWidth = view.ActualWidth;
            var position = saved.Position;
            var offset = view.VerticalOffset;
            var epub = (EpubBook)typeof(MainWindow).GetField("epub", flags).GetValue(reader);
            var originalCount = epub.Contents.Count;
            for (var i = originalCount; i < 27; i++)
                epub.Contents.Add(new ContentsEntry { Chapter = i % epub.Chapters.Count, Title = "פרק " + i });

            var sideField = typeof(MainWindow).GetField("side", flags);
            var toolbar = (Border)typeof(MainWindow).GetField("header", flags).GetValue(reader);
            var open = FindVisual<Button>(toolbar, button => AutomationProperties.GetName(button) == "תוכן העניינים");
            Press(open);
            await Ready(reader);
            var side = (Border)sideField.GetValue(reader);
            Require(view.ActualWidth == readingWidth && view.VerticalOffset == offset && saved.Position == position,
                "Opening contents does not resize or reposition EPUB in a wide reading window");

            if (!SystemParameters.HighContrast)
            {
                var sidebarScroll = (ScrollViewer)side.Child;
                var contentBar = FindVisual<ScrollBar>(view, bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
                var sidebarBar = FindVisual<ScrollBar>(sidebarScroll, bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
                foreach (var bar in new[] { contentBar, sidebarBar })
                {
                    var rail = bar == null ? null : FindVisual<DockPanel>(bar, dock => dock.Background is SolidColorBrush);
                    var fill = rail == null ? Colors.White : ((SolidColorBrush)rail.Background).Color;
                    Require(fill.R < 90 && fill.G < 90 && fill.B < 90, "Visible scrollbar track follows the dark palette");
                }
                var root = (Grid)reader.Content;
                var sideBounds = side.TransformToVisual(root).TransformBounds(new Rect(side.RenderSize));
                var barBounds = contentBar.TransformToVisual(root).TransformBounds(new Rect(contentBar.RenderSize));
                Require(!sideBounds.IntersectsWith(barBounds), "Opening contents keeps the reading scrollbar accessible");
                var beforeScroll = sidebarScroll.VerticalOffset;
                ScrollBar.LineDownCommand.Execute(null, sidebarBar);
                await Ready(reader);
                Require(sidebarScroll.VerticalOffset > beforeScroll, "Dark scrollbar line command still scrolls");
            }

            Press(open);
            await Ready(reader);
            Press(open);
            await Ready(reader);
            Require(ReferenceEquals(side, sideField.GetValue(reader)), "Reopening contents reuses the panel");
            Press(open);
            reader.Width = 1050;
            await Ready(reader);
            var chapter = view.VisibleChapter();
            var chapterWidth = chapter.Viewer.ActualWidth;
            readingWidth = view.ActualWidth;
            offset = view.VerticalOffset;
            Press(open);
            await Ready(reader);
            Require(view.ActualWidth < readingWidth && chapter.Viewer.ActualWidth == chapterWidth && view.VerticalOffset == offset,
                "Docked contents avoids reflow when the EPUB chapter still fits");
            Press(open);
            while (epub.Contents.Count > originalCount) epub.Contents.RemoveAt(epub.Contents.Count - 1);
            reader.Width = originalWidth;
            reader.Height = originalHeight;
            await Ready(reader);
        }

        private static async Task VerifyCollectionDialog(MainWindow reader, Library library, Book saved, BindingFlags flags)
        {
            var selected = typeof(MainWindow).GetField("collection", flags);
            selected.SetValue(reader, saved.Collection);
            typeof(MainWindow).GetMethod("ShowLibrary", flags).Invoke(reader, null);
            await Ready(reader);
            var options = FindVisual<Button>(reader, button => Equals(button.Content, "אפשרויות אוסף"));
            Press(options);
            var field = typeof(MainWindow).GetField("collectionDialog", flags);
            var layer = (Grid)field.GetValue(reader);
            await Ready(reader);
            Require(layer != null && ReferenceEquals(layer.Parent, reader.Content), "Collection actions are in the main window");
            Press(FindVisual<Button>(layer, button => Equals(button.Content, "שינוי שם")));
            layer = (Grid)field.GetValue(reader);
            await Ready(reader);
            FindVisual<TextBox>(layer, input => input.Text == saved.Collection).Text = "אוסף בדיקה";
            Press(FindVisual<Button>(layer, button => Equals(button.Content, "שמירה")));
            Require(saved.Collection == "אוסף בדיקה" && library.Data.Collections.Contains(saved.Collection), "Rename collection and retain assigned books");
            typeof(MainWindow).GetMethod("CollectionOptions", flags).Invoke(reader, null);
            await Ready(reader);
            Press(FindVisual<Button>((Grid)field.GetValue(reader), button => Equals(button.Content, "מחיקת אוסף")));
            await Ready(reader);
            Press(FindVisual<Button>((Grid)field.GetValue(reader), button => Equals(button.Content, "ביטול")));
            Require(saved.Collection == "אוסף בדיקה", "Cancel collection removal");
            typeof(MainWindow).GetMethod("CollectionOptions", flags).Invoke(reader, null);
            await Ready(reader);
            Press(FindVisual<Button>((Grid)field.GetValue(reader), button => Equals(button.Content, "מחיקת אוסף")));
            await Ready(reader);
            Press(FindVisual<Button>((Grid)field.GetValue(reader), button => Equals(button.Content, "מחיקת האוסף")));
            Require(saved.Collection == "" && !library.Data.Collections.Contains("אוסף בדיקה"), "Delete collection without removing its books");
            await Ready(reader);
        }

        private static async Task VerifyContinuousPdf(MainWindow reader, Book book, MethodInfo open, MethodInfo exit, BindingFlags flags, Border panel)
        {
            var pdfView = typeof(MainWindow).GetField("continuousPdfView", flags);
            Press(SettingButton(panel, "גלילת PDF בתצוגה רגילה", "גלילה רציפה"));
            for (var i = 0; i < 60 && pdfView.GetValue(reader) == null; i++) await Task.Delay(35);
            typeof(MainWindow).GetMethod("CloseSettings", flags).Invoke(reader, null);
            await Ready(reader);
            var view = (ContinuousPdfView)pdfView.GetValue(reader);
            Require(view != null && view.CurrentPage == 4 && book.Position == 4, "Continuous PDF opens at the current page, including the last page");
            var pages = (Canvas)view.Content;
            Require(!pages.Children.OfType<Image>().Any(image => AutomationProperties.GetName(image) == "עמוד 1"),
                "Distant PDF pages are not rendered");
            var navigate = typeof(MainWindow).GetMethod("Navigate", flags);
            await (Task)navigate.Invoke(reader, new object[] { 0, 0.0, 0.0, null, null, false });
            await Ready(reader);
            view.ScrollToVerticalOffset(view.ViewportHeight + 45);
            await Ready(reader);
            Require(view.CurrentPage == 1 && book.Position == 1 && book.FullChapterOffset && ReferenceEquals(view, pdfView.GetValue(reader)),
                "Scroll across PDF pages and track reading position in the same viewport");
            typeof(MainWindow).GetMethod("AddBookmark", flags).Invoke(reader, null);
            var mark = book.Bookmarks.Last();
            Require(mark.Position == 1 && mark.FullChapterOffset && mark.Offset > 0, "Continuous PDF saves a page-relative bookmark");
            typeof(MainWindow).GetMethod("ZoomPdf", flags).Invoke(reader, new object[] { 1.25 });
            await Ready(reader);
            Require(view.CurrentPage == 1 && Math.Abs(view.PageOffset - mark.Offset) < .03, "Zoom preserves the continuous PDF position");
            exit.Invoke(reader, null);
            await (Task)open.Invoke(reader, new object[] { book });
            await Ready(reader);
            view = (ContinuousPdfView)pdfView.GetValue(reader);
            Require(view.CurrentPage == 1 && Math.Abs(view.PageOffset - mark.Offset) < .03, "Reopen PDF at the saved continuous position");
            await (Task)navigate.Invoke(reader, new object[] { 4, 0.0, 0.0, null, null, false });
            await (Task)navigate.Invoke(reader, new object[] { mark.Position, mark.Offset, mark.Horizontal, null, null, mark.FullChapterOffset });
            Require(view.CurrentPage == 1 && Math.Abs(view.PageOffset - mark.Offset) < .03, "Navigate to a continuous PDF bookmark");
            await VerifyAppearance(reader, book, "PDF continuous");
            await VerifySettingsDismissal(reader, book);
        }

        private static async Task VerifySettingsDismissal(MainWindow reader, Book book)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var window = typeof(MainWindow);
            var settings = FindVisual<Button>((Border)window.GetField("header", flags).GetValue(reader),
                button => AutomationProperties.GetName(button) == "הגדרות קריאה");
            var previous = (Button)window.GetField("previous", flags).GetValue(reader);
            var pane = window.GetField("settingsPane", flags);
            var scrollField = window.GetField("readingScroll", flags);
            var viewport = (ContentControl)window.GetField("viewport", flags).GetValue(reader);
            var versionField = window.GetField("renderVersion", flags);

            var close = new Action<Border>[]
            {
                frame =>
                {
                    Require(!SendMouse(frame, Mouse.PreviewMouseDownEvent) &&
                        !SendMouse(frame, Mouse.PreviewMouseUpEvent) && ReferenceEquals(frame, pane.GetValue(reader)),
                        "Clicking within the settings keeps them open");
                    Require(SendMouse(previous, Mouse.PreviewMouseDownEvent) &&
                        SendMouse(previous, Mouse.PreviewMouseUpEvent), "An outside click is consumed before it can turn a page");
                },
                _ => Press(settings),
                frame =>
                {
                    var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(reader),
                        Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                    frame.RaiseEvent(escape);
                    Require(escape.Handled, "Escape closes settings without reaching the reader");
                }
            };
            foreach (var dismiss in close)
            {
                Press(settings);
                await Ready(reader);
                var frame = (Border)pane.GetValue(reader);
                Require(frame != null, "Open reader settings before testing dismissal");
                var scroll = (ScrollViewer)scrollField.GetValue(reader);
                var horizontal = scroll.HorizontalOffset;
                var vertical = scroll.VerticalOffset;
                var content = viewport.Content;
                var version = versionField.GetValue(reader);
                var position = book.Position;
                var offset = book.Offset;
                var savedHorizontal = book.Horizontal;

                dismiss(frame);
                await Ready(reader);
                Require(pane.GetValue(reader) == null && ReferenceEquals(content, viewport.Content) &&
                    ReferenceEquals(scroll, scrollField.GetValue(reader)) && Equals(version, versionField.GetValue(reader)) &&
                    scroll.HorizontalOffset == horizontal && scroll.VerticalOffset == vertical &&
                    book.Position == position && book.Offset == offset && book.Horizontal == savedHorizontal,
                    book.Format + " settings dismissal leaves the reader and reading location intact");
            }
        }

        private static bool SendMouse(UIElement source, RoutedEvent routedEvent)
        {
            var input = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = routedEvent };
            source.RaiseEvent(input);
            return input.Handled;
        }

        private static async Task VerifyAppearance(MainWindow reader, Book book, string mode)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(MainWindow);
            var library = (Library)type.GetField("library", flags).GetValue(reader);
            var preferences = library.Data.Preferences;
            var paneField = type.GetField("settingsPane", flags);
            var renderField = type.GetField("renderVersion", flags);
            var busyField = type.GetField("readerBusy", flags);
            var spreadField = type.GetField("epubSpread", flags);
            var scrollField = type.GetField(book == null ? "libraryScroll" : "readingScroll", flags);
            var wasOpen = paneField.GetValue(reader) != null;
            if (!wasOpen) type.GetMethod("Settings", flags).Invoke(reader, new object[] { book != null });
            await Ready(reader);
            var pane = (Border)paneField.GetValue(reader);
            var root = reader.Content;
            var viewport = (ContentControl)type.GetField("viewport", flags).GetValue(reader);
            var content = viewport == null ? null : viewport.Content;
            var render = renderField.GetValue(reader);
            var scroll = (ScrollViewer)scrollField.GetValue(reader);
            var vertical = scroll == null ? 0 : scroll.VerticalOffset;
            var horizontal = scroll == null ? 0 : scroll.HorizontalOffset;
            var spread = (FlowDocumentPageViewer)spreadField.GetValue(reader);
            var page = spread == null ? 0 : spread.MasterPageNumber;
            var firstPage = spread == null ? null : FindVisual<DocumentPageView>(spread, view => view.PageNumber == page - 1);
            var firstDocumentPage = firstPage == null ? null : firstPage.DocumentPage;
            var position = book == null ? 0 : book.Position;
            var offset = book == null ? 0 : book.Offset;
            var horizontalOffset = book == null ? 0 : book.Horizontal;
            var fullChapter = book != null && book.FullChapterOffset;
            var originalTheme = preferences.Theme;
            var originalLevel = preferences.FilterLevel;
            var themeKeys = new[] { "light", "sepia", "dark" };
            var themeLabels = new[] { "בהיר", "ספיה", "כהה" };
            var filterLabels = new[] { "כבוי", "חלש", "בינוני", "חזק" };
            var pageColors = new[] { "#F8F5EC", "#F5EFDF", "#232631" };
            var shelfColors = new[] { "#F1EFE8", "#F1ECE2", "#1E212B" };
            var themeTimes = new System.Collections.Generic.List<double>();
            var filterTimes = new System.Collections.Generic.List<double>();
            var stable = true;
            Func<int, int, bool, Task> change = async (theme, level, changingTheme) =>
            {
                var expected = BlueLightFilter.Apply((Color)ColorConverter.ConvertFromString(book == null ? shelfColors[theme] : pageColors[theme]), level);
                var button = SettingButton((Border)paneField.GetValue(reader), changingTheme ? "ערכת צבעים" : "מסנן אור כחול",
                    changingTheme ? themeLabels[theme] : filterLabels[level]);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Press(button);
                await Ready(reader);
                while (watch.ElapsedMilliseconds < 2000 &&
                    (((SolidColorBrush)((Grid)reader.Content).Background).Color != expected ||
                        (bool)busyField.GetValue(reader)))
                {
                    await Task.Delay(1);
                    await Ready(reader);
                }
                (changingTheme ? themeTimes : filterTimes).Add(watch.Elapsed.TotalMilliseconds);
                var shown = (ScrollViewer)scrollField.GetValue(reader);
                Require(((SolidColorBrush)((Grid)reader.Content).Background).Color == expected &&
                    preferences.FilterLevel == level, mode + " appearance");
                if (changingTheme && level == originalLevel && theme != 1 && book != null && book.Format == "EPUB")
                    VerifyRenderedText((ContentControl)type.GetField("viewport", flags).GetValue(reader), theme == 2);
                stable &= ReferenceEquals(root, reader.Content) && ReferenceEquals(pane, paneField.GetValue(reader)) &&
                    Equals(render, renderField.GetValue(reader)) &&
                    (viewport == null || ReferenceEquals(content, viewport.Content)) &&
                    ReferenceEquals(scroll, shown) &&
                    (scroll == null || scroll.VerticalOffset == vertical && scroll.HorizontalOffset == horizontal) &&
                    (spread == null || spread.MasterPageNumber == page) &&
                    (firstPage == null || ReferenceEquals(firstDocumentPage, firstPage.DocumentPage)) &&
                    (book == null || book.Position == position && book.Offset == offset &&
                        book.Horizontal == horizontalOffset && book.FullChapterOffset == fullChapter);
            };
            var current = Array.IndexOf(themeKeys, originalTheme);
            for (var levelOffset = 1; levelOffset <= filterLabels.Length; levelOffset++)
            {
                var level = (originalLevel + levelOffset) % filterLabels.Length;
                await change(current, level, false);
                for (var i = 1; i <= themeKeys.Length; i++)
                    await change((current + i) % themeKeys.Length, level, true);
            }
            Console.WriteLine("{0}: theme {1:F1} ms median, {2:F1} ms max; filter {3:F1} ms median, {4:F1} ms max; stable: {5}",
                mode, Median(themeTimes), themeTimes.Max(), Median(filterTimes), filterTimes.Max(), stable);
            Require(stable, mode + " retains the view, pagination and exact reading position across appearance changes");
            if (!wasOpen) type.GetMethod("CloseSettings", flags).Invoke(reader, null);
        }

        private static double Median(System.Collections.Generic.IEnumerable<double> times)
        {
            var sorted = times.OrderBy(value => value).ToArray();
            return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
        }

        private static void VerifyRenderedText(ContentControl viewport, bool dark)
        {
            var width = (int)viewport.ActualWidth;
            var height = (int)viewport.ActualHeight;
            var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(viewport);
            // Exclude the scrollbars and page edges. The sample EPUB chapters contain only text.
            var area = new Int32Rect(40, 40, width - 80, height - 80);
            var pixels = new byte[area.Width * area.Height * 4];
            frame.CopyPixels(area, pixels, area.Width * 4, 0);
            var inkPixels = 0;
            for (var i = 0; i < pixels.Length; i += 4)
                if (pixels[i + 3] > 200 && (dark ? pixels[i] > 180 : pixels[i] < 100)) inkPixels++;
            Require(inkPixels > 100, "Visible EPUB text is rendered with the current theme");
        }

        private static async Task<Image[]> CheckPdfPages(MainWindow window, BindingFlags flags, Book book, int position,
            params string[] labels)
        {
            var field = typeof(MainWindow).GetField("pdfPages", flags);
            for (var i = 0; i < 60; i++)
            {
                var pages = (Image[])field.GetValue(window);
                if (book.Position == position && pages.Select(AutomationProperties.GetName).SequenceEqual(labels))
                {
                    await Ready(window);
                    return pages;
                }
                await Task.Delay(40);
            }
            throw new InvalidOperationException("FAIL: PDF page display " + string.Join(", ", labels));
        }

        private static Button SettingButton(Border pane, string label, string name)
        {
            var row = FindVisual<Grid>(pane, grid => grid.Children.OfType<TextBlock>().Any(text => text.Text == label));
            Require(row != null, "Setting row " + label);
            return FindVisual<Button>(row, button => Equals(button.Content, name));
        }

        private static void Press(Button button)
        {
            Require(button != null && button.IsEnabled, "Requested toolbar or settings button is available");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static Color PaperPixel(MainWindow window, Image page)
        {
            var root = (FrameworkElement)window.Content;
            var width = (int)Math.Ceiling(root.ActualWidth);
            var height = (int)Math.Ceiling(root.ActualHeight);
            var point = page.TranslatePoint(new Point(page.ActualWidth * .65, page.ActualHeight * .19), root);
            Require(point.X >= 0 && point.X < width && point.Y >= 0 && point.Y < height, "Visible PDF paper sample");
            var frame = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            frame.Render(root);
            var bytes = new byte[4];
            frame.CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), bytes, 4, 0);
            return Color.FromRgb(bytes[2], bytes[1], bytes[0]);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        private static async Task VerifyEpubSpread(MainWindow reader, Book saved, MethodInfo open, MethodInfo exit, BindingFlags flags)
        {
            var settings = typeof(MainWindow).GetField("library", flags);
            var library = (Library)settings.GetValue(reader);
            library.Data.Preferences.TwoPages = true;
            saved.Position = 1;
            saved.Offset = 0;
            await (Task)open.Invoke(reader, new object[] { saved });
            await Ready(reader);
            var spreadField = typeof(MainWindow).GetField("epubSpread", flags);
            var viewer = (FlowDocumentPageViewer)spreadField.GetValue(reader);
            Require(viewer != null && viewer.FlowDirection == FlowDirection.RightToLeft,
                "EPUB uses the native paginated viewer with Hebrew binding");
            var first = FindVisual<DocumentPageView>(viewer, item => item.PageNumber == 0);
            var second = FindVisual<DocumentPageView>(viewer, item => item.PageNumber == 1);
            Require(first != null && second != null && first.ActualWidth > 0 && second.ActualWidth > 0,
                "EPUB has two visible full page surfaces");
            var turn = typeof(MainWindow).GetMethod("MoveUnit", flags);
            turn.Invoke(reader, new object[] { 1 });
            await Ready(reader);
            Require(viewer.MasterPageNumber == 3 && saved.Offset > 0, "EPUB turns a spread within the same chapter");
            await VerifyAppearance(reader, saved, "EPUB spread");
            exit.Invoke(reader, null);
            await (Task)open.Invoke(reader, new object[] { saved });
            await Ready(reader);
            viewer = (FlowDocumentPageViewer)spreadField.GetValue(reader);
            Require(viewer.MasterPageNumber == 3, "EPUB restores the open spread");
            exit.Invoke(reader, null);
            library.Data.Preferences.TwoPages = false;
        }

        private static void VerifyArtworkDirection(MainWindow window, Border cover)
        {
            var artwork = FindVisual<Border>(cover, item => item.Background is ImageBrush);
            Require(artwork != null && artwork.FlowDirection == FlowDirection.LeftToRight, "Cover pixels have independent direction");
            var root = (FrameworkElement)window.Content;
            var width = (int)Math.Ceiling(root.ActualWidth);
            var height = (int)Math.Ceiling(root.ActualHeight);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var normal = new TransformedBitmap(bitmap, new ScaleTransform(-1, 1));
            var centre = cover.TranslatePoint(new Point(cover.ActualWidth / 2, cover.ActualHeight / 2), root);
            var x = width - (int)centre.X;
            var y = (int)centre.Y;
            var left = new byte[4];
            var right = new byte[4];
            normal.CopyPixels(new Int32Rect(x - 17, y, 1, 1), left, 4, 0);
            normal.CopyPixels(new Int32Rect(x + 17, y, 1, 1), right, 4, 0);
            Require(left[2] > left[0] && right[0] > right[2], "Original cover art is not mirrored in the RTL shelf");
        }

        private static T FindVisual<T>(DependencyObject root, Func<T, bool> accept) where T : DependencyObject
        {
            var match = root as T;
            if (match != null && accept(match)) return match;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = FindVisual(VisualTreeHelper.GetChild(root, i), accept);
                if (child != null) return child;
            }
            return null;
        }

        private static async Task Ready(Window window)
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
        }

        private static void Require(bool result, string name)
        {
            if (!result) throw new InvalidOperationException("FAIL: " + name);
        }

        private static void CreateEpub(string path)
        {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Add(zip, "mimetype", "application/epub+zip");
                Add(zip, "META-INF/container.xml", "<container xmlns='urn:oasis:names:tc:opendocument:xmlns:container'><rootfiles><rootfile full-path='OPS/book.opf'/></rootfiles></container>");
                Add(zip, "OPS/book.opf", @"<package xmlns='http://www.idpf.org/2007/opf' version='3.0'>
                    <metadata xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:title>ספר בדיקה</dc:title><dc:creator>מחבר לדוגמה</dc:creator><dc:language>he</dc:language></metadata>
                    <manifest><item id='nav' href='nav.xhtml' media-type='application/xhtml+xml' properties='nav'/>
                    <item id='a' href='chapters/a.xhtml' media-type='application/xhtml+xml'/><item id='b' href='chapters/b.xhtml' media-type='application/xhtml+xml'/>" + string.Concat(Enumerable.Range(2, 6).Select(i =>
                        "<item id='chapter" + i + "' href='chapters/" + i + ".xhtml' media-type='application/xhtml+xml'/>")) +
                    "</manifest><spine page-progression-direction='rtl'><itemref idref='a'/><itemref idref='b'/>" +
                    string.Concat(Enumerable.Range(2, 6).Select(i => "<itemref idref='chapter" + i + "'/>")) + "</spine><guide><reference type='cover' href='cover.xhtml'/></guide></package>");
                Add(zip, "OPS/cover.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><img src='cover.png'/></body></html>");
                var pixels = new byte[96 * 144 * 4];
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    var left = i / 4 % 96 < 48;
                    pixels[i] = (byte)(left ? 18 : 204);
                    pixels[i + 1] = 55;
                    pixels[i + 2] = (byte)(left ? 195 : 25);
                    pixels[i + 3] = 255;
                }
                AddPng(zip, "OPS/cover.png", 96, 144, pixels);
                var marker = new byte[23 * 16 * 4];
                for (var y = 0; y < 16; y++)
                    for (var x = 2 * Math.Abs(y - 7); x < 23; x++) marker[(y * 23 + x) * 4 + 3] = 255;
                AddPng(zip, "OPS/marker.png", 23, 16, marker);
                Add(zip, "OPS/nav.xhtml", @"<html xmlns='http://www.w3.org/1999/xhtml' xmlns:epub='http://www.idpf.org/2007/ops'><body>
                    <nav epub:type='toc'><ol><li><a href='chapters/a.xhtml'>פתיחה</a></li>
                    <li><a href='chapters/b.xhtml#section'>פרק שני</a></li></ol></nav></body></html>");
                Add(zip, "OPS/chapters/a.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><h1>פתיחה</h1><p>טקסט עם רווח&nbsp;אחד</p><a href='b.xhtml#section'>פרק שני</a></body></html>");
                Add(zip, "OPS/chapters/b.xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><h1 id='section'>פרק שני</h1><p>הטקסט השני</p>" +
                    TestParagraphs() + "</body></html>");
                for (var i = 2; i < 8; i++)
                    Add(zip, "OPS/chapters/" + i + ".xhtml", "<html xmlns='http://www.w3.org/1999/xhtml'><body><h1>פרק " +
                        (i + 1) + "</h1>" + TestParagraphs() +
                        (i == 7 ? "<p><img id='marker' src='../marker.png' alt='סמן'/></p>" : "") + "</body></html>");
            }
        }

        private static string TestParagraphs()
        {
            return string.Concat(Enumerable.Range(1, 45).Select(i => "<p>פסקה " + i +
                " היא פסקת בדיקה, עם מספיק טקסט כדי לבדוק גלילה ושמירת מקום בספר.</p>"));
        }

        private static void Add(ZipArchive zip, string path, string text)
        {
            using (var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false))) writer.Write(text);
        }

        private static void AddPng(ZipArchive zip, string path, int width, int height, byte[] pixels)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4)));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                buffer.Position = 0;
                using (var destination = zip.CreateEntry(path).Open()) buffer.CopyTo(destination);
            }
        }

        private static void CreatePdf(string path)
        {
            var stream = "0.2 0.4 0.32 rg 40 40 180 220 re f\n";
            var objects = new[]
            {
                "<< /Type /Catalog /Pages 2 0 R >>",
                "<< /Type /Pages /Kids [3 0 R 4 0 R 6 0 R 7 0 R 8 0 R] /Count 5 >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 450] /Resources << >> /Contents 5 0 R >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 400 450] /Resources << >> /Contents 5 0 R >>",
                "<< /Length " + stream.Length + " >>\nstream\n" + stream + "endstream",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 450] /Resources << >> /Contents 5 0 R >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 450] /Resources << >> /Contents 5 0 R >>",
                "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 450] /Resources << >> /Contents 5 0 R >>"
            };
            var pdf = new StringBuilder("%PDF-1.4\n");
            var offsets = new int[objects.Length];
            for (var i = 0; i < objects.Length; i++)
            {
                offsets[i] = pdf.Length;
                pdf.AppendFormat("{0} 0 obj\n{1}\nendobj\n", i + 1, objects[i]);
            }
            var xref = pdf.Length;
            pdf.AppendFormat("xref\n0 {0}\n0000000000 65535 f \n", objects.Length + 1);
            foreach (var offset in offsets) pdf.AppendFormat("{0:D10} 00000 n \n", offset);
            pdf.AppendFormat("trailer\n<< /Size {0} /Root 1 0 R >>\nstartxref\n{1}\n%%EOF\n", objects.Length + 1, xref);
            File.WriteAllText(path, pdf.ToString(), Encoding.ASCII);
        }
    }
}
