using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dafdefet
{
    [Flags]
    enum ReaderChange { None = 0, View = 1, Typography = 2, Width = 4, Direction = 8 }

    sealed partial class MainWindow
    {
        private bool settingsOpen, dismissSettingsOnMouseUp;
        private Border settingsPane;
        private ScrollViewer settingsScroll;
        private SizeChangedEventHandler fitSettings;
        private ReaderChange readerChanges;
        private DispatcherOperation readerSettingsOperation;
        private Action<int> selectSpreadSetting;

        private void Settings(bool reading)
        {
            if (reading != (active != null)) return;
            if (settingsOpen) { CloseSettings(); return; }
            settingsOpen = true;
            AttachSettings(0);
            if (active != null) FitReaderPanel();
        }

        private void CloseSettings()
        {
            settingsOpen = false;
            RemoveSettingsPane();
            if (active != null) FitReaderPanel();
        }

        private void OnSettingsMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            dismissSettingsOnMouseUp = false;
            if (settingsPane == null || collectionDialog != null) return;

            // Follow logical parents too: a settings ComboBox can place its list in a popup.
            for (var element = e.OriginalSource as DependencyObject; element != null;)
            {
                if (ReferenceEquals(element, settingsPane)) return;
                element = LogicalTreeHelper.GetParent(element) ??
                    (element is Visual ? VisualTreeHelper.GetParent(element) : null);
            }

            dismissSettingsOnMouseUp = true;
            e.Handled = true;
        }

        private void OnSettingsMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || !dismissSettingsOnMouseUp) return;
            dismissSettingsOnMouseUp = false;
            e.Handled = true;
            if (settingsOpen) CloseSettings();
        }

        private void RemoveSettingsPane()
        {
            if (shell != null && fitSettings != null) shell.SizeChanged -= fitSettings;
            if (shell != null && settingsPane != null) shell.Children.Remove(settingsPane);
            fitSettings = null;
            settingsPane = null;
            settingsScroll = null;
            selectSpreadSetting = null;
        }

        private void AttachSettings(double offset)
        {
            if (!settingsOpen) return;
            var reading = active != null;
            var dock = new DockPanel();

            var heading = new DockPanel { Margin = new Thickness(15, 12, 15, 9) };
            var icon = IconTile("settings", 32);
            icon.Margin = new Thickness(0, 0, 8, 0);
            heading.Children.Add(icon);
            var close = WithIcon("סגירת ההגדרות", "close", CloseSettings, iconOnly: true);
            close.Background = Brushes.Transparent;
            close.BorderBrush = Brushes.Transparent;
            close.Margin = new Thickness(0);
            DockPanel.SetDock(close, Dock.Right);
            heading.Children.Add(close);
            heading.Children.Add(Text(reading ? "הגדרות קריאה" : "הגדרות דפדפת", 18, ink, true));
            DockPanel.SetDock(heading, Dock.Top);
            dock.Children.Add(heading);

            var note = Text("השינויים נשמרים אוטומטית", 12, muted);
            note.Margin = new Thickness(17, 5, 17, 10);
            DockPanel.SetDock(note, Dock.Bottom);
            dock.Children.Add(note);

            var controls = Stack();
            controls.Margin = new Thickness(15, 0, 15, 4);
            var themes = new[] { "light", "sepia", "dark" };
            var theme = Math.Max(0, Array.IndexOf(themes, Prefs.Theme));
            SettingRow(controls, "ערכת צבעים", Segments(new[] { "בהיר", "ספיה", "כהה" }, theme,
                value => ApplyVisualPreference(() => Prefs.Theme = themes[value], palette: true)));
            SettingRow(controls, "מסנן אור כחול", Segments(new[] { "כבוי", "חלש", "בינוני", "חזק" }, Prefs.FilterLevel,
                value => ApplyVisualPreference(() =>
                {
                    Prefs.BlueLightLevel = value;
                    Prefs.BlueLightFilter = value > 0;
                }, filter: true)));
            if (!reading)
                SettingRow(controls, "כריכות ספרים", Segments(new[] { "כריכה מקורית", "טקסט בלבד" }, Prefs.SimpleCovers ? 1 : 0,
                    value => ApplyVisualPreference(() => Prefs.SimpleCovers = value == 1, covers: true)));

            SettingRow(controls, "פריסת קריאה", Segments(new[] { "רגילה", "שני עמודים" }, Prefs.TwoPages ? 1 : 0,
                value => SetTwoPages(value == 1), out selectSpreadSetting));
            if (!reading || pdf != null)
                SettingRow(controls, "גלילת PDF בתצוגה רגילה", Segments(new[] { "עמוד בודד", "גלילה רציפה" },
                    Prefs.ContinuousPdf ? 1 : 0, value => ApplyVisualPreference(() => Prefs.ContinuousPdf = value == 1,
                        readerChange: pdf != null && !Prefs.TwoPages ? ReaderChange.View : ReaderChange.None)));
            if (reading && epub == null)
            {
                var order = new[] { "auto", "rtl", "ltr" };
                var selection = Math.Max(0, Array.IndexOf(order, Prefs.Direction));
                SettingRow(controls, "סדר העמודים", Choice("סדר העמודים", new[] { "אוטומטי", "מימין לשמאל", "משמאל לימין" },
                    selection, value => ApplyVisualPreference(() => Prefs.Direction = order[value], readerChange: ReaderChange.Direction)));
            }
            if (!reading || epub != null)
            {
                controls.Children.Add(new Border { Height = 1, Background = border, Margin = new Thickness(0, 6, 0, 4) });
                SettingRow(controls, "גלילה בתצוגה רגילה", Segments(new[] { "בתוך הפרק", "רציפה בין פרקים" },
                    Prefs.ContinuousEpub ? 1 : 0, value => ApplyVisualPreference(() => Prefs.ContinuousEpub = value == 1,
                        readerChange: Prefs.TwoPages ? ReaderChange.None : ReaderChange.View)));
                SliderRow(controls, "גודל טקסט EPUB", 12, 40, 1, Prefs.TextSize,
                    value => ApplyVisualPreference(() => Prefs.TextSize = (int)value, readerChange: ReaderChange.Typography));
                SliderRow(controls, "מרווח שורות", 1.1, 2.5, .05, Prefs.LineSpacing,
                    value => ApplyVisualPreference(() => Prefs.LineSpacing = value, readerChange: ReaderChange.Typography));
                SliderRow(controls, "רוחב קריאה", 340, 1100, 20, Prefs.PageWidth,
                    value => ApplyVisualPreference(() => Prefs.PageWidth = (int)value, readerChange: ReaderChange.Width));
                var fonts = new[] { "Georgia", "Segoe UI", "Arial", "David", "Times New Roman" };
                var font = Math.Max(0, Array.IndexOf(fonts, Prefs.Font));
                var directions = new[] { "auto", "rtl", "ltr" };
                var direction = Math.Max(0, Array.IndexOf(directions, Prefs.Direction));
                SettingRow(controls, "גופן", Choice("גופן", fonts, font,
                    value => ApplyVisualPreference(() => Prefs.Font = fonts[value], readerChange: ReaderChange.Typography)));
                SettingRow(controls, "כיוון טקסט", Choice("כיוון טקסט", new[] { "אוטומטי", "מימין לשמאל", "משמאל לימין" },
                    direction, value => ApplyVisualPreference(() => Prefs.Direction = directions[value], readerChange: ReaderChange.Direction)));
            }

            var scrolling = new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            settingsScroll = scrolling;
            dock.Children.Add(scrolling);
            var frame = Frame(dock, surface, 16, new Thickness(0));
            settingsPane = frame;
            Panel.SetZIndex(frame, 11);
            Put(shell, frame, 1);
            fitSettings = delegate { FitSettingsPane(frame); };
            shell.SizeChanged += fitSettings;
            FitSettingsPane(frame);
            if (offset > 0)
                Dispatcher.BeginInvoke(new Action(() => scrolling.ScrollToVerticalOffset(offset)), DispatcherPriority.Loaded);
        }

        private void FitSettingsPane(Border frame)
        {
            var width = shell.ActualWidth > 1 ? shell.ActualWidth : ActualWidth;
            var height = Math.Max(96, shell.ActualHeight - header.ActualHeight);
            if (shell.ActualHeight <= 1) height = Math.Max(170, ActualHeight - 90);
            var narrow = width < 665;
            frame.Width = Math.Min(376, Math.Max(230, width - 24));
            frame.MaxHeight = Math.Max(112, height * (narrow ? .57 : .94) - 16);
            frame.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Right;
            frame.VerticalAlignment = narrow ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            frame.Margin = new Thickness(10, 7, 13, 9);
            frame.Effect = popoverShadow;
        }

        private void ApplyVisualPreference(Action change, bool palette = false, bool covers = false, bool filter = false,
            ReaderChange readerChange = ReaderChange.None)
        {
            change();
            ScheduleSave(280);
            if (filter) ApplyBlueLightFilter();
            if (palette || filter) ApplyPalette();
            if (palette || filter) ApplyCaption();
            if (active != null)
            {
                readerChanges |= readerChange;
                QueueReaderSettings();
            }
            else if (covers)
            {
                shelfCards.Clear();
                RenderCards();
            }
        }

        private void QueueReaderSettings()
        {
            if (active == null || readerBusy || readerChanges == ReaderChange.None || readerSettingsOperation != null) return;
            readerSettingsOperation = Dispatcher.BeginInvoke(new Action(RefreshReaderSettings), DispatcherPriority.Background);
        }

        private void CancelReaderSettings()
        {
            if (readerSettingsOperation != null) readerSettingsOperation.Abort();
            readerSettingsOperation = null;
            readerChanges = ReaderChange.None;
        }

        private async void RefreshReaderSettings()
        {
            readerSettingsOperation = null;
            if (active == null || readerBusy) return;
            var changes = readerChanges;
            readerChanges = ReaderChange.None;
            if ((changes & ReaderChange.View) != 0 && ReaderViewMatchesPreferences()) changes &= ~ReaderChange.View;
            if (changes == ReaderChange.None) return;
            try
            {
                if (pdf != null && (changes & ReaderChange.View) == 0)
                {
                    UpdatePdfDirection();
                    return;
                }
                if (epub != null && (changes & (ReaderChange.View | ReaderChange.Direction)) == 0 &&
                    ReflowEpub(changes))
                    return;
                CapturePosition();
                await RunNavigation(active.Position, active.Offset, active.Horizontal, fullChapter: active.FullChapterOffset,
                    reuseChapter: changes == ReaderChange.View, readingAnchor: CaptureEpubAnchor());
            }
            catch (Exception ex) { Notify("עדכון תצוגת הקריאה נכשל. " + ex.Message); }
        }

        private bool ReaderViewMatchesPreferences()
        {
            if (epub != null)
                return Prefs.TwoPages ? epubSpread != null :
                    epubSpread == null && (continuousView != null) == Prefs.ContinuousEpub;
            return (continuousPdfView != null) == (Prefs.ContinuousPdf && !Prefs.TwoPages) &&
                pdfSpread == (Prefs.TwoPages && active.Units > 1);
        }

        private WrapPanel Segments(string[] labels, int initial, Action<int> changed)
        {
            Action<int> select;
            return Segments(labels, initial, changed, out select);
        }

        private WrapPanel Segments(string[] labels, int initial, Action<int> changed, out Action<int> select)
        {
            var group = new WrapPanel();
            var buttons = new Button[labels.Length];
            var current = initial;
            Action paint = () =>
            {
                for (var i = 0; i < buttons.Length; i++)
                {
                    buttons[i].Background = i == current ? soft : surface;
                    buttons[i].BorderBrush = i == current ? shelfAccent : border;
                    buttons[i].Foreground = i == current ? accentText : ink;
                }
            };
            for (var i = 0; i < labels.Length; i++)
            {
                var index = i;
                var button = Button(labels[i], () =>
                {
                    if (index == current) return;
                    current = index;
                    paint();
                    changed(current);
                });
                button.FontSize = 12;
                button.MinHeight = 29;
                button.Padding = new Thickness(8, 3, 8, 3);
                button.Margin = new Thickness(0, 0, 5, 3);
                buttons[i] = button;
                group.Children.Add(button);
            }
            paint();
            select = value => { current = value; paint(); };
            return group;
        }

        private void SettingRow(StackPanel parent, string label, FrameworkElement input)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 1) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var name = Text(label, 12, muted, true);
            name.TextWrapping = TextWrapping.Wrap;
            row.Children.Add(name);
            Grid.SetColumn(input, 1);
            row.Children.Add(input);
            parent.Children.Add(row);
        }

        private void SliderRow(StackPanel parent, string label, double min, double max, double interval, double value,
            Action<double> changed)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(Text(label, 12, muted, true));
            var amount = Text(value.ToString("0.##"), 12, accentText, true);
            amount.HorizontalAlignment = HorizontalAlignment.Right;
            row.Children.Add(amount);
            parent.Children.Add(row);
            var slider = StyleMeter(new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = interval,
                SmallChange = interval, LargeChange = interval * 2, IsSnapToTickEnabled = true, Margin = new Thickness(0, 0, 0, 1) });
            System.Windows.Automation.AutomationProperties.SetName(slider, label);
            slider.ValueChanged += delegate
            {
                amount.Text = slider.Value.ToString("0.##");
                changed(slider.Value);
            };
            parent.Children.Add(slider);
        }
    }
}
