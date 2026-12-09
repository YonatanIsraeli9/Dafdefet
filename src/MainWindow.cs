using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

[assembly: System.Reflection.AssemblyTitle("Dafdefet")]
[assembly: System.Reflection.AssemblyDescription("Hebrew EPUB and PDF reader")]
[assembly: System.Reflection.AssemblyVersion("1.6.2.0")]

namespace Dafdefet
{
    static class Program
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr process, uint exitCode);

        [STAThread]
        public static void Main(string[] args)
        {
            bool created;
            using (var gate = new System.Threading.Mutex(true, @"Local\Dafdefet.Library", out created))
            {
                if (!created)
                {
                    MessageBox.Show("דפדפת כבר פתוחה. אפשר לגרור ספר אל החלון הקיים.", "דפדפת");
                    return;
                }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dafdefet");
                    app.Run(new MainWindow(new Library(root), args));
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "דפדפת", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            FinishShutdown();
        }

        internal static void FinishShutdown(uint exitCode = 0)
        {
            if (!PdfBook.UsedWindowsPdf) return;
            // The Windows PDF runtime can stall process teardown after WPF has exited.
            // Reader state is already saved and the window and library mutex are closed.
            TerminateProcess(new IntPtr(-1), exitCode); // Windows pseudo-handle for the current process.
        }
    }

    sealed partial class MainWindow : Window
    {
        private readonly Library library;
        private Preferences Prefs { get { return library.Data.Preferences; } }
        private Grid shell;
        private WrapPanel toolbar;
        private Border warmingLayer;
        private ContentControl body;
        private TextBlock status;
        private WrapPanel cards;
        private TextBlock shelfCount;
        private TextBox filterBox;
        private string filter = "", format = "", collection = "";
        private string sort;
        private bool recentlyOnly, importing, readerBusy;
        private readonly System.Windows.Threading.DispatcherTimer saveTimer;

        public MainWindow(Library library, string[] paths)
        {
            this.library = library;
            sort = Prefs.ShelfSort ?? "recent";
            Title = "דפדפת";
            Width = Math.Min(1200, Math.Max(340, SystemParameters.WorkArea.Width - 38));
            Height = Math.Min(810, Math.Max(320, SystemParameters.WorkArea.Height - 38));
            MinWidth = Math.Min(395, Width);
            MinHeight = Math.Min(330, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FlowDirection = FlowDirection.RightToLeft;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            AllowDrop = true;
            var icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location);
            if (icon != null)
            {
                using (icon) Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            }
            saveTimer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background);
            saveTimer.Tick += delegate { saveTimer.Stop(); Save(false); };
            InitializePaletteResources();
            ConfigureReadingActivity();
            Closing += delegate
            {
                StopReadingTime();
                CapturePosition();
                saveTimer.Stop();
                CancelReaderSettings();
                CancelMeterNavigation();
                Save(true);
            };
            Closed += delegate
            {
                ReleaseReader();
                Content = null;
            };
            SourceInitialized += delegate { ApplyCaption(); };
            Loaded += delegate { WindowPlacement.CenterInWorkArea(this); };
            PreviewKeyDown += OnKey;
            DragOver += delegate(object sender, DragEventArgs e)
            {
                e.Effects = !importing && collectionDialog == null && e.Data.GetDataPresent(DataFormats.FileDrop)
                    ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            Drop += async delegate(object sender, DragEventArgs e)
            {
                var books = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (books != null && collectionDialog == null) await Import(books, active == null);
            };

            ShowLibrary();
            if (library.Recovered) Notify("נתוני הספרייה שוחזרו מהגיבוי הזמין. העותק הקודם נשמר בתיקיית הספרייה.");
            if (paths.Length > 0) Loaded += async delegate { await Import(paths, true); };
        }

        private static Brush Color(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }

        private TextBlock Text(string value, double size, Brush brush = null, bool bold = false)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = brush ?? ink,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
        }

        private Button Button(string value, Action action, bool primary = false)
        {
            var button = new Button
            {
                Content = value, Background = primary ? accent : surface, Foreground = primary ? accentInk : ink,
                BorderBrush = primary ? accent : border, BorderThickness = new Thickness(1),
                Padding = new Thickness(primary ? 17 : 13, 8, primary ? 17 : 13, 8), MinHeight = 36, Cursor = Cursors.Hand,
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0), FontWeight = FontWeights.SemiBold, Template = RoundedButtonSkin()
            };
            button.Click += delegate { action(); };
            return button;
        }

        private ControlTemplate ButtonTemplate(double radius)
        {
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.Name = "Frame";
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            frame.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(HorizontalAlignmentProperty, new System.Windows.Data.Binding("HorizontalContentAlignment")
                { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            presenter.SetBinding(VerticalAlignmentProperty, new System.Windows.Data.Binding("VerticalContentAlignment")
                { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            frame.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.OpacityProperty, .86, "Frame"));
            template.Triggers.Add(hover);
            var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            pressed.Setters.Add(new Setter(OpacityProperty, .74, "Frame"));
            template.Triggers.Add(pressed);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty, .46, "Frame"));
            template.Triggers.Add(disabled);
            var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, accent, "Frame"));
            template.Triggers.Add(focused);
            return template;
        }

        private TextBox Entry(string name, double width)
        {
            var box = new TextBox
            {
                Width = width, MinHeight = 36, Padding = new Thickness(10, 8, 10, 7),
                Background = surface, Foreground = ink, BorderBrush = border, CaretBrush = ink,
                BorderThickness = new Thickness(1), Template = EntrySkin,
                VerticalContentAlignment = VerticalAlignment.Center, ToolTip = name
            };
            AutomationProperties.SetName(box, name);
            return box;
        }

        private ComboBox Choice(string name, string[] labels, int selected, Action<int> changed)
        {
            var combo = new ComboBox { MinHeight = 36, Padding = new Thickness(11, 5, 9, 5), Margin = new Thickness(0, 0, 9, 5),
                Background = surface, BorderBrush = border, BorderThickness = new Thickness(1), Foreground = ink,
                Template = ChoiceSkin, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = name };
            AutomationProperties.SetName(combo, name);
            foreach (var label in labels) combo.Items.Add(new ComboBoxItem { Content = label, Foreground = ink, Template = ChoiceItemSkin,
                HorizontalContentAlignment = HorizontalAlignment.Stretch });
            combo.SelectedIndex = Math.Max(0, selected);
            combo.SelectionChanged += delegate { if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex); };
            return combo;
        }

        private static StackPanel Stack(Orientation orientation = Orientation.Vertical)
        {
            return new StackPanel { Orientation = orientation };
        }

        private static void AddRow(Grid grid, GridLength height)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        private static void Put(Grid grid, UIElement child, int row, int column = 0)
        {
            Grid.SetRow(child, row);
            Grid.SetColumn(child, column);
            grid.Children.Add(child);
        }

        private Border Frame(UIElement child, Brush fill, double radius, Thickness padding)
        {
            return new Border { Background = fill, CornerRadius = new CornerRadius(radius),
                BorderThickness = new Thickness(1), BorderBrush = border, Child = child, Padding = padding };
        }

        private void MakeShell()
        {
            var settingsOffset = settingsScroll == null ? 0 : settingsScroll.VerticalOffset;
            RemoveSettingsPane();
            ApplyPalette();
            Background = backdrop;
            Foreground = ink;
            shell = new Grid { Background = backdrop };
            AddRow(shell, GridLength.Auto);
            AddRow(shell, new GridLength(1, GridUnitType.Star));
            AddRow(shell, GridLength.Auto);
            header = new Border { Background = headerFill, BorderBrush = border,
                BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(32, 11, 32, 11) };
            toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            header.Child = toolbar;
            Put(shell, header, 0);
            body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch };
            Put(shell, body, 1);
            status = Text("", 13, muted);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(26, 6, 26, 6);
            status.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            Put(shell, status, 2);
            warmingLayer = AddWarmingLayer(shell);
            Content = shell;
            ApplyCaption();
            ApplyBlueLightFilter();
            AttachSettings(settingsOffset);
        }

        private Border AddWarmingLayer(Grid grid)
        {
            var layer = new Border { Background = Color("#44EAB326"), IsHitTestVisible = false,
                Visibility = Visibility.Collapsed };
            Grid.SetRow(layer, 1);
            Panel.SetZIndex(layer, 10);
            grid.Children.Add(layer);
            return layer;
        }

        private void ApplyBlueLightFilter()
        {
            var level = Prefs.FilterLevel;
            warmingLayer.Opacity = level / 3.0;
            warmingLayer.Visibility = level > 0 && active != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Notify(string text)
        {
            status.Text = text;
            status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Save(bool showError)
        {
            try { library.Save(); }
            catch (Exception ex)
            {
                if (showError) MessageBox.Show(this, ex.Message, "שמירת הספרייה נכשלה", MessageBoxButton.OK, MessageBoxImage.Error);
                else Notify("שמירת הספרייה נכשלה. " + ex.Message);
            }
        }

        private void ScheduleSave(int milliseconds = 650)
        {
            saveTimer.Stop();
            saveTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
            saveTimer.Start();
        }

        private async void SelectFiles()
        {
            if (importing || readerBusy) return;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "ספרים (EPUB, PDF)|*.epub;*.pdf", Multiselect = true, Title = "ייבוא ספרים לדפדפת"
            };
            if (dialog.ShowDialog(this) == true) await Import(dialog.FileNames, active == null);
        }

        private async Task Import(string[] paths, bool openSingle)
        {
            if (importing || readerBusy) return;
            importing = true;
            var errors = new List<string>();
            var previous = library.Data.Books.Count;
            Book last = null;
            try
            {
                foreach (var path in paths)
                {
                    Notify("מייבא את " + Path.GetFileName(path) + "…");
                    try
                    {
                        var item = await Task.Run(() => library.Import(path));
                        if (!library.Data.Books.Contains(item)) library.Data.Books.Add(item);
                        last = item;
                    }
                    catch (Exception ex) { errors.Add(Path.GetFileName(path) + " — " + ex.Message); }
                }
                Save(false);
                if (active == null) RenderCards();
            }
            finally { importing = false; }
            if (errors.Count > 0)
            {
                Notify("לא ניתן היה לייבא " + errors.Count + " קבצים.");
                MessageBox.Show(this, string.Join("\n\n", errors.Take(8)), "ייבוא ספרים", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            else if (last != null && paths.Length == 1 && openSingle) await OpenBook(last);
            else Notify("נוספו " + (library.Data.Books.Count - previous) + " ספרים.");
        }

        private string Prompt(string title, string label, string initial = "", bool password = false)
        {
            var dialog = new Window
            {
                Title = title, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, Width = 410, SizeToContent = SizeToContent.Height,
                Background = surface, Foreground = ink, FlowDirection = FlowDirection.RightToLeft,
                FontFamily = FontFamily, FontSize = FontSize, ShowInTaskbar = false
            };
            var panel = Stack();
            panel.Margin = new Thickness(24);
            panel.Children.Add(Text(label, 16, ink, true));
            var field = Entry(label, 350);
            field.Text = initial;
            var secret = new PasswordBox { Width = 350, MinHeight = 36, Padding = new Thickness(6), FlowDirection = FlowDirection.LeftToRight };
            Control input = password ? (Control)secret : field;
            input.Margin = new Thickness(0, 13, 0, 15);
            panel.Children.Add(input);
            var controls = Stack(Orientation.Horizontal);
            var ok = Button("אישור", () => dialog.DialogResult = true, true);
            ok.IsDefault = true;
            var cancel = Button("ביטול", () => dialog.DialogResult = false);
            cancel.IsCancel = true;
            controls.Children.Add(ok);
            controls.Children.Add(cancel);
            panel.Children.Add(controls);
            dialog.Content = panel;
            dialog.Loaded += delegate { input.Focus(); if (!password) field.SelectAll(); };
            return dialog.ShowDialog() == true ? (password ? secret.Password : field.Text.Trim()) : null;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (collectionDialog != null)
            {
                if (e.Key == Key.Escape)
                {
                    CloseCollectionDialog();
                    e.Handled = true;
                }
                return;
            }
            var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            var focused = Keyboard.FocusedElement;
            bool typing = focused is TextBox || focused is PasswordBox || focused is ComboBox || focused is Slider;
            if (control && e.Key == Key.O) SelectFiles();
            else if (control && e.Key == Key.F)
            {
                if (active == null) filterBox.Focus();
                else if (epub != null) OpenPanel("search");
                else OpenPanel("contents");
            }
            else if (settingsOpen && e.Key == Key.Escape) CloseSettings();
            else if (settingsPane != null && settingsPane.IsKeyboardFocusWithin) return;
            else if (active == null) return;
            else if (e.Key == Key.Escape)
            {
                if (panelMode != "") OpenPanel("");
                else if (focusMode) ToggleFocus();
                else ExitReader();
            }
            else if (e.Key == Key.F11) ToggleFocus();
            else if (control && e.Key == Key.D) AddBookmark();
            else if (!typing && (epubSpread != null || pdfSpread) &&
                (e.Key == Key.PageDown || e.Key == Key.PageUp))
                MoveUnit(e.Key == Key.PageDown ? 1 : -1);
            else if (!typing && continuousView != null && (e.Key == Key.PageDown || e.Key == Key.PageUp ||
                e.Key == Key.Down || e.Key == Key.Up || e.Key == Key.Space))
            {
                var forward = e.Key == Key.PageDown || e.Key == Key.Down ||
                    (e.Key == Key.Space && (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                var distance = e.Key == Key.Down || e.Key == Key.Up ? 42 : Math.Max(42, continuousView.ViewportHeight - 52);
                continuousView.ScrollBy(forward ? distance : -distance);
            }
            else if (!typing && continuousPdfView != null && (e.Key == Key.PageDown || e.Key == Key.PageUp ||
                e.Key == Key.Down || e.Key == Key.Up || e.Key == Key.Space || e.Key == Key.Home || e.Key == Key.End))
            {
                var view = continuousPdfView;
                if (e.Key == Key.Home) view.ScrollToTop();
                else if (e.Key == Key.End) view.ScrollToBottom();
                else
                {
                    var forward = e.Key == Key.PageDown || e.Key == Key.Down ||
                        (e.Key == Key.Space && (Keyboard.Modifiers & ModifierKeys.Shift) == 0);
                    var distance = e.Key == Key.Down || e.Key == Key.Up ? 42 : Math.Max(42, view.ViewportHeight - 52);
                    view.ScrollToVerticalOffset(view.VerticalOffset + (forward ? distance : -distance));
                }
            }
            else if (!typing && !readerBusy && (e.Key == Key.Left || e.Key == Key.Right))
                MoveUnit((e.Key == Key.Left) == (epub != null ? IsEpubRtl : IsPdfRtl) ? 1 : -1);
            else return;
            e.Handled = true;
        }
    }
}
