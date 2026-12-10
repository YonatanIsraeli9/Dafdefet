using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private const double PdfPageGap = 18;
        private FlowDocumentPageViewer epubSpread;
        private DispatcherOperation spreadRefresh;
        private int lastCapturedSpreadPage;
        private Button spreadButton;
        private Image[] pdfPages = new Image[0];
        private int pdfSpreadStart;
        private bool pdfSpread;
        private DateTime lastPageWheel;
        private readonly List<CachedPdfPage> pdfPageCache = new List<CachedPdfPage>();
        private static readonly DependencyPropertyDescriptor SpreadNumber =
            DependencyPropertyDescriptor.FromProperty(DocumentViewerBase.MasterPageNumberProperty, typeof(FlowDocumentPageViewer));
        private static readonly DependencyPropertyDescriptor SpreadCount =
            DependencyPropertyDescriptor.FromProperty(DocumentViewerBase.PageCountProperty, typeof(FlowDocumentPageViewer));
        private static readonly ControlTemplate SpreadSkin = ParseTemplate(@"
            <Grid Margin='9,7,9,7' ClipToBounds='True'>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition/><ColumnDefinition Width='13'/><ColumnDefinition/>
                </Grid.ColumnDefinitions>
                <DocumentPageView Grid.Column='0' DocumentViewerBase.IsMasterPage='True' PageNumber='0'/>
                <Border Grid.Column='1' Width='1' Background='{DynamicResource DafdefetMenuBorder}' Opacity='.65'/>
                <DocumentPageView Grid.Column='2' PageNumber='1'/>
            </Grid>", "FlowDocumentPageViewer", "");

        private sealed class CachedPdfPage
        {
            public int Index, RenderWidth;
            public BitmapImage Image;
        }

        private bool IsPdfRtl
        {
            get { return Prefs.Direction == "rtl" || (Prefs.Direction == "auto" && (pdfSpread || Prefs.TwoPages)); }
        }

        private void ChangeSpreadMode()
        {
            SetTwoPages(!Prefs.TwoPages);
        }

        private void SetTwoPages(bool enabled)
        {
            if (Prefs.TwoPages == enabled) return;
            ApplyVisualPreference(() => Prefs.TwoPages = enabled, readerChange: ReaderChange.View);
            if (selectSpreadSetting != null) selectSpreadSetting(enabled ? 1 : 0);
            StyleSpreadButton();
        }

        private void StyleSpreadButton()
        {
            if (spreadButton == null) return;
            var available = pdf == null || active.Units > 1;
            var enabled = available && Prefs.TwoPages;
            spreadButton.IsEnabled = available;
            spreadButton.Background = enabled ? soft : readerChrome;
            spreadButton.BorderBrush = enabled ? accent : border;
            spreadButton.ToolTip = !available ? "במסמך יש עמוד אחד" :
                enabled ? "מעבר לעמוד אחד" : "מעבר לשני עמודים";
            AutomationProperties.SetItemStatus(spreadButton, enabled ? "פעיל" : "כבוי");
        }

        private void ShowEpubSpread(EpubFlow rendered)
        {
            flow = rendered;
            readingScroll = null;
            textViewer = null;
            var viewer = new FlowDocumentPageViewer
            {
                Template = SpreadSkin, Background = paper, Foreground = pageInk,
                FlowDirection = rendered.Document.FlowDirection, Document = rendered.Document
            };
            rendered.Document.PagePadding = new Thickness(19, 17, 19, 22);
            rendered.FitPageIllustrations(viewport.ActualWidth / 2 - 54, viewport.ActualHeight - 63);
            viewer.SizeChanged += delegate(object sender, SizeChangedEventArgs size)
            {
                rendered.FitPageIllustrations(size.NewSize.Width / 2 - 54, size.NewSize.Height - 63);
            };
            viewer.Resources["DafdefetMenuBorder"] = border;
            epubSpread = viewer;
            lastCapturedSpreadPage = 0;
            SpreadNumber.AddValueChanged(viewer, SpreadPageChanged);
            SpreadCount.AddValueChanged(viewer, SpreadPageChanged);
            viewport.Content = viewer;
        }

        private void CloseEpubSpread()
        {
            if (epubSpread == null) return;
            SpreadNumber.RemoveValueChanged(epubSpread, SpreadPageChanged);
            SpreadCount.RemoveValueChanged(epubSpread, SpreadPageChanged);
            if (spreadRefresh != null) spreadRefresh.Abort();
            spreadRefresh = null;
            epubSpread = null;
        }

        private void SpreadPageChanged(object sender, EventArgs e)
        {
            if (epubSpread != sender || restoring || active == null || spreadRefresh != null) return;
            spreadRefresh = Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (epubSpread != sender || restoring || active == null) return;
                    if (lastCapturedSpreadPage != epubSpread.MasterPageNumber)
                    {
                        CapturePosition();
                        ScheduleSave();
                    }
                    UpdateLocation();
                }
                finally { spreadRefresh = null; }
            }), DispatcherPriority.Background);
        }

        private static DynamicDocumentPaginator Paginator(FlowDocumentPageViewer viewer)
        {
            return (DynamicDocumentPaginator)((IDocumentPaginatorSource)viewer.Document).DocumentPaginator;
        }

        private static int SpreadStart(int page) { return Math.Max(1, page - (page - 1) % 2); }

        private void GoToSpreadOffset(double offset)
        {
            epubSpread.ApplyTemplate();
            epubSpread.UpdateLayout();
            if (offset <= 0) return;
            var start = flow.Document.ContentStart;
            var extent = start.GetOffsetToPosition(flow.Document.ContentEnd);
            var symbols = Math.Max(0, Math.Min(extent - 1, (int)(extent * offset)));
            var target = start.GetPositionAtOffset(symbols, LogicalDirection.Forward);
            if (target != null) GoToSpreadText(target);
        }

        private void GoToSpreadText(TextPointer target)
        {
            var page = Paginator(epubSpread).GetPageNumber(target) + 1;
            epubSpread.GoToPage(SpreadStart(page));
        }

        private void CaptureSpreadOffset()
        {
            var pointer = SpreadPosition();
            if (pointer == null) return;
            var start = flow.Document.ContentStart;
            var length = Math.Max(1, start.GetOffsetToPosition(flow.Document.ContentEnd));
            active.Offset = start.GetOffsetToPosition(pointer) / (double)length;
            active.FullChapterOffset = true;
            lastCapturedSpreadPage = epubSpread.MasterPageNumber;
        }

        private TextPointer SpreadPosition()
        {
            var index = epubSpread.MasterPageNumber - 1;
            if (index < 0) return null;
            var paginator = Paginator(epubSpread);
            var page = paginator.GetPage(index);
            return page == DocumentPage.Missing ? null : paginator.GetPagePosition(page) as TextPointer;
        }

        private bool TryTurnEpubSpread(int direction)
        {
            var current = epubSpread.MasterPageNumber;
            if (current < 1) return true;
            var target = SpreadStart(current) + direction * 2;
            if (target < 1 || Paginator(epubSpread).GetPage(target - 1) == DocumentPage.Missing) return false;
            epubSpread.GoToPage(target);
            return true;
        }

        private bool HasAnotherEpubSpread()
        {
            var paginator = Paginator(epubSpread);
            return !paginator.IsPageCountValid || SpreadStart(epubSpread.MasterPageNumber) + 2 <= epubSpread.PageCount;
        }

        private void UpdatePdfDirection()
        {
            var pages = readingScroll == null ? null : readingScroll.Content as StackPanel;
            if (pages != null) pages.FlowDirection = IsPdfRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            if (readerMeter != null) readerMeter.IsDirectionReversed = IsPdfRtl;
        }

        private async Task<BitmapImage> RenderPdfPage(PdfBook document, int index, int width)
        {
            var needed = ((width + 127) / 128) * 128;
            var cached = ReferenceEquals(document, pdf)
                ? pdfPageCache.FirstOrDefault(page => page.Index == index && page.RenderWidth >= needed) : null;
            if (cached != null)
            {
                pdfPageCache.Remove(cached);
                pdfPageCache.Add(cached);
                return cached.Image;
            }
            var image = await document.RenderAsync(index, needed);
            if (ReferenceEquals(pdf, document))
            {
                if (pdfPageCache.Any(page => page.Index == index && page.RenderWidth > needed)) return image;
                pdfPageCache.RemoveAll(page => page.Index == index);
                // Keep nearby previews for fast backtracking without retaining oversized zoom buffers.
                if ((long)image.PixelWidth * image.PixelHeight <= 3000000)
                {
                    pdfPageCache.Add(new CachedPdfPage { Index = index, RenderWidth = needed, Image = image });
                    while (pdfPageCache.Count > 4 || pdfPageCache.Sum(page => (long)page.Image.PixelWidth * page.Image.PixelHeight) > 6000000)
                        pdfPageCache.RemoveAt(0);
                }
            }
            return image;
        }

        private int RequestedPdfWidth(bool spread)
        {
            var dimensions = PdfDimensions(spread);
            var width = pdfFit == "width" ? dimensions.Item1 : Math.Min(dimensions.Item1, dimensions.Item2 * 1.1);
            return Math.Min(3580, Math.Max(spread ? 530 : 810, (int)(width * pdfZoom * 1.45)));
        }

        private async Task ShowPdfSpread(Book book, int index, int version)
        {
            viewport.UpdateLayout();
            var spread = Prefs.TwoPages && book.Units > 1;
            var start = spread ? Math.Min(index - index % 2, book.Units - 2) : index;
            if (pdfPages.Length > 0 && pdfSpread == spread && pdfSpreadStart == start)
            {
                UpdatePdfDirection();
                return;
            }
            var requested = RequestedPdfWidth(spread);
            var document = pdf;
            var first = await RenderPdfPage(document, start, requested);
            if (version != renderVersion || active != book) return;
            var renders = spread ? new[] { first, await RenderPdfPage(document, start + 1, requested) } : new[] { first };
            if (version != renderVersion || active != book) return;
            CloseContinuousPdf();

            pdfSpread = spread;
            pdfSpreadStart = start;
            var pages = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                FlowDirection = IsPdfRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                Margin = new Thickness(12, 11, 12, 16) };
            pdfPages = new Image[renders.Length];
            for (var i = 0; i < renders.Length; i++)
            {
                var panel = new Grid { Margin = new Thickness(i == 0 ? 0 : PdfPageGap, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top, Effect = cardShadow };
                var page = new Image { Stretch = Stretch.Uniform,
                    FlowDirection = FlowDirection.LeftToRight };
                ShowRaster(page, renders[i]);
                AutomationProperties.SetName(page, "עמוד " + (start + i + 1));
                pdfPages[i] = page;
                panel.Children.Add(page);
                pages.Children.Add(panel);
            }
            var scroll = new ScrollViewer
            {
                Content = pages, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FlowDirection = FlowDirection.LeftToRight,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = paper
            };
            UpdatePdfImageSize();
            scroll.ScrollChanged += ScrollMoved;
            scroll.SizeChanged += delegate { if (readingScroll == scroll) UpdatePdfImageSize(); };
            readingScroll = scroll;
            viewport.Content = scroll;
        }

    }
}
