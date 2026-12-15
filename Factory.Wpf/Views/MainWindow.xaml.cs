using System;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Factory
{
    public partial class MainWindow : Window
    {
        private readonly Account user;
        private Section current;
        private DataTable data;
        private bool showCards;
        private DataRowView SelectedRow => (showCards ? Cards.SelectedItem : GridData.SelectedItem) as DataRowView;

        internal MainWindow(Account account)
        {
            InitializeComponent();
            user = account;
            RadioButton first = null;
            foreach (var group in Sections.All(user).GroupBy(x => x.Group))
            {
                var links = new StackPanel();
                foreach (var page in group)
                {
                    var link = new RadioButton
                    {
                        Content = page.Title,
                        Style = (Style)FindResource("PageLink")
                    };
                    link.Checked += (s, e) => OpenPage(page);
                    if (first == null) first = link;
                    links.Children.Add(link);
                }
                Navigation.Children.Add(new Expander
                {
                    Header = group.Key,
                    IsExpanded = group.Key == "Производство" || group.Key == "Снабжение",
                    Content = links
                });
            }
            if (first != null) first.IsChecked = true;
        }

        private void OpenPage(Section page)
        {
            current = page;
            PageTitle.Text = page.Title;
            Title = page.Title + " — Производство и логистика";
            Subtitle.Text = page.Description;
            data = null;
            Search.Clear();
            StatusFilter.ItemsSource = null;
            StatusFilter.Visibility = page.Title == "Заказы" ? Visibility.Visible : Visibility.Collapsed;
            Cards.ItemsSource = null;
            string template = page.Title == "Заказы" ? "OrderCard" : page.Table == "Product" ? "ProductCard" : null;
            Cards.ItemTemplate = template == null ? null : (DataTemplate)FindResource(template);
            showCards = false;
            SwitchView.Visibility = template == null ? Visibility.Collapsed : Visibility.Visible;
            UpdateView();
            Reload();
        }

        private void UpdateView()
        {
            Cards.Visibility = showCards ? Visibility.Visible : Visibility.Collapsed;
            GridData.Visibility = showCards ? Visibility.Collapsed : Visibility.Visible;
            SwitchView.Content = showCards ? "Таблица" : "Карточки";
        }

        private void SwitchView_Click(object sender, RoutedEventArgs e)
        {
            var selected = SelectedRow;
            showCards = !showCards;
            UpdateView();
            if (showCards) Cards.SelectedItem = selected;
            else GridData.SelectedItem = selected;
        }

        private void Reload()
        {
            if (current == null) return;
            Feedback.Text = "";
            Cards.ItemsSource = null;
            data = null;
            GridData.ItemsSource = null;
            Rows.Text = Updated.Text = Totals.Text = "";
            Empty.Visibility = Visibility.Collapsed;
            Toolbar.Children.Clear();
            string previousStatus = StatusFilter.SelectedItem as string;
            try
            {
                using (var db = new Database())
                {
                    user.Authorize(db, current.Title == "Пользователи" ? Account.Admin :
                        current.Table == "Employee" ? Account.FactoryRole : null);
                    string display = user.EmployeeName == null ? user.Login : user.EmployeeName + " · " + user.Login;
                    UserTitle.Text = display + " (" + string.Join(", ", user.Roles) + ")";
                    var result = db.Query(current.ListSql);
                    if (current.Title == "Заказы")
                    {
                        var statuses = result.Rows.Cast<DataRow>().Select(r => (string)r["Статус"])
                            .Distinct().OrderBy(x => x).ToList();
                        statuses.Insert(0, "Все статусы");
                        StatusFilter.ItemsSource = statuses;
                        StatusFilter.SelectedIndex = Math.Max(0, statuses.IndexOf(previousStatus));
                    }
                    data = result;
                    var totals = db.Query(@"SELECT COUNT(*),
                       COUNT(CASE WHEN Status=N'На контроле качества' THEN 1 END),
                       COUNT(CASE WHEN Deadline<CONVERT(date,GETDATE()) THEN 1 END)
                       FROM dbo.ProductionOrder WHERE Status NOT IN(N'Отгружен',N'Отменён')").Rows[0];
                    Totals.Text = $"Активных заказов: {totals[0]}    На контроле: {totals[1]}    Просрочено: {totals[2]}";
                    db.Commit();
                }
                if (current.Table != null && user.Can(current.EditRole))
                {
                    AddButton("Добавить", () => Edit(null), true);
                    if (current.Fields.Any(f => !f.Fixed)) AddButton("Изменить",() => Edit(RequireRow()));
                    AddButton("Удалить",Delete);
                }
                foreach (var op in current.Actions.Where(a => user.Can(a.Role)))
                    AddButton(op.Title, () => Run(op), Toolbar.Children.Count == 0);
                Filter();
                Updated.Text = "Обновлено в " + DateTime.Now.ToString("HH:mm:ss");
            }
            catch (Exception ex)
            {
                Feedback.Text = Database.Explain(ex);
                data = null;
            }
        }

        private void AddButton(string label, Action click, bool primary = false)
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 8, 10) };
            if (primary) b.Style = (Style)FindResource("PrimaryButton");
            b.Click += (s,e) =>
            {
                try { click(); }
                catch (Exception ex) { MessageBox.Show(this,Database.Explain(ex),"Проверьте данные",MessageBoxButton.OK,MessageBoxImage.Warning); }
            };
            Toolbar.Children.Add(b);
        }

        private int RequireRow()
        {
            var row = SelectedRow;
            if (row == null) throw new InvalidOperationException("Сначала выберите запись.");
            return (int)row[0];
        }

        private void Edit(int? id)
        {
            DataRow initial = null;
            if (id.HasValue)
            {
                using (var db = new Database())
                {
                    user.Authorize(db,current.EditRole);
                    var table = db.Query("SELECT * FROM dbo.[" + current.Table + "] WHERE Id=@p0",id.Value);
                    if (table.Rows.Count == 0) throw new InvalidOperationException("Обновите список.");
                    initial = table.Rows[0];
                    db.Commit();
                }
            }
            var editor = new EntryWindow(current.Title + (id.HasValue ? " № " + id : " (новая запись)"),
                current.Fields,initial, v => current.Save(user,id,v)) { Owner = this };
            if (editor.ShowDialog() == true) Reload();
        }

        private void Delete()
        {
            int id = RequireRow();
            if (MessageBox.Show(this,"Удалить запись № " + id + "?","Удаление",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes) return;
            current.Delete(user,id);
            Reload();
        }

        private void Run(Operation op)
        {
            int id = op.Selected ? RequireRow() : 0;
            string title = op.Title + (op.Selected ? " № " + id : "");
            if (op.Fields.Length == 0)
            {
                if (MessageBox.Show(this,"Изменить доступ пользователя № " + id + "?",title,
                    MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                Section.Execute(user,op,id,new object[0]);
            }
            else
            {
                DataRow initial = null;
                if (op.Sql == "SetEmployee")
                {
                    using (var db = new Database())
                    {
                        user.Authorize(db, Account.Admin);
                        var rows = db.Query("SELECT Login,EmployeeId FROM dbo.[User] WHERE Id=@p0", id);
                        if (rows.Rows.Count == 0) throw new InvalidOperationException("Пользователь не найден.");
                        initial = rows.Rows[0];
                        title = "Сотрудник для «" + initial["Login"] + "»";
                        db.Commit();
                    }
                }
                var editor = new EntryWindow(title,op.Fields,initial, v => Section.Execute(user,op,id,v)) { Owner=this };
                if (editor.ShowDialog()!=true) return;
            }
            Reload();
        }

        private void Filter()
        {
            if (data == null) return;
            string text = Search.Text.Trim();
            DataTable view = data;
            string status = StatusFilter.SelectedIndex > 0 ? (string)StatusFilter.SelectedItem : null;
            if (text.Length != 0 || status != null)
            {
                view = data.Clone();
                foreach (DataRow row in data.Rows)
                {
                    if (status != null && (string)row["Статус"] != status) continue;
                    if (text.Length == 0 || row.ItemArray.Any(value =>
                        value.ToString().IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0))
                        view.ImportRow(row);
                }
            }
            GridData.ItemsSource = view.DefaultView;
            if (Cards.ItemTemplate != null) Cards.ItemsSource = view.DefaultView;
            Empty.Text = data.Rows.Count == 0 ? "Нет записей" : "Нет записей по заданным условиям.";
            Rows.Text = view == data ? "Записей: " + data.Rows.Count : "Показано " + view.Rows.Count + " из " + data.Rows.Count;
            Empty.Visibility = view.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BuildColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            // Обращение по индексу работает и для заголовков с точками, пробелами и запятыми.
            int index = ((DataView)GridData.ItemsSource).Table.Columns[e.PropertyName].Ordinal;
            var binding = new Binding("[" + index + "]") { Mode = BindingMode.OneWay };
            if (e.PropertyType == typeof(DateTime)) binding.StringFormat = "{0:dd.MM.yyyy}";
            if (e.PropertyType == typeof(decimal)) binding.StringFormat = "{0:#,0.###}";
            var cell = new Style(typeof(TextBlock));
            cell.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            cell.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(9, 0, 9, 0)));
            if (e.PropertyType == typeof(decimal) || e.PropertyType == typeof(int))
                cell.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            e.Column = new DataGridTextColumn
            {
                Header = e.PropertyName,
                Binding = binding,
                ElementStyle = cell,
                SortMemberPath = e.PropertyName
            };
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Search.Focus();
                Search.SelectAll();
                e.Handled = true;
            }
            else if (e.Key == Key.F5)
            {
                Reload();
                e.Handled = true;
            }
        }

        private void StatusChanged(object sender, SelectionChangedEventArgs e) => Filter();
        private void Search_Changed(object sender, TextChangedEventArgs e) => Filter();
        private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();
        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            var login = new LoginWindow();
            Application.Current.MainWindow = login;
            login.Show();
            Close();
        }
    }
}
