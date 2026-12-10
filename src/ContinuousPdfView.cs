using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Dafdefet
{
    sealed class ContinuousPdfView : ScrollViewer
    {
        private const double Gap = 18;
        private readonly double[] ratios, tops, widths, heights;
        private readonly Canvas pages = new Canvas();
        private readonly Dictionary<int, Image> photos = new Dictionary<int, Image>();
        private readonly Dictionary<int, int> renderedWidths = new Dictionary<int, int>();
        private readonly Func<int, int, Task<BitmapImage>> renderPage;
        private readonly Action<string> report;
        private readonly Effect shadow;
        private readonly Action<Image, BitmapSource> showImage;
        private bool rendering, closed, ready, fitWidth;
        private double zoom = 1, layoutWidth, layoutHeight;

        public bool Adjusting { get; private set; }
        public int CurrentPage { get { return PageAt(VerticalOffset + 1); } }
        public double PageOffset { get { return Math.Max(0, Math.Min(1,
            (VerticalOffset - tops[CurrentPage]) / heights[CurrentPage])); } }

        public ContinuousPdfView(double[] ratios, Func<int, int, Task<BitmapImage>> renderPage, Action<string> report, Effect shadow,
            Action<Image, BitmapSource> showImage)
        {
            this.ratios = ratios;
            this.renderPage = renderPage;
            this.report = report;
            this.shadow = shadow;
            this.showImage = showImage;
            widths = new double[ratios.Length];
            heights = new double[ratios.Length];
            tops = new double[ratios.Length];
            Content = pages;
            FlowDirection = FlowDirection.LeftToRight;
            HorizontalContentAlignment = HorizontalAlignment.Center;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            PanningMode = PanningMode.Both;
            ScrollChanged += delegate(object sender, ScrollChangedEventArgs e)
            {
                if (ready && !Adjusting && (e.VerticalChange != 0 || e.ViewportHeightChange != 0)) RefreshPages();
            };
            SizeChanged += delegate { if (ready && !Adjusting) Reflow(fitWidth, zoom); };
        }

        public void Reflow(bool fit, double scale)
        {
            if (closed || Adjusting) return;
            var width = Math.Max(100, ActualWidth - 44);
            var height = Math.Max(100, ActualHeight - 42);
            if (layoutWidth == width && layoutHeight == height && fitWidth == fit && zoom == scale) return;
            var index = ready ? CurrentPage : 0;
            var offset = ready ? PageOffset : 0;
            var horizontal = ScrollableWidth > 0 ? HorizontalOffset / ScrollableWidth : 0;
            fitWidth = fit;
            zoom = scale;
            layoutWidth = width;
            layoutHeight = height;
            var top = 0.0;
            var widest = 0.0;
            for (var i = 0; i < ratios.Length; i++)
            {
                var ratio = Math.Max(.001, ratios[i]);
                widths[i] = (fit ? width : Math.Min(width, height / ratio)) * zoom;
                heights[i] = Math.Max(1, widths[i] * ratio);
                tops[i] = top;
                top += heights[i] + Gap;
                widest = Math.Max(widest, widths[i]);
            }
            pages.Width = widest + 24;
            pages.Height = tops[tops.Length - 1] + Math.Max(ActualHeight, heights[heights.Length - 1] + Gap);
            foreach (var pair in photos) ArrangePage(pair.Key, pair.Value);
            if (ready) ScrollToPage(index, offset, horizontal, true);
        }

        public void ScrollToPage(int index, double offset, double horizontal, bool fullPage)
        {
            Adjusting = true;
            try
            {
                UpdateLayout();
                var range = fullPage ? heights[index] : Math.Max(0, heights[index] + 27 - ViewportHeight);
                ScrollToVerticalOffset(tops[index] + Math.Min(Math.Max(0, heights[index] - 1), Math.Max(0, Math.Min(1, offset)) * range));
                ScrollToHorizontalOffset(ScrollableWidth * Math.Max(0, Math.Min(1, horizontal)));
                UpdateLayout();
            }
            finally { Adjusting = false; }
            ready = true;
            RefreshPages();
        }

        public void Close()
        {
            closed = true;
            photos.Clear();
            renderedWidths.Clear();
            pages.Children.Clear();
        }

        private int PageAt(double offset)
        {
            var index = Array.BinarySearch(tops, offset);
            return index >= 0 ? index : Math.Max(0, ~index - 1);
        }

        private void ArrangePage(int index, Image image)
        {
            image.Width = widths[index];
            image.Height = heights[index];
            Canvas.SetLeft(image, (pages.Width - image.Width) / 2);
            Canvas.SetTop(image, tops[index]);
        }

        public void ShowPreview(int index, BitmapSource bitmap)
        {
            showImage(CreateImage(index), bitmap);
            renderedWidths[index] = bitmap.PixelWidth;
        }

        private Image CreateImage(int index)
        {
            var image = new Image { Stretch = Stretch.Fill, Effect = shadow };
            AutomationProperties.SetName(image, "עמוד " + (index + 1));
            ArrangePage(index, image);
            photos.Add(index, image);
            pages.Children.Add(image);
            return image;
        }

        private async void RefreshPages()
        {
            if (closed) return;
            var first = CurrentPage;
            var last = PageAt(VerticalOffset + ViewportHeight);
            var start = Math.Max(0, first - 1);
            var end = Math.Min(ratios.Length - 1, last + 1);
            foreach (var index in photos.Keys.Where(i => i < start || i > end).ToArray())
            {
                pages.Children.Remove(photos[index]);
                photos.Remove(index);
                renderedWidths.Remove(index);
            }
            if (rendering) return;
            var order = Enumerable.Range(first, last - first + 1);
            if (end > last) order = order.Concat(new[] { end });
            if (start < first) order = order.Concat(new[] { start });
            foreach (var index in order)
            {
                var maximum = index < first || index > last ? 768 : 3584;
                var requested = Math.Min(maximum, Math.Max(128, (int)Math.Ceiling(widths[index] * 1.25 / 128) * 128));
                int available;
                if (renderedWidths.TryGetValue(index, out available) && available >= requested) continue;
                Image image;
                if (!photos.TryGetValue(index, out image)) image = CreateImage(index);
                rendering = true;
                try
                {
                    var bitmap = await renderPage(index, requested);
                    Image live;
                    if (!closed && photos.TryGetValue(index, out live) && ReferenceEquals(live, image))
                    {
                        renderedWidths[index] = requested;
                        showImage(image, bitmap);
                    }
                }
                catch (Exception ex)
                {
                    if (photos.ContainsKey(index))
                    {
                        renderedWidths[index] = requested;
                        report(ex.Message);
                    }
                }
                finally { rendering = false; }
                // Recheck the live scroll position before rendering the next page.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                RefreshPages();
                return;
            }
        }
    }
}
