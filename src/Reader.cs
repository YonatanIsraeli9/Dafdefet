using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private Book active;
        private EpubBook epub;
        private PdfBook pdf;
        private Grid readerGrid;
        private Border side;
        private StackPanel sidePanel;
        private ContentControl viewport;
        private Grid readingArea;
        private TextBlock location;
        private Button previous, next;
        private ScrollViewer readingScroll;
        private FlowDocumentScrollViewer textViewer;
        private EpubFlow flow;
        private ContinuousEpubView continuousView;
        private ContinuousPdfView continuousPdfView;
        private EpubChapterView currentContinuousChapter;
        private string panelMode = "";
        private bool focusMode, restoring;
        private WindowState previousState;
        private int renderVersion, readerOperation;
        private double pdfZoom = 1;
        private string pdfFit = "page";
        private CancellationTokenSource searchCancellation;

        private bool IsEpubRtl
        {
            get
            {
                if (Prefs.Direction != "auto") return Prefs.Direction == "rtl";
                return flow == null ? epub.IsRtl : flow.Document.FlowDirection == FlowDirection.RightToLeft;
            }
        }

        private async Task OpenBook(Book book)
        {
            if (importing || readerBusy || active != null) return;
            CloseSettings();
            var operation = ++readerOperation;
            readerBusy = true;
            Notify("פותח את ״" + book.Title + "״…");
            try
            {
                var path = library.BookPath(book);
                if (!File.Exists(path)) throw new IOException("עותק הספר חסר. אפשר לייבא מחדש את הקובץ המקורי.");
                if (book.Format == "EPUB") epub = await Task.Run(() => new EpubBook(path));
                else
                {
                    var requiresPassword = false;
                    try { pdf = await PdfBook.OpenAsync(path, null); }
                    catch (Exception ex)
                    {
                        if (ex.HResult != unchecked((int)0x8007052B) && ex.HResult != unchecked((int)0x80070056)) throw;
                        requiresPassword = true;
                    }
                    if (requiresPassword)
                    {
                        var password = Prompt("PDF מוגן", "סיסמת המסמך", password: true);
                        if (password == null) { Notify(""); return; }
                        pdf = await PdfBook.OpenAsync(path, password);
                    }
                }
                book.Units = epub == null ? pdf.Count : epub.Chapters.Count;
                book.Position = Math.Max(0, Math.Min(book.Units - 1, book.Position));
                active = book;
                pdfZoom = 1;
                pdfFit = "page";
                MakeReader();
                await ShowUnit(book.Position, book.Offset, book.Horizontal, fullChapter: book.FullChapterOffset);
            }
            catch (Exception ex)
            {
                if (operation != readerOperation) return;
                ExitReader();
                Notify("פתיחת הספר נכשלה. " + ex.Message);
                MessageBox.Show(this, ex.Message, "פתיחת ספר", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally { if (operation == readerOperation) readerBusy = false; }
        }

        private void MakeReader()
        {
            MakeShell();
            if (focusMode) shell.Children[0].Visibility = Visibility.Collapsed;
            Title = active.Title + " · דפדפת";
            ReaderHeader();
            shell.Background = paper;

            readerGrid = new Grid();
            readerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            readerGrid.ColumnDefinitions.Add(new ColumnDefinition());
            AddRow(readerGrid, new GridLength(1, GridUnitType.Star));
            AddRow(readerGrid, GridLength.Auto);
            readerGrid.SizeChanged += delegate { FitReaderPanel(); };
            var footer = new Border { Background = readerChrome, BorderBrush = border, BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 8, 12, 8) };
            var controls = new WrapPanel();
            controls.HorizontalAlignment = HorizontalAlignment.Center;
            previous = Button("הקודם", () => MoveUnit(-1));
            next = Button("הבא", () => MoveUnit(1));
            location = Text("", 13, muted);
            location.Margin = new Thickness(9, 0, 14, 0);
            controls.Children.Add(previous);
            controls.Children.Add(location);
            readerMeter = CreateReaderMeter();
            controls.Children.Add(readerMeter);
            controls.Children.Add(next);
            controls.Children.Add(WithIcon("הוספת סימנייה", "bookmark", AddBookmark, iconOnly: true));
            if (pdf != null)
            {
                var zoomOut = Button("−", () => ZoomPdf(.8));
                AutomationProperties.SetName(zoomOut, "הקטנת PDF");
                var zoomIn = Button("+", () => ZoomPdf(1.25));
                AutomationProperties.SetName(zoomIn, "הגדלת PDF");
                controls.Children.Add(zoomOut);
                controls.Children.Add(zoomIn);
                controls.Children.Add(Choice("התאמת PDF", new[] { "עמוד שלם", "לרוחב" },
                    pdfFit == "width" ? 1 : 0, index =>
                    {
                        pdfFit = index == 0 ? "page" : "width";
                        pdfZoom = 1;
                        RepaintPdf();
                    }));
            }
            footer.Child = controls;
            if (focusMode) footer.Visibility = Visibility.Collapsed;
            Put(readerGrid, footer, 1);
            Grid.SetColumnSpan(footer, 2);
            viewport = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch, Background = paper };
            viewport.PreviewMouseWheel += OnReaderWheel;
            readingArea = new Grid();
            readingArea.Children.Add(viewport);
            shell.Children.Remove(warmingLayer);
            Grid.SetRow(warmingLayer, 0);
            readingArea.Children.Add(warmingLayer);
            Put(readerGrid, readingArea, 0, 1);
            body.Content = readerGrid;
            var initial = panelMode;
            panelMode = "";
            side = null;
            ResetContentsPanel();
            if (initial != "") OpenPanel(initial);
            UpdateLocation();
        }

        private async void MoveUnit(int direction)
        {
            if (active == null || readerBusy) return;
            if (epubSpread != null && TryTurnEpubSpread(direction)) return;
            var target = Math.Max(0, active.Position + direction);
            if (pdfSpread)
            {
                if (direction < 0)
                {
                    if (pdfSpreadStart == 0) return;
                    target = (pdfSpreadStart - 1) / 2 * 2;
                }
                else
                {
                    if (pdfSpreadStart + pdfPages.Length >= active.Units) return;
                    target = pdfSpreadStart + pdfPages.Length;
                }
            }
            if (target != active.Position && target < active.Units)
                await Navigate(target, epubSpread != null && direction < 0 ? 1 : 0);
        }

        private async Task Navigate(int index, double offset = 0, double horizontal = 0,
            string anchor = null, string query = null, bool fullChapter = false)
        {
            if (active == null || readerBusy) return;
            var operation = ++readerOperation;
            readerBusy = true;
            try { await ShowUnit(index, offset, horizontal, anchor, query, fullChapter); }
            catch (Exception ex)
            {
                if (operation == readerOperation) Notify("טעינת המיקום נכשלה. " + ex.Message);
            }
            finally { if (operation == readerOperation) readerBusy = false; }
        }

        private async Task ShowUnit(int index, double offset, double horizontal,
            string anchor = null, string query = null, bool fullChapter = false)
        {
            if (index < 0 || index >= active.Units) return;
            var book = active;
            var version = ++renderVersion;
            CloseContinuousView();
            CloseEpubSpread();
            restoring = true;
            try
            {
                if (epub != null)
                {
                    var currentEpub = epub;
                    if (Prefs.TwoPages)
                    {
                        var chapter = await LoadEpubFlow(currentEpub, index, false);
                        if (version != renderVersion || active != book) return;
                        FitReaderPanel();
                        ShowEpubSpread(chapter);
                    }
                    else if (Prefs.ContinuousEpub)
                    {
                        var view = new ContinuousEpubView(book.Units,
                            (chapterIndex, optional) => LoadEpubChapter(currentEpub, chapterIndex, true, optional),
                            error => Notify("טעינת פרק נכשלה. " + error));
                        continuousView = view;
                        FitReaderPanel();
                        viewport.Content = view;
                        readingScroll = view;
                        view.ScrollChanged += ScrollMoved;
                        var chapter = await view.PrepareAsync(index);
                        if (chapter == null || version != renderVersion || active != book) return;
                        SetContinuousChapter(chapter);
                    }
                    else
                    {
                        var chapter = await LoadEpubChapter(currentEpub, index, false, false);
                        if (version != renderVersion || active != book) return;
                        var viewer = chapter.Viewer;
                        FitReaderPanel();
                        viewport.Content = viewer;
                        textViewer = viewer;
                        flow = chapter.Flow;
                        readingScroll = null;
                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (version != renderVersion) return;
                            viewer.ApplyTemplate();
                            viewer.UpdateLayout();
                            readingScroll = Descendant<ScrollViewer>(viewer);
                            if (readingScroll != null) readingScroll.ScrollChanged += ScrollMoved;
                        }, DispatcherPriority.Loaded);
                    }
                }
                else if (Prefs.ContinuousPdf && !Prefs.TwoPages)
                {
                    var document = pdf;
                    var ratios = await document.PageRatiosAsync();
                    if (version != renderVersion || active != book) return;
                    if (continuousPdfView == null || viewport.Content != continuousPdfView)
                    {
                        CloseContinuousPdf();
                        var view = new ContinuousPdfView(ratios,
                            (page, width) => RenderPdfPage(document, page, width),
                            error => Notify("טעינת עמוד נכשלה. " + error), cardShadow) { Background = paper };
                        continuousPdfView = view;
                        pdfSpread = false;
                        pdfPages = new Image[0];
                        readingScroll = view;
                        viewport.Content = view;
                        view.ScrollChanged += ScrollMoved;
                    }
                }
                else
                {
                    CloseContinuousPdf();
                    await ShowPdfSpread(book, index, version);
                }
                if (version != renderVersion || active != book) return;
                book.Position = index;
                book.LastRead = DateTime.UtcNow;
                book.Offset = offset;
                book.Horizontal = horizontal;
                book.FullChapterOffset = fullChapter;
                await Dispatcher.InvokeAsync(() => RestoreOffset(version, offset, horizontal, anchor, query, fullChapter),
                    DispatcherPriority.Loaded);
                if (version != renderVersion || active != book) return;
                if (continuousView != null) continuousView.BeginScrolling();
                UpdateLocation();
                StartReadingTime();
                Notify("");
                saveTimer.Stop();
                saveTimer.Start();
            }
            finally { if (version == renderVersion) restoring = false; }
        }

        private async Task<EpubChapterView> LoadEpubChapter(EpubBook document, int index, bool continuous, bool optional)
        {
            var rendered = await LoadEpubFlow(document, index, optional);
            var viewer = new FlowDocumentScrollViewer
            {
                Document = rendered.Document, IsToolBarVisible = false, IsSelectionEnabled = true,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = continuous ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                Background = paper, Foreground = pageInk, FlowDirection = FlowDirection.LeftToRight, Focusable = true
            };
            if (continuous)
            {
                // The outer scroll viewer spans the reader. Keep each chapter at its reading width.
                viewer.MaxWidth = Prefs.PageWidth;
                viewer.HorizontalAlignment = HorizontalAlignment.Center;
            }
            viewer.SizeChanged += delegate(object sender, SizeChangedEventArgs size)
            {
                if (!size.WidthChanged) return;
                var inner = continuous && size.NewSize.Width >= viewer.MaxWidth - 1 ? 35 :
                    Math.Min(35, Math.Max(16, size.NewSize.Width * .044));
                var gutter = inner + Math.Max(0, (size.NewSize.Width - Prefs.PageWidth) / 2);
                rendered.Document.PagePadding = new Thickness(gutter, 19, gutter, 29);
            };
            return new EpubChapterView(index, rendered, viewer);
        }

        private async Task<EpubFlow> LoadEpubFlow(EpubBook document, int index, bool optional)
        {
            System.Xml.Linq.XElement contents;
            try { contents = await Task.Run(() => document.ReadChapter(index)); }
            catch (Exception ex)
            {
                if (!optional || !(ex is IOException || ex is System.Xml.XmlException)) throw;
                contents = new System.Xml.Linq.XElement("body", new System.Xml.Linq.XElement("h2", document.Chapters[index].Title),
                    new System.Xml.Linq.XElement("p", "לא ניתן להציג את הפרק הזה."));
            }
            return new EpubFlow(document, index, contents, Prefs, pageInk, accentText, href => Follow(index, href));
        }

        private void CloseContinuousView()
        {
            if (continuousView != null) continuousView.Close();
            continuousView = null;
            currentContinuousChapter = null;
        }

        private void CloseContinuousPdf()
        {
            if (continuousPdfView == null) return;
            continuousPdfView.Close();
            continuousPdfView = null;
        }

        private void SetContinuousChapter(EpubChapterView chapter)
        {
            currentContinuousChapter = chapter;
            flow = chapter.Flow;
            textViewer = chapter.Viewer;
        }

        private void RestoreOffset(int version, double offset, double horizontal, string anchor, string query, bool fullChapter)
        {
            if (renderVersion != version) return;
            if (epubSpread != null) GoToSpreadOffset(offset);
            else if (continuousView != null)
            {
                readingScroll.UpdateLayout();
                continuousView.ScrollToChapter(currentContinuousChapter, offset, fullChapter);
            }
            else if (continuousPdfView != null)
            {
                readingScroll.UpdateLayout();
                continuousPdfView.Reflow(pdfFit == "width", pdfZoom);
                continuousPdfView.ScrollToPage(active.Position, offset, horizontal, fullChapter);
            }
            else if (readingScroll != null)
            {
                readingScroll.UpdateLayout();
                var readingHeight = fullChapter && epub != null ? readingScroll.ExtentHeight : readingScroll.ScrollableHeight;
                var target = fullChapter && pdf != null && pdfPages.Length > 0 ?
                    pdfPages[active.Position - pdfSpreadStart].Height : readingHeight;
                readingScroll.ScrollToVerticalOffset(target * Math.Max(0, Math.Min(1, offset)));
                readingScroll.ScrollToHorizontalOffset(readingScroll.ScrollableWidth * Math.Max(0, Math.Min(1, horizontal)));
            }
            if (!string.IsNullOrEmpty(anchor) && flow != null && flow.Anchors.ContainsKey(anchor))
            {
                var element = flow.Anchors[anchor] as TextElement;
                if (element != null) BringToText(element.ContentStart);
            }
            if (!string.IsNullOrEmpty(query) && flow != null) Highlight(query);
        }

        private void OnReaderWheel(object sender, MouseWheelEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (pdf != null) ZoomPdf(e.Delta > 0 ? 1.25 : .8);
                else
                {
                    var size = Math.Max(12, Math.Min(40, Prefs.TextSize + (e.Delta > 0 ? 2 : -2)));
                    if (size != Prefs.TextSize) ApplyVisualPreference(() => Prefs.TextSize = size, layout: true);
                }
                e.Handled = true;
            }
            else if (epubSpread != null && e.Delta != 0)
            {
                if ((DateTime.UtcNow - lastPageWheel).TotalMilliseconds >= 230)
                {
                    lastPageWheel = DateTime.UtcNow;
                    MoveUnit(e.Delta < 0 ? 1 : -1);
                }
                e.Handled = true;
            }
        }

        private void ScrollMoved(object sender, ScrollChangedEventArgs e)
        {
            if (restoring || readingScroll == null || e.OriginalSource != readingScroll ||
                continuousPdfView != null && continuousPdfView.Adjusting ||
                (e.VerticalChange == 0 && e.HorizontalChange == 0)) return;
            CapturePosition();
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void CapturePosition()
        {
            if (active == null || restoring) return;
            if (epubSpread != null) { CaptureSpreadOffset(); return; }
            if (readingScroll == null) return;
            if (continuousView != null)
            {
                if (continuousView.Adjusting) return;
                var chapter = continuousView.VisibleChapter();
                if (chapter == null) return;
                SetContinuousChapter(chapter);
                active.Offset = continuousView.ChapterOffset(chapter);
                active.FullChapterOffset = true;
                if (active.Position != chapter.Index)
                {
                    active.Position = chapter.Index;
                    UpdateLocation();
                }
            }
            else if (epub != null && readingScroll.ExtentHeight > 0)
            {
                active.Offset = readingScroll.VerticalOffset / readingScroll.ExtentHeight;
                active.FullChapterOffset = true;
            }
            else if (continuousPdfView != null)
            {
                if (continuousPdfView.Adjusting) return;
                active.Offset = continuousPdfView.PageOffset;
                active.FullChapterOffset = true;
                if (active.Position != continuousPdfView.CurrentPage)
                {
                    active.Position = continuousPdfView.CurrentPage;
                    UpdateLocation();
                }
            }
            else if (pdf != null)
            {
                active.Offset = readingScroll.ScrollableHeight > 0 ? readingScroll.VerticalOffset / readingScroll.ScrollableHeight : 0;
                active.FullChapterOffset = false;
            }
            if (readingScroll.ScrollableWidth > 0)
                active.Horizontal = readingScroll.HorizontalOffset / readingScroll.ScrollableWidth;
        }

        private void UpdateLocation()
        {
            var label = epub == null ? "עמוד " : "פרק ";
            var caption = label + (active.Position + 1) + " מתוך " + active.Units;
            if (pdfSpread && pdfPages.Length == 2)
                caption = "עמודים " + PageRange(pdfSpreadStart + 1, pdfSpreadStart + 2) + " מתוך " + active.Units;
            if (epubSpread != null && epubSpread.MasterPageNumber > 0)
            {
                var page = epubSpread.MasterPageNumber;
                var range = page < epubSpread.PageCount ? PageRange(page, page + 1) : page.ToString();
                caption += "  ·  עמ׳ " + range;
                if (Paginator(epubSpread).IsPageCountValid) caption += " מתוך " + epubSpread.PageCount;
            }
            location.Text = caption;
            RefreshContentsPosition();
            UpdateReaderDesign(caption);
            previous.IsEnabled = (pdfSpread ? pdfSpreadStart : active.Position) > 0 ||
                epubSpread != null && epubSpread.MasterPageNumber > 1;
            next.IsEnabled = (pdfSpread ? pdfSpreadStart + pdfPages.Length : active.Position + 1) < active.Units ||
                epubSpread != null && HasAnotherEpubSpread();
        }

        private static string PageRange(int first, int second)
        {
            return "‎" + first + "–" + second + "‎";
        }

        private async void Follow(int index, string href)
        {
            if (epub == null) return;
            var target = epub.IndexOf(EpubBook.Resolve(epub.Chapters[index].Path, href));
            if (target >= 0) await Navigate(target, anchor: EpubBook.Fragment(href));
        }

        private void ExitReader()
        {
            CloseSettings();
            if (readerSettingsTimer != null) readerSettingsTimer.Stop();
            readerPalettePending = false;
            StopReadingTime();
            CapturePosition();
            saveTimer.Stop();
            if (active != null) Save(false);
            ReleaseReader();
            if (focusMode)
            {
                focusMode = false;
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = previousState;
            }
            Title = "דפדפת";
            ShowLibrary();
        }

        private void ReleaseReader()
        {
            readerOperation++;
            renderVersion++;
            readerBusy = false;
            if (meterTimer != null) meterTimer.Stop();
            readerMeter = null;
            pendingMeterTarget = null;
            if (searchCancellation != null) searchCancellation.Cancel();
            if (epub != null) epub.Dispose();
            active = null;
            epub = null;
            pdf = null;
            pdfPageCache.Clear();
            pdfPages = new Image[0];
            pdfSpreadStart = 0;
            pdfSpread = false;
            spreadButton = null;
            CloseEpubSpread();
            flow = null;
            CloseContinuousView();
            CloseContinuousPdf();
            readingScroll = null;
            textViewer = null;
            if (viewport != null) viewport.Content = null;
            viewport = null;
            readingArea = null;
            readerGrid = null;
            side = null;
            sidePanel = null;
            ResetContentsPanel();
            restoring = false;
            panelMode = "";
        }

        private void ToggleFocus()
        {
            if (active == null) return;
            if (!focusMode)
            {
                previousState = WindowState;
                WindowStyle = WindowStyle.None;
                WindowState = WindowState.Maximized;
                OpenPanel("");
            }
            else
            {
                WindowStyle = WindowStyle.SingleBorderWindow;
                WindowState = previousState;
            }
            focusMode = !focusMode;
            ApplyCaption();
            shell.Children[0].Visibility = focusMode ? Visibility.Collapsed : Visibility.Visible;
            readerGrid.Children[0].Visibility = focusMode ? Visibility.Collapsed : Visibility.Visible;
        }

        private Tuple<double, double> PdfDimensions(bool spread)
        {
            var width = viewport.ActualWidth - 44;
            if (spread) width = (width - PdfPageGap) / 2;
            return Tuple.Create(Math.Max(100, width), Math.Max(100, viewport.ActualHeight - 42));
        }

        private void UpdatePdfImageSize()
        {
            var size = PdfDimensions(pdfSpread);
            foreach (var page in pdfPages)
            {
                var bitmap = (BitmapSource)page.Source;
                var ratio = bitmap.PixelWidth / (double)Math.Max(1, bitmap.PixelHeight);
                var width = pdfFit == "width" ? size.Item1 : Math.Min(size.Item1, size.Item2 * ratio);
                page.Width = width * pdfZoom;
                page.Height = page.Width / ratio;
            }
        }

        private void ZoomPdf(double multiplier)
        {
            if (readerBusy || pdf == null) return;
            pdfZoom = Math.Max(.45, Math.Min(4, pdfZoom * multiplier));
            RepaintPdf();
        }

        private async void RepaintPdf()
        {
            if (pdf == null || readerBusy) return;
            if (continuousPdfView != null)
            {
                continuousPdfView.Reflow(pdfFit == "width", pdfZoom);
                return;
            }
            if (pdfPages.Length == 0) return;
            CapturePosition();
            UpdatePdfImageSize();
            if (pdfPages.Any(page => page.Width > ((BitmapSource)page.Source).PixelWidth * .9))
                await Navigate(active.Position, active.Offset, active.Horizontal);
        }

        private static T Descendant<T>(DependencyObject source) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(source); i++)
            {
                var child = VisualTreeHelper.GetChild(source, i);
                var match = child as T ?? Descendant<T>(child);
                if (match != null) return match;
            }
            return null;
        }

        private void BringToText(TextPointer pointer)
        {
            if (epubSpread != null) { GoToSpreadText(pointer); return; }
            if (readingScroll == null || textViewer == null) return;
            var rectangle = pointer.GetCharacterRect(LogicalDirection.Forward);
            if (rectangle.IsEmpty) return;
            if (continuousView != null)
                continuousView.ScrollWithinChapter(currentContinuousChapter, Math.Max(0, rectangle.Top - 28));
            else
                readingScroll.ScrollToVerticalOffset(Math.Max(0, readingScroll.VerticalOffset + rectangle.Top - 28));
        }

        private void Highlight(string query)
        {
            var text = new TextRange(flow.Document.ContentStart, flow.Document.ContentEnd).Text;
            var index = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
            if (index < 0) return;
            var left = TextPosition(index);
            var right = TextPosition(index + query.Length);
            if (left == null || right == null) return;
            new TextRange(left, right).ApplyPropertyValue(TextElement.BackgroundProperty, Color("#FFE496"));
            new TextRange(left, right).ApplyPropertyValue(TextElement.ForegroundProperty, Color("#262C28"));
            BringToText(left);
        }

        private TextPointer TextPosition(int index)
        {
            var pointer = flow.Document.ContentStart;
            while (pointer != null && pointer.CompareTo(flow.Document.ContentEnd) < 0)
            {
                var context = pointer.GetPointerContext(LogicalDirection.Forward);
                if (context == TextPointerContext.Text)
                {
                    var length = pointer.GetTextRunLength(LogicalDirection.Forward);
                    if (index < length) return pointer.GetPositionAtOffset(index);
                    index -= length;
                }
                else if (context == TextPointerContext.ElementEnd && pointer.Parent is Paragraph)
                {
                    index = Math.Max(0, index - 2);
                }
                pointer = pointer.GetNextContextPosition(LogicalDirection.Forward);
            }
            return index == 0 ? flow.Document.ContentEnd : null;
        }
    }
}
