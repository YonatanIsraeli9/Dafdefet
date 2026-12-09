using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace Dafdefet
{
    sealed partial class MainWindow
    {
        private Grid collectionDialog;
        private IInputElement collectionDialogFocus;

        private static MenuItem Menu(string caption, Action action)
        {
            var entry = new MenuItem { Header = caption };
            entry.Click += delegate { action(); };
            return entry;
        }

        private ContextMenu BookMenu(Book book)
        {
            var menu = ThemedMenu();
            menu.Items.Add(Menu("עריכת פרטי הספר", () =>
            {
                var title = Prompt("עריכת פרטי הספר", "שם הספר", book.Title);
                if (string.IsNullOrWhiteSpace(title)) return;
                var author = Prompt("עריכת פרטי הספר", "שם המחבר", book.Author);
                if (author == null) return;
                book.Title = title;
                book.Author = author;
                Save(false);
                shelfCards.Remove(book);
                RefreshShelf();
            }));
            menu.Items.Add(Menu("בחירת תמונה לכריכה", () => SelectCover(book)));
            var move = new MenuItem { Header = "העברה לאוסף" };
            move.Items.Add(Menu("ללא אוסף", () => Assign(book, "")));
            foreach (var group in library.Data.Collections)
            {
                var name = group;
                move.Items.Add(Menu(name, () => Assign(book, name)));
            }
            menu.Items.Add(move);
            if (sort == "manual")
            {
                var displayed = FilteredBooks().ToArray();
                var position = Array.IndexOf(displayed, book);
                if (position > 0)
                    menu.Items.Add(Menu("הקדמה בסדר", () => ReorderBook(book, displayed[position - 1])));
                if (position >= 0 && position + 1 < displayed.Length)
                    menu.Items.Add(Menu("העברה למקום הבא", () => ReorderBook(book, displayed[position + 1])));
            }
            menu.Items.Add(Menu("הסרה מהספרייה", () =>
            {
                if (MessageBox.Show(this, "להסיר את ״" + book.Title + "״ ואת הסימניות שלו מהספרייה?", "הסרת ספר",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                try
                {
                    library.Remove(book);
                    shelfCards.Remove(book);
                    thumbnails.Remove(book.Id);
                    unavailableCovers.Remove(book.Id);
                    RefreshShelf();
                }
                catch (Exception ex) { Notify(ex.Message); }
            }));
            return menu;
        }

        private void ReorderBook(Book book, Book neighbor)
        {
            if (importing) return;
            var books = library.Data.Books;
            var source = books.IndexOf(book);
            var destination = books.IndexOf(neighbor);
            if (source < 0 || destination < 0 || source == destination) return;
            books.RemoveAt(source);
            books.Insert(destination, book);
            Save(false);
            RenderCards();
        }

        private void Assign(Book book, string group)
        {
            book.Collection = group;
            Save(false);
            RenderCards();
        }

        private void CreateCollection()
        {
            if (importing) return;
            var name = Prompt("אוסף חדש", "שם האוסף");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (library.Data.Collections.Any(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
            {
                Notify("כבר קיים אוסף בשם הזה.");
                return;
            }
            library.Data.Collections.Add(name);
            Save(false);
            RefreshShelf();
            Notify("האוסף ״" + name + "״ נוצר. אפשר לשייך אליו ספר מתפריט האפשרויות של הספר.");
        }

        private void CollectionOptions()
        {
            if (importing || string.IsNullOrEmpty(collection)) return;
            var old = collection;
            var index = library.Data.Collections.IndexOf(old);
            if (index < 0) return;
            ShowCollectionDialog("אפשרויות אוסף", old,
                Button("שינוי שם", () => RenameCollection(old, index), true),
                Button("מחיקת אוסף", () => ConfirmCollectionRemoval(old, index)), null);
        }

        private void RenameCollection(string old, int index)
        {
            var field = Entry("שם האוסף", 300);
            field.Width = double.NaN;
            field.Text = old;
            TextBlock detail = null;
            var save = Button("שמירה", () =>
            {
                var name = field.Text.Trim();
                if (name == old) { CloseCollectionDialog(); return; }
                if (string.IsNullOrEmpty(name) ||
                    library.Data.Collections.Where((item, i) => i != index).Any(c => c.Equals(name, StringComparison.CurrentCultureIgnoreCase)))
                {
                    detail.Text = string.IsNullOrEmpty(name) ? "יש להזין שם אוסף." : "כבר קיים אוסף בשם הזה.";
                    field.Focus();
                    return;
                }
                library.Data.Collections[index] = name;
                FinishCollectionChange(old, name);
            }, true);
            save.IsDefault = true;
            detail = ShowCollectionDialog("שינוי שם אוסף", "שם האוסף", save, null, field);
        }

        private void ConfirmCollectionRemoval(string old, int index)
        {
            var remove = Button("מחיקת האוסף", () =>
            {
                library.Data.Collections.RemoveAt(index);
                FinishCollectionChange(old, "");
            });
            ShowCollectionDialog("מחיקת אוסף", "למחוק את ״" + old + "״ ולהחזיר את הספרים שבו לספרייה הכללית?",
                remove, null, null, focusCancel: true);
        }

        private void FinishCollectionChange(string old, string name)
        {
            CloseCollectionDialog();
            collection = name;
            foreach (var book in library.Data.Books.Where(b => b.Collection == old)) book.Collection = collection;
            Save(false);
            RefreshShelf();
        }

        private TextBlock ShowCollectionDialog(string title, string message, Button action, Button alternate, TextBox input,
            bool focusCancel = false)
        {
            if (collectionDialog == null) collectionDialogFocus = Keyboard.FocusedElement;
            else shell.Children.Remove(collectionDialog);
            var panel = Stack();
            panel.Children.Add(Text(title, 19, ink, true));
            var detail = Text(message, 14, muted);
            AutomationProperties.SetLiveSetting(detail, AutomationLiveSetting.Polite);
            detail.TextWrapping = TextWrapping.Wrap;
            detail.Margin = new Thickness(0, 10, 0, 12);
            panel.Children.Add(detail);
            if (input != null) panel.Children.Add(input);
            var buttons = new WrapPanel { Margin = new Thickness(0, 9, 0, 0) };
            var cancel = Button("ביטול", CloseCollectionDialog);
            buttons.Children.Add(action);
            if (alternate != null) buttons.Children.Add(alternate);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            var frame = Frame(panel, surface, 16, new Thickness(20));
            AutomationProperties.SetName(frame, title);
            frame.Width = Math.Min(420, Math.Max(280, shell.ActualWidth - 28));
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            frame.VerticalAlignment = VerticalAlignment.Center;
            frame.Effect = popoverShadow;
            collectionDialog = new Grid { Background = Color("#85000000") };
            collectionDialog.Children.Add(frame);
            Grid.SetRowSpan(collectionDialog, shell.RowDefinitions.Count);
            Panel.SetZIndex(collectionDialog, 20);
            shell.Children.Add(collectionDialog);
            frame.Loaded += delegate
            {
                if (input != null) { input.Focus(); input.SelectAll(); }
                else if (focusCancel) cancel.Focus();
                else action.Focus();
            };
            return detail;
        }

        private void CloseCollectionDialog()
        {
            if (collectionDialog == null) return;
            shell.Children.Remove(collectionDialog);
            collectionDialog = null;
            if (collectionDialogFocus != null) Keyboard.Focus(collectionDialogFocus);
            collectionDialogFocus = null;
        }
    }
}
