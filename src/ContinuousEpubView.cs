using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Dafdefet
{
    sealed class EpubChapterView
    {
        public int Index { get; private set; }
        public EpubFlow Flow { get; private set; }
        public FlowDocumentScrollViewer Viewer { get; private set; }

        public EpubChapterView(int index, EpubFlow flow, FlowDocumentScrollViewer viewer)
        {
            Index = index;
            Flow = flow;
            Viewer = viewer;
        }
    }

    sealed class ContinuousEpubView : ScrollViewer
    {
        private readonly List<EpubChapterView> chapters = new List<EpubChapterView>();
        private readonly StackPanel pages = new StackPanel();
        private readonly Border tail = new Border { IsHitTestVisible = false };
        private readonly int count;
        private readonly Func<int, bool, Task<EpubChapterView>> loadChapter;
        private readonly Action<string> report;
        private bool loading, closed, ready;
        private bool? pendingScrollDirection;
        private double restorationTail;
        public bool Adjusting { get; private set; }
        public IEnumerable<EpubChapterView> Chapters { get { return chapters; } }

        public ContinuousEpubView(int count, EpubChapterView current,
            Func<int, bool, Task<EpubChapterView>> loadChapter, Action<string> report)
        {
            this.count = count;
            this.loadChapter = loadChapter;
            this.report = report;
            Content = pages;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalContentAlignment = HorizontalAlignment.Stretch;
            FlowDirection = FlowDirection.LeftToRight;
            PanningMode = PanningMode.VerticalOnly;
            pages.Children.Add(tail);
            Insert(0, current);
            PreviewMouseWheel += Wheel;
            ScrollChanged += Scrolled;
        }

        public async void BeginScrolling()
        {
            if (ready) return;
            ready = true;
            // Paint the current chapter before formatting its neighbors.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.SystemIdle);
            await LoadAdjacent(true, true);
            await LoadAdjacent(false, true);
        }

        public void Close() { closed = true; }
        public void Detach(EpubChapterView chapter) { Remove(chapters.IndexOf(chapter)); }
        public EpubChapterView FindChapter(int index) { return chapters.Find(chapter => chapter.Index == index); }

        public EpubChapterView VisibleChapter()
        {
            EpubChapterView current = null;
            foreach (var chapter in chapters)
            {
                if (current != null && ChapterTop(chapter) > VerticalOffset + 2) break;
                current = chapter;
            }
            return current;
        }

        public double ChapterOffset(EpubChapterView chapter)
        {
            return Math.Max(0, Math.Min(1, ChapterScroll(chapter) / Math.Max(1, chapter.Viewer.ActualHeight)));
        }

        public double ChapterScroll(EpubChapterView chapter) { return VerticalOffset - ChapterTop(chapter); }

        public void ScrollToChapter(EpubChapterView chapter, double offset, bool fullChapter)
        {
            UpdateLayout();
            var height = chapter.Viewer.ActualHeight;
            var range = fullChapter ? height : Math.Max(0, height - ViewportHeight);
            ScrollWithinChapter(chapter, range * Math.Max(0, Math.Min(1, offset)));
            UpdateLayout();
        }

        public void ScrollWithinChapter(EpubChapterView chapter, double offset)
        {
            var target = Math.Max(0, ChapterTop(chapter) + offset);
            ReserveRestorationSpace(target);
            FitTail();
            ScrollToVerticalOffset(target);
        }

        public void ScrollBy(double amount)
        {
            if (amount == 0) return;
            TryLoad(amount > 0);
            ScrollToVerticalOffset(VerticalOffset + amount);
        }

        private double ChapterTop(EpubChapterView chapter)
        {
            return chapter.Viewer.TranslatePoint(new Point(), pages).Y;
        }

        private void Insert(int slot, EpubChapterView chapter)
        {
            chapters.Insert(slot, chapter);
            pages.Children.Insert(slot, chapter.Viewer);
        }

        private void Remove(int slot)
        {
            chapters.RemoveAt(slot);
            pages.Children.RemoveAt(slot);
        }

        private void FitTail()
        {
            if (chapters.Count == 0) return;
            tail.Height = Math.Max(restorationTail, ViewportHeight - chapters[chapters.Count - 1].Viewer.ActualHeight);
        }

        private void ReserveRestorationSpace(double target)
        {
            var last = chapters[chapters.Count - 1];
            // The following chapter may still be loading. Keep the restored viewport from clamping
            // to the current extent and moving again when the chapter appears.
            restorationTail = last.Index + 1 < count
                ? Math.Max(0, target + ViewportHeight - ChapterTop(last) - last.Viewer.ActualHeight) : 0;
        }

        private void Wheel(object sender, MouseWheelEventArgs e)
        {
            var lines = SystemParameters.WheelScrollLines;
            var step = lines < 0 ? ViewportHeight : lines * 22;
            ScrollBy(-e.Delta / 120.0 * step);
            e.Handled = true;
        }

        private void Scrolled(object sender, ScrollChangedEventArgs e)
        {
            if (!ready || Adjusting || e.OriginalSource != this) return;
            if (e.ViewportHeightChange != 0 || e.ExtentHeightChange != 0) FitTail();
            if (e.VerticalChange != 0) TryLoad(e.VerticalChange > 0);
        }

        private async void TryLoad(bool forward)
        {
            if (loading)
            {
                pendingScrollDirection = forward;
                return;
            }
            await LoadAdjacent(forward, false);
        }

        private async Task LoadAdjacent(bool forward, bool preload)
        {
            if (!ready || closed || loading || Adjusting || chapters.Count == 0) return;
            var room = Math.Max(80, ViewportHeight * .55);
            if (!preload && (forward ? ScrollableHeight - VerticalOffset > room : VerticalOffset > room)) return;
            var next = forward ? chapters[chapters.Count - 1].Index + 1 : chapters[0].Index - 1;
            if (next < 0 || next >= count) return;

            loading = true;
            try
            {
                var chapter = await loadChapter(next, true);
                if (closed || chapter == null) return;
                if (forward && chapters.Count < 5)
                {
                    Adjusting = true;
                    Insert(chapters.Count, chapter);
                    UpdateLayout();
                    ReserveRestorationSpace(VerticalOffset);
                    FitTail();
                    return;
                }
                UpdateLayout();
                var visible = VisibleChapter();
                var originalTop = ChapterTop(visible);
                var originalScroll = VerticalOffset;
                Adjusting = true;
                Insert(forward ? chapters.Count : 0, chapter);
                UpdateLayout();
                var anchor = chapters.IndexOf(visible);
                // Retain the visible range and at least one chapter in either direction.
                while (chapters.Count > 5)
                {
                    if (forward && anchor > 1)
                    {
                        Remove(0);
                        anchor--;
                    }
                    else if (!forward && anchor < chapters.Count - 2 &&
                            ChapterTop(chapters[chapters.Count - 1]) >
                            ChapterTop(visible) + (originalScroll - originalTop) + ViewportHeight)
                    {
                        Remove(chapters.Count - 1);
                    }
                    else break;
                    UpdateLayout();
                }
                if (forward) ReserveRestorationSpace(originalScroll + ChapterTop(visible) - originalTop);
                FitTail();
                UpdateLayout();
                ScrollToVerticalOffset(originalScroll + ChapterTop(visible) - originalTop);
                UpdateLayout();
            }
            catch (Exception ex)
            {
                if (!closed) report(ex.Message);
            }
            finally
            {
                Adjusting = false;
                loading = false;
                var pending = pendingScrollDirection;
                pendingScrollDirection = null;
                if (pending.HasValue) TryLoad(pending.Value);
            }
        }
    }
}
