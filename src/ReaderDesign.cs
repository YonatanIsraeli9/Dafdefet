using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private Slider readerMeter;
        private DispatcherTimer meterTimer;
        private bool updatingMeter;
        private int? pendingMeterTarget;
        private TextBlock readerSubtitle;

        private void ReaderHeader()
        {
            header.Background = readerChrome;
            ApplyCaption();
            header.Padding = new Thickness(23, 9, 23, 9);
            AutomationProperties.SetName(toolbar, "כלי קריאה");
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            AddRow(row, GridLength.Auto);
            AddRow(row, GridLength.Auto);
            header.Child = row;

            var identity = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var back = WithIcon("חזרה לספרייה", "back", ExitReader, iconOnly: true);
            back.Background = soft;
            back.BorderBrush = Brushes.Transparent;
            back.Margin = new Thickness(0, 0, 12, 0);
            identity.Children.Add(back);
            var labels = Stack();
            var title = Text(active.Title, 18, ink, true);
            title.ToolTip = active.Title;
            labels.Children.Add(title);
            readerSubtitle = Text("", 12, muted);
            readerSubtitle.Margin = new Thickness(0, 2, 0, 0);
            labels.Children.Add(readerSubtitle);
            identity.Children.Add(labels);
            Put(row, identity, 0);

            toolbar.HorizontalAlignment = HorizontalAlignment.Left;
            toolbar.Children.Add(ReaderTool(epub == null ? "מעבר לעמוד" : "תוכן העניינים", "toc", () => TogglePanel("contents")));
            toolbar.Children.Add(ReaderTool("סימניות", "bookmark", () => TogglePanel("marks")));
            if (epub != null) toolbar.Children.Add(ReaderTool("חיפוש בספר", "search", () => TogglePanel("search")));
            spreadButton = ReaderTool("תצוגת שני עמודים", "spread", ChangeSpreadMode);
            StyleSpreadButton();
            toolbar.Children.Add(spreadButton);
            toolbar.Children.Add(ReaderTool("הגדרות קריאה", "settings", () => Settings(true)));
            var focus = ReaderTool("מסך מלא", "focus", ToggleFocus);
            focus.ToolTip = "מסך מלא (F11)";
            toolbar.Children.Add(focus);
            Put(row, toolbar, 0, 1);
            row.SizeChanged += delegate
            {
                var compact = row.ActualWidth < 486;
                Grid.SetRow(toolbar, compact ? 1 : 0);
                Grid.SetColumn(toolbar, compact ? 0 : 1);
                Grid.SetColumnSpan(toolbar, compact ? 2 : 1);
                Grid.SetColumnSpan(identity, compact ? 2 : 1);
                toolbar.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                toolbar.Margin = compact ? new Thickness(0, 6, 0, 0) : new Thickness(9, 0, 0, 0);
            };
        }

        private Button ReaderTool(string label, string glyph, Action click)
        {
            var button = WithIcon(label, glyph, click, iconOnly: true);
            button.Background = readerChrome;
            button.BorderBrush = border;
            return button;
        }

        private Slider CreateReaderMeter()
        {
            if (meterTimer != null) meterTimer.Stop();
            pendingMeterTarget = null;
            var book = active;
            var meter = StyleMeter(new Slider
            {
                Minimum = 0, Maximum = Math.Max(1, book.Units - 1), IsSnapToTickEnabled = true, TickFrequency = 1,
                SmallChange = 1, LargeChange = 1, Width = epub == null ? 112 : 184,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                Value = book.Position, IsEnabled = book.Units > 1, ToolTip = "מעבר למיקום בספר"
            });
            meter.IsDirectionReversed = epub == null ? IsPdfRtl :
                Prefs.Direction == "rtl" || Prefs.Direction == "auto" && epub.IsRtl;
            AutomationProperties.SetName(meter, "מעבר למיקום בספר");

            var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            delay.Tick += async delegate
            {
                if (!ReferenceEquals(active, book) || !ReferenceEquals(readerMeter, meter)) { delay.Stop(); return; }
                if (Mouse.LeftButton == MouseButtonState.Pressed || readerBusy) return;
                delay.Stop();
                var target = pendingMeterTarget;
                pendingMeterTarget = null;
                if (target.HasValue && target.Value != book.Position) await Navigate(target.Value);
            };
            meter.ValueChanged += delegate
            {
                if (updatingMeter) return;
                pendingMeterTarget = (int)Math.Round(meter.Value);
                delay.Stop();
                delay.Start();
            };
            meterTimer = delay;
            return meter;
        }

        private void UpdateReaderDesign(string caption)
        {
            readerSubtitle.Text = string.IsNullOrWhiteSpace(active.Author) ? caption : active.Author + "  ·  " + caption;
            StyleSpreadButton();
            if (readerMeter == null) return;
            if (epub == null) readerMeter.IsDirectionReversed = IsPdfRtl;
            if (pendingMeterTarget.HasValue) return;
            updatingMeter = true;
            readerMeter.Value = active.Position;
            updatingMeter = false;
        }
    }
}
