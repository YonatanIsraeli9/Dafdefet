using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private TextBlock statBookCount, statReadingTime, statReadingStreak;
        private TextBlock shelfHeading, shelfSubtitle, shelfTitle;
        private Button resumeButton, allBooksTab, recentBooksTab;
        private Book resumeBook;
        private WrapPanel collectionChips;
        private Border emptyShelf;
        private bool trulyEmptyShelf;
        private ScrollViewer libraryScroll;
        private readonly Dictionary<Book, Border> shelfCards = new Dictionary<Book, Border>();
        private readonly Dictionary<string, BitmapImage> thumbnails = new Dictionary<string, BitmapImage>();
        private static readonly string[,] coverPalettes =
        {
            { "#62776A", "#182A24" }, { "#536E86", "#182735" },
            { "#AA9560", "#4D3B24" }, { "#8C6974", "#422836" },
            { "#946853", "#492F26" }, { "#787192", "#363048" }
        };

        private void ShowLibrary()
        {
            shelfCards.Clear();
            emptyShelf = null;
            MakeShell();
            LibraryHeader();

            var page = Stack();
            page.MaxWidth = 1390;
            var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            libraryScroll = scroll;
            body.Content = scroll;

            var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var import = WithIcon("ייבוא ספרים", "plus", SelectFiles, true);
            import.MinHeight = 43;
            import.Effect = cardShadow;
            actions.Children.Add(import);
            resumeButton = WithIcon("המשך קריאה", "book", async () => await OpenBook(resumeBook));
            resumeButton.MinHeight = 43;
            actions.Children.Add(resumeButton);
            var title = Stack();
            var heading = shelfHeading = Text("", 35, ink, true);
            heading.TextWrapping = TextWrapping.Wrap;
            title.Children.Add(heading);
            var subtitle = shelfSubtitle = Text("", 15, muted);
            subtitle.TextWrapping = TextWrapping.Wrap;
            subtitle.Margin = new Thickness(0, 5, 0, 0);
            title.Children.Add(subtitle);
            var hero = ShelfRow(title, actions, 593);
            page.Children.Add(hero);
            var summary = ReadingSummary();
            page.Children.Add(summary);

            var filters = LibraryFilters();
            filters.VerticalAlignment = VerticalAlignment.Center;
            var sectionTitle = Stack();
            var shelf = shelfTitle = Text("", 25, ink, true);
            sectionTitle.Children.Add(shelf);
            shelfCount = Text("", 13, muted);
            shelfCount.Margin = new Thickness(0, 2, 0, 0);
            sectionTitle.Children.Add(shelfCount);
            var section = ShelfRow(sectionTitle, filters, 445);
            page.Children.Add(section);
            var chips = collectionChips = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            page.Children.Add(chips);

            cards = new WrapPanel();
            cards.SizeChanged += delegate { if (libraryScroll == scroll) FitBookCards(); };
            page.Children.Add(cards);
            Action density = () =>
            {
                if (libraryScroll != scroll) return;
                var height = scroll.ActualHeight;
                if (height <= 1) height = 600;
                var narrow = scroll.ActualWidth > 1 && scroll.ActualWidth < 680;
                var compact = height < 660;
                var gutter = narrow ? 17 : compact ? 27 : 38;
                page.Margin = new Thickness(gutter, compact ? 11 : 27, gutter, compact ? 10 : 36);
                hero.Margin = new Thickness(0, 0, 0, compact ? 8 : 22);
                heading.FontSize = narrow ? 25 : compact ? 29 : 35;
                subtitle.Visibility = height < 485 ? Visibility.Collapsed : Visibility.Visible;
                summary.Visibility = height < 465 ? Visibility.Collapsed : Visibility.Visible;
                summary.Margin = new Thickness(0, 0, 0, compact ? 6 : 23);
                section.Margin = new Thickness(0, 0, 0, compact ? 3 : 10);
                shelf.FontSize = compact ? 22 : 25;
                if (compact)
                {
                    shelfCount.Margin = new Thickness(0);
                    shelfCount.FontSize = 12;
                }
                else
                {
                    shelfCount.Margin = new Thickness(0, 2, 0, 0);
                    shelfCount.FontSize = 13;
                }
                chips.Margin = new Thickness(0, 0, 0, compact ? 7 : 14);
                FitBookCards();
            };
            scroll.SizeChanged += delegate { density(); };
            RefreshShelf();
            density();
        }

        private static Grid ShelfRow(UIElement heading, WrapPanel actions, double threshold)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            AddRow(row, GridLength.Auto);
            AddRow(row, GridLength.Auto);
            Put(row, heading, 0);
            Put(row, actions, 0, 1);
            row.SizeChanged += delegate
            {
                var stacked = row.ActualWidth < threshold;
                Grid.SetColumnSpan(heading, stacked ? 2 : 1);
                Grid.SetColumn(actions, stacked ? 0 : 1);
                Grid.SetColumnSpan(actions, stacked ? 2 : 1);
                Grid.SetRow(actions, stacked ? 1 : 0);
                actions.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                actions.Margin = stacked ? new Thickness(0, 5, 0, 0) : new Thickness(10, 0, 0, 0);
            };
            return row;
        }

        private void LibraryHeader()
        {
            var controls = new Grid();
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            controls.ColumnDefinitions.Add(new ColumnDefinition());
            AddRow(controls, GridLength.Auto);
            AddRow(controls, GridLength.Auto);
            header.Child = controls;

            var brand = Stack(Orientation.Horizontal);
            var mark = Frame(Text("ד", 24, accentInk, true), accent, 13, new Thickness(13, 4, 13, 5));
            mark.Margin = new Thickness(0, 0, 10, 0);
            mark.BorderBrush = accent;
            mark.Effect = cardShadow;
            brand.Children.Add(mark);
            var word = Text("דפדפת", 23, ink, true);
            word.Margin = new Thickness(0, 0, 24, 0);
            brand.Children.Add(word);
            toolbar.Children.Add(brand);
            allBooksTab = QuietButton("הספרייה שלי", () => SelectRecent(false));
            recentBooksTab = QuietButton("נקראו לאחרונה", () => SelectRecent(true));
            toolbar.Children.Add(allBooksTab);
            toolbar.Children.Add(recentBooksTab);
            Put(controls, toolbar, 0);

            var utilities = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            var search = new Grid { Margin = new Thickness(0, 0, 12, 0) };
            filterBox = Entry("חיפוש בספרייה לפי שם ספר או מחבר", 250);
            filterBox.Padding = new Thickness(35, 8, 10, 7);
            filterBox.Text = filter;
            search.Children.Add(filterBox);
            var searchIcon = Glyph("search", accentText, 17);
            searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
            searchIcon.Margin = new Thickness(12, 0, 0, 0);
            search.Children.Add(searchIcon);
            var hint = Text("חיפוש בספרייה", 14, muted);
            hint.Margin = new Thickness(35, 0, 10, 0);
            hint.IsHitTestVisible = false;
            hint.Visibility = filter.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            search.Children.Add(hint);
            filterBox.TextChanged += delegate
            {
                filter = filterBox.Text;
                hint.Visibility = filter.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (cards != null) RenderCards();
            };
            utilities.Children.Add(search);
            var settings = WithIcon("עיצוב", "settings", () => Settings(false));
            settings.Background = soft;
            settings.BorderBrush = soft;
            utilities.Children.Add(settings);
            var quickImport = WithIcon("ייבוא ספרים", "plus", SelectFiles, true, true);
            utilities.Children.Add(quickImport);
            Put(controls, utilities, 0, 1);

            controls.SizeChanged += delegate
            {
                var compact = controls.ActualWidth < 820;
                header.Padding = compact ? new Thickness(14, 6, 14, 6) : new Thickness(27, 8, 27, 8);
                filterBox.Width = compact ? Math.Min(250, Math.Max(111, controls.ActualWidth - 182)) : 250;
                Grid.SetRow(utilities, compact ? 1 : 0);
                Grid.SetColumn(utilities, compact ? 0 : 1);
                Grid.SetColumnSpan(utilities, compact ? 2 : 1);
                Grid.SetColumnSpan(toolbar, compact ? 2 : 1);
                utilities.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                utilities.Margin = compact ? new Thickness(0, 9, 0, 0) : new Thickness(12, 0, 0, 0);
            };
        }

        private UniformGrid ReadingSummary()
        {
            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 23) };
            statBookCount = Text("", 23, ink, true);
            statReadingTime = Text("", 23, ink, true);
            statReadingStreak = Text("", 23, ink, true);
            stats.Children.Add(Statistic("ספרים בספרייה", "shelf", statBookCount));
            stats.Children.Add(Statistic("זמן קריאה החודש", "clock", statReadingTime));
            stats.Children.Add(Statistic("רצף הקריאה שלך", "spark", statReadingStreak));
            stats.SizeChanged += delegate { stats.Columns = stats.ActualWidth < 350 ? 1 : 3; };
            return stats;
        }

        private Border Statistic(string caption, string glyph, TextBlock amount)
        {
            var content = new DockPanel();
            var icon = IconTile(glyph, 42);
            icon.Margin = new Thickness(0, 0, 13, 0);
            content.Children.Add(icon);
            var labels = Stack();
            labels.Children.Add(amount);
            var description = Text(caption, 13, muted);
            description.Margin = new Thickness(0, 2, 0, 0);
            labels.Children.Add(description);
            content.Children.Add(labels);
            var stat = Frame(content, surface, 16, new Thickness(16, 12, 16, 12));
            stat.Margin = new Thickness(0, 0, 12, 6);
            stat.SizeChanged += delegate
            {
                var compact = stat.ActualWidth < 184;
                icon.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                stat.Padding = compact ? new Thickness(12, 12, 12, 12) : new Thickness(16, 12, 16, 12);
            };
            return stat;
        }

        private WrapPanel LibraryFilters()
        {
            var filters = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left };
            var formats = new[] { "", "EPUB", "PDF" };
            filters.Children.Add(Choice("סינון לפי פורמט", new[] { "כל הפורמטים", "EPUB", "PDF" },
                Array.IndexOf(formats, format), index => { format = formats[index]; RenderCards(); }));
            var sorts = new[] { "recent", "title", "added", "author", "manual" };
            filters.Children.Add(Choice("סידור הספרים", new[] { "נקראו לאחרונה", "לפי שם", "נוספו לאחרונה", "לפי מחבר", "סדר ידני" },
                Array.IndexOf(sorts, sort), index =>
                {
                    sort = sorts[index];
                    Prefs.ShelfSort = sort;
                    ScheduleSave(280);
                    RenderCards();
                }));
            return filters;
        }

        private void RefreshCollectionChips()
        {
            var chips = collectionChips;
            chips.Children.Clear();
            chips.Children.Add(QuietButton("כל האוספים", () => SelectCollection(""), collection.Length == 0, true));
            foreach (var group in library.Data.Collections)
            {
                var name = group;
                var chip = QuietButton(name, () => SelectCollection(name), collection == name, true);
                chip.MaxWidth = 170;
                chip.ToolTip = name;
                chip.Content = Text(name, 13, collection == name ? accentText : muted, collection == name);
                chips.Children.Add(chip);
            }
            var add = WithIcon("אוסף חדש", "plus", CreateCollection);
            add.Template = RoundedButtonSkin(true);
            chips.Children.Add(add);
            if (collection.Length > 0)
                chips.Children.Add(QuietButton("אפשרויות אוסף", CollectionOptions, pill: true));
        }

        private void SelectRecent(bool selected)
        {
            if (recentlyOnly == selected) return;
            recentlyOnly = selected;
            RefreshShelf();
            libraryScroll.ScrollToTop();
        }

        private void SelectCollection(string selected)
        {
            if (collection == selected) return;
            collection = selected;
            RefreshShelf();
            libraryScroll.ScrollToTop();
        }

        private void RefreshShelf()
        {
            resumeBook = library.Data.Books.Where(book => book.LastRead != DateTime.MinValue)
                .OrderByDescending(book => book.LastRead).FirstOrDefault();
            resumeButton.Visibility = resumeBook == null ? Visibility.Collapsed : Visibility.Visible;
            resumeButton.ToolTip = resumeBook == null ? null : "המשך קריאה · " + resumeBook.Title;
            shelfHeading.Text = recentlyOnly ? "נקראו לאחרונה" : "ברוכים הבאים לדפדפת";
            shelfSubtitle.Text = resumeBook == null ? "כל הספרים שלך, במקום אחד." : "המשך בדיוק מהמקום שבו הפסקת.";
            shelfTitle.Text = collection.Length > 0 ? collection : recentlyOnly ? "ספרים שנפתחו" : "כל הספרים";
            shelfTitle.ToolTip = shelfTitle.Text;
            allBooksTab.Background = recentlyOnly ? Brushes.Transparent : soft;
            allBooksTab.Foreground = recentlyOnly ? muted : accentText;
            recentBooksTab.Background = recentlyOnly ? soft : Brushes.Transparent;
            recentBooksTab.Foreground = recentlyOnly ? accentText : muted;
            RefreshCollectionChips();
            RenderCards();
        }

        private IEnumerable<Book> FilteredBooks()
        {
            var query = filter.Trim();
            return library.Data.Books.Where(book =>
                (!recentlyOnly || book.LastRead != DateTime.MinValue) && (format == "" || book.Format == format) &&
                (collection == "" || book.Collection == collection) &&
                (query == "" || (book.Title + " " + book.Author).IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0));
        }

        private void RenderCards()
        {
            RefreshReadingStats();
            var books = FilteredBooks();
            switch (sort)
            {
                case "title": books = books.OrderBy(book => book.Title); break;
                case "author": books = books.OrderBy(book => book.Author).ThenBy(book => book.Title); break;
                case "added": books = books.OrderByDescending(book => book.Added); break;
                case "manual": break;
                default: books = books.OrderByDescending(book => book.LastRead).ThenByDescending(book => book.Added); break;
            }
            var visible = books.ToArray();
            shelfCount.Text = visible.Length == 1 ? "ספר אחד" : visible.Length + " ספרים";
            Border[] desired;
            if (visible.Length > 0)
            {
                desired = visible.Select(book =>
                {
                    Border card;
                    if (!shelfCards.TryGetValue(book, out card)) shelfCards[book] = card = Card(book);
                    return card;
                }).ToArray();
            }
            else
            {
                var trulyEmpty = library.Data.Books.Count == 0 && !recentlyOnly;
                if (emptyShelf == null || trulyEmptyShelf != trulyEmpty) emptyShelf = EmptyShelf(trulyEmpty);
                trulyEmptyShelf = trulyEmpty;
                desired = new[] { emptyShelf };
            }
            var retained = new HashSet<Border>(desired);
            for (var i = cards.Children.Count - 1; i >= 0; i--)
                if (!retained.Contains((Border)cards.Children[i])) cards.Children.RemoveAt(i);
            for (var i = 0; i < desired.Length; i++)
            {
                if (i < cards.Children.Count && ReferenceEquals(cards.Children[i], desired[i])) continue;
                cards.Children.Remove(desired[i]);
                cards.Children.Insert(i, desired[i]);
            }
            FitBookCards();
        }

        private void FitBookCards()
        {
            var width = cards.ActualWidth;
            if (width < 1) return;
            if (emptyShelf != null && emptyShelf.Parent == cards)
            {
                emptyShelf.Width = Math.Floor(width);
                return;
            }
            var height = libraryScroll == null || libraryScroll.ActualHeight <= 1 ? 600 : libraryScroll.ActualHeight;
            var cap = Math.Max(150, Math.Min(266, height - (height < 660 ? 368 : 352)));
            var ideal = cap / 1.29;
            var columns = Math.Max(1, Math.Min(8, (int)Math.Floor(width / (ideal + 15))));
            var span = Math.Max(105, Math.Min(ideal, Math.Floor(width / columns) - 15));
            foreach (Border card in cards.Children)
            {
                card.Width = span;
                var cover = card.Tag as FrameworkElement;
                if (cover != null) cover.Height = Math.Round(span * 1.29);
            }
        }

        private Border EmptyShelf(bool trulyEmpty)
        {
            var content = Stack();
            var icon = IconTile(trulyEmpty ? "book" : "search", 63);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 0, 13);
            content.Children.Add(icon);
            var title = Text(trulyEmpty ? "הספרייה מתחילה בספר אחד" : "אין ספרים בתצוגה הזאת", 24, ink, true);
            title.TextAlignment = TextAlignment.Center;
            title.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(title);
            var instruction = Text(trulyEmpty ? "אפשר לגרור לכאן קובצי EPUB ו־PDF או לבחור אותם מהמחשב." :
                recentlyOnly && library.Data.Books.All(book => book.LastRead == DateTime.MinValue) ?
                "ספרים שתפתח יופיעו כאן." : "אפשר לשנות את החיפוש או את הסינון.", 14, muted);
            instruction.TextWrapping = TextWrapping.Wrap;
            instruction.TextAlignment = TextAlignment.Center;
            instruction.Margin = new Thickness(0, 5, 0, 16);
            content.Children.Add(instruction);
            if (trulyEmpty)
            {
                var import = WithIcon("בחירת קבצים", "plus", SelectFiles, true);
                import.HorizontalAlignment = HorizontalAlignment.Center;
                content.Children.Add(import);
            }
            return Frame(content, surface, 20, new Thickness(18, 24, 18, 25));
        }

        private Border Card(Book book)
        {
            var content = Stack();
            var card = new Border { Width = 215, Margin = new Thickness(0, 0, 15, 13), Child = content };
            var open = Button("", async () => await OpenBook(book));
            open.Padding = new Thickness(0);
            open.BorderThickness = new Thickness(0);
            open.Margin = new Thickness(0);
            open.Background = Brushes.Transparent;
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Effect = cardShadow;
            open.ToolTip = DisplayTitle(book);
            AutomationProperties.SetName(open, "פתיחת " + DisplayTitle(book));
            var cover = Cover(book);
            open.Content = cover;
            card.Tag = cover;
            content.Children.Add(open);

            var text = Stack();
            text.Margin = new Thickness(3, 8, 1, 0);
            var title = Text(DisplayTitle(book), 16, ink, true);
            title.ToolTip = DisplayTitle(book);
            text.Children.Add(title);
            var byline = Text(string.IsNullOrWhiteSpace(book.Author) ? book.Format : book.Author + " · " + book.Format, 12, muted);
            byline.ToolTip = book.Author;
            byline.Margin = new Thickness(0, 2, 0, 4);
            text.Children.Add(byline);
            content.Children.Add(text);

            var footer = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            Button options = null;
            options = QuietButton("⋯", () =>
            {
                if (importing) return;
                options.ContextMenu = BookMenu(book);
                options.ContextMenu.PlacementTarget = options;
                options.ContextMenu.Placement = PlacementMode.Bottom;
                options.ContextMenu.IsOpen = true;
            });
            options.Background = soft;
            options.Padding = new Thickness(8, 0, 8, 0);
            options.Margin = new Thickness(4, 0, 0, 0);
            options.MinHeight = 24;
            AutomationProperties.SetName(options, "אפשרויות הספר " + book.Title);
            DockPanel.SetDock(options, Dock.Right);
            footer.Children.Add(options);

            var progress = Stack();
            var summary = book.LastRead == DateTime.MinValue ? "טרם נקרא" :
                (book.Format == "EPUB" ? "פרק " : "עמוד ") + (book.Position + 1) + " מתוך " + Math.Max(1, book.Units);
            progress.Children.Add(Text(summary, 12, muted));
            var rail = new Grid { Margin = new Thickness(0, 5, 0, 0), Height = 3 };
            rail.Children.Add(new Border { Background = track, CornerRadius = new CornerRadius(2) });
            var bar = new Border { Background = accent, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            rail.Children.Add(bar);
            var ratio = book.LastRead == DateTime.MinValue ? 0 : Math.Min(1, (book.Position + 1.0) / Math.Max(1, book.Units));
            rail.SizeChanged += delegate { bar.Width = rail.ActualWidth * ratio; };
            progress.Children.Add(rail);
            footer.Children.Add(progress);
            content.Children.Add(footer);
            return card;
        }
    }
}
