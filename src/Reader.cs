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
        private EpubChapterView currentEpubChapter;
        private string panelMode = "";
        private bool focusMode, restoring;
        private WindowState previousState;
        private int renderVersion, readerOperation;
        private double pdfZoom = 1;
        private bool improvingPdfResolution;
        private int pdfResolutionVersion;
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
            finally { FinishReaderOperation(operation); }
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

        private Task Navigate(int index, double offset = 0, double horizontal = 0,
            string anchor = null, string query = null, bool fullChapter = false)
        {
            return RunNavigation(index, offset, horizontal, anchor, query, fullChapter,
                reuseChapter: string.IsNullOrEmpty(query) && (flow == null || !flow.IsHighlighted));
        }

        private async Task RunNavigation(int index, double offset, double horizontal,
            string anchor = null, string query = null, bool fullChapter = false, bool reuseChapter = false,
            EpubReadingAnchor readingAnchor = null)
        {
            if (active == null || readerBusy) return;
            var operation = ++readerOperation;
            readerBusy = true;
            try { await ShowUnit(index, offset, horizontal, anchor, query, fullChapter, reuseChapter, readingAnchor); }
            catch (Exception ex)
            {
                if (operation == readerOperation) Notify("טעינת המיקום נכשלה. " + ex.Message);
            }
            finally { FinishReaderOperation(operation); }
        }

        private void FinishReaderOperation(int operation)
        {
            if (operation != readerOperation) return;
            readerBusy = false;
            QueueReaderSettings();
            QueueMeterNavigation();
        }

        private async Task ShowUnit(int index, double offset, double horizontal,
            string anchor = null, string query = null, bool fullChapter = false, bool reuseChapter = false,
            EpubReadingAnchor readingAnchor = null)
        {
            if (index < 0 || index >= active.Units) return;
            var book = active;
            var version = ++renderVersion;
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
                        CloseContinuousView();
                        CloseEpubSpread();
                        FitReaderPanel();
                        ShowEpubSpread(chapter);
                    }
                    else
                    {
                        var continuous = Prefs.ContinuousEpub;
                        var existing = reuseChapter && continuousView != null ? continuousView.FindChapter(index) :
                            reuseChapter && currentEpubChapter != null && currentEpubChapter.Index == index ? currentEpubChapter : null;
                        if (existing != null && !existing.Flow.IsHighlighted && continuous == (continuousView != null))
                            SetEpubChapter(existing);
                        else
                        {
                            if (existing != null && existing.Flow.IsHighlighted) existing = null;
                            var chapter = existing ?? await LoadEpubChapter(currentEpub, index, continuous, false);
                            if (version != renderVersion || active != book) return;
                            ShowEpubChapter(chapter, continuous, existing != null);
                        }
                    }
                }
                else if (Prefs.ContinuousPdf && !Prefs.TwoPages)
                {
                    var document = pdf;
                    var ratios = await document.PageRatiosAsync();
                    if (version != renderVersion || active != book) return;
                    if (continuousPdfView == null || viewport.Content != continuousPdfView)
                    {
                        var currentPage = index - pdfSpreadStart;
                        var preview = currentPage >= 0 && currentPage < pdfPages.Length
                            ? (BitmapImage)pdfPages[currentPage].Source : await RenderPdfPage(document, index, 768);
                        if (version != renderVersion || active != book) return;
                        CloseContinuousPdf();
                        var view = new ContinuousPdfView(ratios,
                            (page, width) => RenderPdfPage(document, page, width),
                            error => Notify("טעינת עמוד נכשלה. " + error), cardShadow) { Background = paper };
                        continuousPdfView = view;
                        view.ShowPreview(index, preview);
                        pdfSpread = false;
                        pdfPages = new Image[0];
                        readingScroll = view;
                        viewport.Content = view;
                        view.ScrollChanged += ScrollMoved;
                    }
                }
                else
                {
                    await ShowPdfSpread(book, index, version);
                }
                if (version != renderVersion || active != book) return;
                book.Position = index;
                book.LastRead = DateTime.UtcNow;
                book.Offset = offset;
                book.Horizontal = horizontal;
                book.FullChapterOffset = fullChapter;
                if (!RestoreEpubAnchor(readingAnchor))
                    RestoreOffset(version, offset, horizontal, anchor, query, fullChapter);
                if (readingScroll != null) readingScroll.UpdateLayout();
                if (version != renderVersion || active != book) return;
                restoring = false;
                if (continuousView != null) continuousView.BeginScrolling();
                if (readingAnchor != null) CapturePosition();
                UpdateLocation();
                StartReadingTime();
                Notify("");
                ScheduleSave();
            }
            finally { if (version == renderVersion) restoring = false; }
        }

        private void ShowEpubChapter(EpubChapterView chapter, bool continuous, bool reparent)
        {
            if (readingScroll != null) readingScroll.ScrollChanged -= ScrollMoved;
            if (reparent)
            {
                if (continuousView != null) continuousView.Detach(chapter);
                else viewport.Content = null;
                ConfigureEpubChapter(chapter, continuous);
            }
            CloseContinuousView();
            CloseEpubSpread();
            FitReaderPanel();
            SetEpubChapter(chapter);
            if (continuous)
            {
                var document = epub;
                ContinuousEpubView view = null;
                view = new ContinuousEpubView(active.Units, chapter,
                    (index, optional) => LoadEpubChapter(document, index, true, optional, () => continuousView == view),
                    error => Notify("טעינת פרק נכשלה. " + error));
                continuousView = view;
                viewport.Content = readingScroll = view;
            }
            else
            {
                viewport.Content = chapter.Viewer;
                chapter.Viewer.ApplyTemplate();
                readingScroll = Descendant<ScrollViewer>(chapter.Viewer);
            }
            if (readingScroll != null) readingScroll.ScrollChanged += ScrollMoved;
        }

        private async Task<EpubChapterView> LoadEpubChapter(EpubBook document, int index, bool continuous, bool optional,
            Func<bool> stillNeeded = null)
        {
            var rendered = await LoadEpubFlow(document, index, optional, stillNeeded);
            if (rendered == null) return null;
            var viewer = new FlowDocumentScrollViewer
            {
                Document = rendered.Document, IsToolBarVisible = false, IsSelectionEnabled = true,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = paper, Foreground = pageInk, FlowDirection = FlowDirection.LeftToRight, Focusable = true
            };
            var chapter = new EpubChapterView(index, rendered, viewer);
            ConfigureEpubChapter(chapter, continuous);
            viewer.SizeChanged += delegate(object sender, SizeChangedEventArgs size)
            {
                if (size.WidthChanged) FitEpubChapter(chapter, size.NewSize.Width);
            };
            return chapter;
        }

        private void ConfigureEpubChapter(EpubChapterView chapter, bool continuous)
        {
            var viewer = chapter.Viewer;
            var changingMode = viewer.VerticalScrollBarVisibility != (continuous ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
            viewer.VerticalScrollBarVisibility = continuous ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            viewer.MaxWidth = continuous ? Prefs.PageWidth : double.PositiveInfinity;
            viewer.HorizontalAlignment = continuous ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            var width = !changingMode && viewer.ActualWidth > 0 ? viewer.ActualWidth : viewport.ActualWidth;
            if (width > 0) FitEpubChapter(chapter, Math.Min(width, viewer.MaxWidth));
        }

        private void FitEpubChapter(EpubChapterView chapter, double width)
        {
            var viewer = chapter.Viewer;
            var inside = viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled && width >= viewer.MaxWidth - 1
                ? 35 : Math.Min(35, Math.Max(16, width * .044));
            var gutter = inside + Math.Max(0, (width - Prefs.PageWidth) / 2);
            chapter.Flow.Document.PagePadding = new Thickness(gutter, 19, gutter, 29);
        }

        private bool ReflowEpub(ReaderChange changes)
        {
            if (flow == null) return false;
            var chapters = continuousView != null ? continuousView.Chapters.ToArray() :
                currentEpubChapter != null ? new[] { currentEpubChapter } : new EpubChapterView[0];
            if ((changes & ReaderChange.Width) != 0 &&
                (flow.HasIllustrations || chapters.Any(chapter => chapter.Flow.HasIllustrations)))
                return false;
            CapturePosition();
            var readingAnchor = CaptureEpubAnchor();
            var chapterOffset = active.Offset;
            var horizontal = active.Horizontal;
            var fullChapter = active.FullChapterOffset;
            restoring = true;
            try
            {
                if (epubSpread != null)
                {
                    flow.ApplyTypography();
                    flow.FitPageIllustrations(viewport.ActualWidth / 2 - 54, viewport.ActualHeight - 63);
                }
                else foreach (var chapter in chapters)
                {
                    chapter.Flow.ApplyTypography();
                    ConfigureEpubChapter(chapter, continuousView != null);
                }
                FitReaderPanel();
                if (!RestoreEpubAnchor(readingAnchor))
                    RestoreOffset(renderVersion, chapterOffset, horizontal, null, null, fullChapter);
                if (readingScroll != null) readingScroll.UpdateLayout();
            }
            finally { restoring = false; }
            CapturePosition();
            UpdateLocation();
            return true;
        }

        private async Task<EpubFlow> LoadEpubFlow(EpubBook document, int index, bool optional, Func<bool> stillNeeded = null)
        {
            System.Xml.Linq.XElement contents;
            try { contents = await Task.Run(() => document.ReadChapter(index)); }
            catch (Exception ex)
            {
                if (!optional || !(ex is IOException || ex is System.Xml.XmlException)) throw;
                contents = new System.Xml.Linq.XElement("body", new System.Xml.Linq.XElement("h2", document.Chapters[index].Title),
                    new System.Xml.Linq.XElement("p", "לא ניתן להציג את הפרק הזה."));
            }
            return stillNeeded != null && !stillNeeded() ? null :
                new EpubFlow(document, index, contents, Prefs, pageInk, accentText, href => Follow(index, href));
        }

        private sealed class EpubReadingAnchor
        {
            public int Symbol;
            public double Delta;
        }

        private EpubReadingAnchor CaptureEpubAnchor()
        {
            if (epubSpread != null)
            {
                var pointer = SpreadPosition();
                return pointer == null ? null :
                    new EpubReadingAnchor { Symbol = flow.Document.ContentStart.GetOffsetToPosition(pointer) };
            }
            if (currentEpubChapter == null || readingScroll == null) return null;
            var top = continuousView == null ? 0 : continuousView.ChapterScroll(currentEpubChapter);
            var start = flow.Document.ContentStart;
            var viewer = currentEpubChapter.Viewer;
            // Hit-test the visible lines before querying text geometry. Looking across the whole document
            // can make WPF format large ranges that are outside the viewport.
            // Prefer a line inside the viewport over a partially clipped line right at its edge.
            for (var y = Math.Max(0, Math.Min(top + 24, viewer.ActualHeight - 1));
                y < Math.Min(top + 100, viewer.ActualHeight); y += 5)
                for (var column = 1; column < 12; column++)
                {
                    var element = viewer.InputHitTest(new Point(viewer.ActualWidth * column / 12, y)) as TextElement;
                    if (element == null || !(element is Inline || element is Paragraph)) continue;
                    var line = FindEpubLine(element, y);
                    if (line == null) continue;
                    var rect = line.GetCharacterRect(LogicalDirection.Forward);
                    if (!rect.IsEmpty)
                        return new EpubReadingAnchor { Symbol = start.GetOffsetToPosition(line), Delta = top - rect.Top };
                }
            return null;
        }

        private static TextPointer FindEpubLine(TextElement element, double target)
        {
            var start = element.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            var first = 0;
            var last = Math.Max(0, start.GetOffsetToPosition(element.ContentEnd));
            while (first < last)
            {
                var middle = first + (last - first + 1) / 2;
                var position = start.GetPositionAtOffset(middle, LogicalDirection.Forward);
                var bounds = position.GetCharacterRect(LogicalDirection.Forward);
                if (bounds.IsEmpty) return null;
                if (bounds.Top <= target) first = middle;
                else last = middle - 1;
            }
            return start.GetPositionAtOffset(first, LogicalDirection.Forward).GetLineStartPosition(0);
        }

        private bool RestoreEpubAnchor(EpubReadingAnchor anchor)
        {
            if (anchor == null || flow == null) return false;
            var pointer = flow.Document.ContentStart.GetPositionAtOffset(anchor.Symbol, LogicalDirection.Forward);
            if (pointer == null) return false;
            if (epubSpread != null)
            {
                epubSpread.ApplyTemplate();
                epubSpread.UpdateLayout();
                GoToSpreadText(pointer);
                return true;
            }
            if (readingScroll == null) return false;
            readingScroll.UpdateLayout();
            var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty) return false;
            if (continuousView != null) continuousView.ScrollWithinChapter(currentEpubChapter, rect.Top + anchor.Delta);
            else readingScroll.ScrollToVerticalOffset(readingScroll.VerticalOffset + rect.Top + anchor.Delta);
            return true;
        }

        private void CloseContinuousView()
        {
            if (continuousView != null) continuousView.Close();
            continuousView = null;
            currentEpubChapter = null;
        }

        private void CloseContinuousPdf()
        {
            if (continuousPdfView == null) return;
            continuousPdfView.Close();
            continuousPdfView = null;
        }

        private void SetEpubChapter(EpubChapterView chapter)
        {
            currentEpubChapter = chapter;
            flow = chapter.Flow;
            textViewer = chapter.Viewer;
        }

        private void RestoreOffset(int version, double offset, double horizontal, string anchor, string query, bool fullChapter)
        {
            if (renderVersion != version) return;
            if (epubSpread != null) GoToSpreadOffset(offset);
            else if (continuousView != null)
            {
                continuousView.ScrollToChapter(currentEpubChapter, offset, fullChapter);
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
                    if (size != Prefs.TextSize)
                        ApplyVisualPreference(() => Prefs.TextSize = size, readerChange: ReaderChange.Typography);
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
            ScheduleSave();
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
                SetEpubChapter(chapter);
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
            CancelReaderSettings();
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
            CancelMeterNavigation();
            readerMeter = null;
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
            var zoom = Math.Max(.45, Math.Min(4, pdfZoom * multiplier));
            if (zoom == pdfZoom) return;
            pdfZoom = zoom;
            RepaintPdf();
        }

        private void RepaintPdf()
        {
            if (pdf == null || readerBusy) return;
            if (continuousPdfView != null)
            {
                continuousPdfView.Reflow(pdfFit == "width", pdfZoom);
                return;
            }
            if (pdfPages.Length == 0) return;
            CapturePosition();
            restoring = true;
            try
            {
                UpdatePdfImageSize();
                RestoreOffset(renderVersion, active.Offset, active.Horizontal, null, null, active.FullChapterOffset);
                readingScroll.UpdateLayout();
            }
            finally { restoring = false; }
            CapturePosition();
            ScheduleSave();
            pdfResolutionVersion++;
            UpgradePdfResolution();
        }

        private async void UpgradePdfResolution()
        {
            if (improvingPdfResolution) return;
            improvingPdfResolution = true;
            try
            {
                int revision;
                do
                {
                    revision = pdfResolutionVersion;
                    var pages = pdfPages;
                    var document = pdf;
                    var first = pdfSpreadStart;
                    var requested = RequestedPdfWidth(pdfSpread);
                    for (var i = 0; i < pages.Length; i++)
                    {
                        var image = (BitmapSource)pages[i].Source;
                        var maxWidth = 4600 * Math.Min(1, image.PixelWidth / (double)image.PixelHeight);
                        if (pages[i].Width <= image.PixelWidth * .9 || image.PixelWidth >= Math.Min(requested, (int)maxWidth))
                            continue;
                        var improved = await RenderPdfPage(document, first + i, requested);
                        if (revision != pdfResolutionVersion || !ReferenceEquals(pages, pdfPages)) break;
                        if (improved.PixelWidth > image.PixelWidth) pages[i].Source = improved;
                    }
                }
                while (revision != pdfResolutionVersion && pdf != null);
            }
            catch (Exception ex)
            {
                if (pdf != null) Notify("רינדור העמוד נכשל. " + ex.Message);
            }
            finally { improvingPdfResolution = false; }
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
                continuousView.ScrollWithinChapter(currentEpubChapter, Math.Max(0, rectangle.Top - 28));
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
            flow.IsHighlighted = true;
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
