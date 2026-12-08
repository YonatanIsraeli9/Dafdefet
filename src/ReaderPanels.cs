using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private Border contentsPanel;
        private TextBox contentsNumber;
        private readonly Dictionary<int, List<Button>> contentsLinks = new Dictionary<int, List<Button>>();
        private int contentsPosition = -1;

        private void TogglePanel(string mode) { OpenPanel(panelMode == mode ? "" : mode); }

        private void OpenPanel(string mode)
        {
            if (active == null) return;
            if (side != null) readerGrid.Children.Remove(side);
            if (searchCancellation != null) searchCancellation.Cancel();
            panelMode = mode;
            side = null;
            if (mode.Length == 0) { FitReaderPanel(); return; }
            if (mode == "contents" && contentsPanel != null)
            {
                side = contentsPanel;
                Put(readerGrid, side, 0);
                FitReaderPanel();
                RefreshContentsPosition();
                return;
            }
            sidePanel = Stack();
            var title = mode == "contents" ? (epub == null ? "מעבר לעמוד" : "תוכן העניינים") :
                mode == "marks" ? "סימניות" : "חיפוש בספר";
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var close = ReaderTool("סגירת חלונית", "close", () => OpenPanel(""));
            AutomationProperties.SetName(close, "סגירת חלונית");
            close.MinHeight = 28;
            close.Padding = new Thickness(7, 0, 7, 0);
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(Text(title, 17, ink, true));
            sidePanel.Children.Add(header);
            var scroll = new ScrollViewer { Content = sidePanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            side = Frame(scroll, surface, 15, new Thickness(13, 13, 12, 12));
            side.Width = 223;
            side.Margin = new Thickness(10, 11, 0, 11);
            Put(readerGrid, side, 0);
            Panel.SetZIndex(side, 1);
            FitReaderPanel();
            if (mode == "contents")
            {
                contentsPanel = side;
                ShowContents();
                RefreshContentsPosition();
            }
            else if (mode == "marks") ShowBookmarks();
            else ShowSearch();
        }

        private void FitReaderPanel()
        {
            if (readerGrid == null || readingArea == null) return;
            var narrow = readerGrid.ActualWidth > 1 && readerGrid.ActualWidth < 710;
            // A side panel can use the EPUB's empty margin without resizing the document.
            const double panelWidth = 223;
            var scrollbarInset = SystemParameters.VerticalScrollBarWidth + 3;
            var spareMargin = epub != null && !Prefs.TwoPages &&
                (readerGrid.ActualWidth - Prefs.PageWidth) / 2 >= panelWidth + 10 + scrollbarInset;
            var overlay = narrow || spareMargin;
            Grid.SetColumn(readingArea, overlay ? 0 : 1);
            Grid.SetColumnSpan(readingArea, overlay ? 2 : 1);
            if (side != null)
            {
                side.Width = narrow ? Math.Min(228, Math.Max(170, readerGrid.ActualWidth * .68)) : panelWidth;
                side.Margin = new Thickness(spareMargin ? scrollbarInset : 10, 11, 0, 11);
                side.Visibility = narrow && settingsOpen ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        private Button PanelButton(string caption, Action action)
        {
            var button = Button("", action);
            button.Margin = new Thickness(0, 0, 0, 6);
            button.HorizontalContentAlignment = HorizontalAlignment.Right;
            var label = Text(caption, 13, ink);
            label.TextWrapping = TextWrapping.Wrap;
            label.MaxWidth = 164;
            button.Content = label;
            StylePanelButton(button, false);
            button.ToolTip = caption;
            AutomationProperties.SetName(button, caption);
            return button;
        }

        private void StylePanelButton(Button button, bool selected)
        {
            button.Background = selected ? soft : surface;
            button.BorderBrush = selected ? shelfAccent : Brushes.Transparent;
            var label = (TextBlock)button.Content;
            label.Foreground = selected ? accent : ink;
            label.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }

        private void ResetContentsPanel()
        {
            contentsPanel = null;
            contentsNumber = null;
            contentsLinks.Clear();
            contentsPosition = -1;
        }

        private void RefreshContentsPosition()
        {
            if (panelMode != "contents" || contentsNumber == null || active.Position == contentsPosition) return;
            List<Button> links;
            if (contentsLinks.TryGetValue(contentsPosition, out links))
                foreach (var link in links) StylePanelButton(link, false);
            contentsPosition = active.Position;
            if (contentsLinks.TryGetValue(contentsPosition, out links))
                foreach (var link in links) StylePanelButton(link, true);
            contentsNumber.Text = (contentsPosition + 1).ToString(CultureInfo.InvariantCulture);
        }

        private void ShowContents()
        {
            if (epub != null)
            {
                foreach (var item in epub.Contents)
                {
                    var link = PanelButton(item.Title, async () => await Navigate(item.Chapter, anchor: item.Anchor));
                    link.Margin = new Thickness(item.Depth * 7, 0, 0, 6);
                    sidePanel.Children.Add(link);
                    List<Button> links;
                    if (!contentsLinks.TryGetValue(item.Chapter, out links))
                        contentsLinks.Add(item.Chapter, links = new List<Button>());
                    links.Add(link);
                }
            }

            var row = Stack(Orientation.Horizontal);
            var field = Entry(epub == null ? "מספר עמוד" : "מספר פרק", 77);
            contentsNumber = field;
            field.FlowDirection = FlowDirection.LeftToRight;
            field.Margin = new Thickness(0, 3, 9, 6);
            row.Children.Add(field);
            Action jump = async () =>
            {
                int number;
                if (!int.TryParse(field.Text, out number) || number < 1 || number > active.Units)
                {
                    Notify("יש להזין מספר בין 1 ל־" + active.Units + ".");
                    return;
                }
                await Navigate(number - 1);
            };
            field.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { jump(); e.Handled = true; } };
            row.Children.Add(Button(epub == null ? "מעבר לעמוד" : "מעבר לפרק", jump));
            if (epub != null) sidePanel.Children.Insert(1, row);
            else sidePanel.Children.Add(row);
        }

        private void AddBookmark()
        {
            if (active == null || readerBusy) return;
            CapturePosition();
            var label = epub == null ? "עמוד " + (active.Position + 1) : epub.Chapters[active.Position].Title;
            var mark = active.Bookmarks.FirstOrDefault(b => b.Position == active.Position &&
                Math.Abs(b.Offset - active.Offset) < .015 && Math.Abs(b.Horizontal - active.Horizontal) < .02);
            if (mark == null)
            {
                active.Bookmarks.Add(new Bookmark { Label = label, Position = active.Position,
                    Offset = active.Offset, Horizontal = active.Horizontal, FullChapterOffset = active.FullChapterOffset });
                Save(false);
                Notify("נוספה סימנייה ל״" + label + "״.");
            }
            else Notify("כבר קיימת סימנייה במיקום הזה.");
            if (panelMode == "marks") OpenPanel("marks");
        }

        private void ShowBookmarks()
        {
            if (active.Bookmarks.Count == 0)
            {
                var empty = Text("סימניות שתוסיף יופיעו כאן.", 13, muted);
                empty.TextWrapping = TextWrapping.Wrap;
                sidePanel.Children.Add(empty);
                return;
            }
            foreach (var mark in active.Bookmarks.OrderBy(m => m.Position).ThenBy(m => m.Offset))
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var more = Button("⋯", () => { });
                AutomationProperties.SetName(more, "אפשרויות סימנייה");
                more.Padding = new Thickness(5, 0, 5, 0);
                more.Click += delegate
                {
                    var menu = ThemedMenu();
                    menu.Items.Add(Menu("שינוי שם", () =>
                    {
                        var label = Prompt("עריכת סימנייה", "שם הסימנייה", mark.Label);
                        if (string.IsNullOrWhiteSpace(label)) return;
                        mark.Label = label;
                        Save(false);
                        OpenPanel("marks");
                    }));
                    menu.Items.Add(Menu("מחיקת סימנייה", () =>
                    {
                        active.Bookmarks.Remove(mark);
                        Save(false);
                        OpenPanel("marks");
                    }));
                    more.ContextMenu = menu;
                    more.ContextMenu.PlacementTarget = more;
                    menu.IsOpen = true;
                };
                DockPanel.SetDock(more, Dock.Left);
                row.Children.Add(more);
                var target = PanelButton(mark.Label, async () => await Navigate(mark.Position, mark.Offset, mark.Horizontal,
                    fullChapter: mark.FullChapterOffset));
                ((TextBlock)target.Content).MaxWidth = 128;
                row.Children.Add(target);
                sidePanel.Children.Add(row);
            }
        }

        private void ShowSearch()
        {
            var field = Entry("מילים לחיפוש ב־EPUB", 190);
            field.HorizontalAlignment = HorizontalAlignment.Right;
            sidePanel.Children.Add(field);
            var submit = Button("חיפוש בכל הספר", () => { });
            submit.Margin = new Thickness(0, 8, 0, 9);
            sidePanel.Children.Add(submit);
            var results = Stack();
            sidePanel.Children.Add(results);
            submit.Click += async delegate { await SearchBook(field.Text.Trim(), results); };
            field.KeyDown += async delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; await SearchBook(field.Text.Trim(), results); }
            };
            Dispatcher.BeginInvoke(new Action(() => field.Focus()), System.Windows.Threading.DispatcherPriority.Input);
        }

        private sealed class SearchMatch
        {
            public int Index;
            public string Title, Snippet;
        }

        private async Task SearchBook(string phrase, StackPanel results)
        {
            if (searchCancellation != null) searchCancellation.Cancel();
            results.Children.Clear();
            if (phrase.Length == 0) return;
            var stop = new CancellationTokenSource();
            searchCancellation = stop;
            var token = stop.Token;
            var document = epub;
            results.Children.Add(Text("מחפש…", 13, muted));
            try
            {
                var matches = await Task.Run(() =>
                {
                    var hits = new List<SearchMatch>();
                    for (var index = 0; index < document.Chapters.Count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        string text;
                        try { text = EpubFlow.SearchText(document.ReadChapter(index)); }
                        catch (System.IO.IOException) { continue; }
                        catch (System.Xml.XmlException) { continue; }
                        var at = text.IndexOf(phrase, StringComparison.CurrentCultureIgnoreCase);
                        if (at < 0) continue;
                        var start = Math.Max(0, at - 23);
                        hits.Add(new SearchMatch { Index = index, Title = document.Chapters[index].Title,
                            Snippet = (start > 0 ? "…" : "") + text.Substring(start, Math.Min(text.Length - start, phrase.Length + 60)) });
                        if (hits.Count == 100) break;
                    }
                    return hits;
                }, token);
                if (token.IsCancellationRequested || panelMode != "search") return;
                results.Children.Clear();
                if (matches.Count == 0) results.Children.Add(Text("לא נמצאו תוצאות", 13, muted));
                foreach (var match in matches)
                    results.Children.Add(PanelButton(match.Title + "\n" + match.Snippet, async () => await Navigate(match.Index, query: phrase)));
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    results.Children.Clear();
                    var error = Text(ex.Message, 13, muted);
                    error.TextWrapping = TextWrapping.Wrap;
                    results.Children.Add(error);
                }
            }
            finally
            {
                if (searchCancellation == stop) searchCancellation = null;
                stop.Dispose();
            }
        }
    }
}
