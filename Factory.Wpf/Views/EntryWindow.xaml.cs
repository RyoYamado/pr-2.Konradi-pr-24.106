using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Factory
{
    public partial class EntryWindow : Window
    {
        private readonly Field[] fields;
        private readonly Action<object[]> save;
        private readonly List<Control> inputs = new List<Control>();

        internal EntryWindow(string title, Field[] fields, DataRow initial, Action<object[]> save)
        {
            InitializeComponent();
            Title = Heading.Text = title;
            int columns = fields.Length >= 4 ? 2 : 1;
            if (columns == 2)
            {
                Width = Math.Min(760, SystemParameters.WorkArea.Width - 40);
                MinWidth = Math.Min(620, Width);
            }
            for (int i = 0; i < columns; i++)
                Form.ColumnDefinitions.Add(new ColumnDefinition());
            MaxHeight = Math.Min(730, SystemParameters.WorkArea.Height - 35);
            this.fields = fields;
            this.save = save;
            using (var db = new Database())
            {
                foreach (var f in fields)
                {
                    object value = initial == null ? f.Initial : initial[f.Key];
                    Control input;
                    switch (f.Kind)
                    {
                        case "optionalRef":
                        case "ref":
                            var table = db.Query(f.Source+" ORDER BY Caption");
                            if (f.Kind == "optionalRef")
                            {
                                table.Columns["Id"].AllowDBNull = true;
                                var empty = table.NewRow();
                                empty["Id"] = DBNull.Value;
                                empty["Caption"] = "Без привязки";
                                table.Rows.InsertAt(empty, 0);
                            }
                            var list = new ComboBox { ItemsSource=table.DefaultView, DisplayMemberPath="Caption", SelectedValuePath="Id" };
                            if (f.Kind == "optionalRef" && (value == null || value == DBNull.Value)) list.SelectedIndex = 0;
                            else if (value != null) list.SelectedValue = value;
                            else if (table.Rows.Count == 1) list.SelectedIndex = 0;
                            input = list;
                            break;
                        case "choice":
                            var choices = new ComboBox { ItemsSource=f.Source.Split('|') };
                            if (value != null) choices.SelectedItem = value;
                            else if (f.Key!="Action") choices.SelectedIndex=0;
                            input = choices;
                            break;
                        case "date":
                            input = new DatePicker { SelectedDate=value == null ? DateTime.Today : (DateTime)value };
                            break;
                        case "password":
                            input = new PasswordBox { MaxLength=128 };
                            break;
                        default:
                            input = new TextBox { Text=Convert.ToString(value), MaxLength=500 };
                            break;
                    }
                    input.IsEnabled = !(f.Fixed && initial != null);
                    int column = inputs.Count % columns;
                    int row = inputs.Count / columns;
                    if (column == 0) Form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    inputs.Add(input);
                    var block = new StackPanel
                    {
                        Margin = new Thickness(0, 0, column < columns - 1 && inputs.Count < fields.Length ? 16 : 0, 13)
                    };
                    block.Children.Add(new Label { Content = f.Caption, Target = input });
                    block.Children.Add(input);
                    Grid.SetRow(block, row);
                    Grid.SetColumn(block, column);
                    if (column == 0 && inputs.Count == fields.Length)
                        Grid.SetColumnSpan(block, columns);
                    Form.Children.Add(block);
                }
                db.Commit();
            }
            Loaded += (s,e) => inputs.FirstOrDefault(x=>x.IsEnabled)?.Focus();
        }

        private object Read(int i)
        {
            var f = fields[i];
            var c = inputs[i];
            string error = "Проверьте поле «" + f.Caption + "».";
            if (c is ComboBox list)
            {
                if (f.Kind == "optionalRef" && list.SelectedIndex == 0) return null;
                return list.SelectedValue ?? throw new InvalidOperationException(error);
            }
            if (c is DatePicker date) return date.SelectedDate ?? throw new InvalidOperationException(error);
            if (c is PasswordBox password) return password.Password;
            string text = ((TextBox)c).Text.Trim();
            if (text.Length == 0 && f.Kind != "optional") throw new InvalidOperationException(error);
            switch (f.Kind)
            {
                case "int":
                    if (int.TryParse(text, out int whole) && whole>=0) return whole;
                    throw new InvalidOperationException(error+" Введите целое неотрицательное число.");
                case "amount":
                case "money":
                    int places = f.Kind == "money" ? 2 : 3;
                    if (decimal.TryParse(text.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,
                        out decimal number) && number>=0 && decimal.Round(number,places)==number) return number;
                    throw new InvalidOperationException(error+" Знаков после запятой не больше " + places + ".");
                case "inn":
                    if (!Regex.IsMatch(text,@"^[0-9]{10}([0-9]{2})?$"))
                        throw new InvalidOperationException("ИНН должен состоять из 10 или 12 цифр.");
                    break;
            }
            if ((f.Key=="Reason" && text.Length>300) || (f.Key=="Client" && text.Length>160))
                throw new InvalidOperationException(error+" Сократите текст.");
            return text;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var values = Enumerable.Range(0,fields.Length).Select(Read).ToArray();
                if (fields[0].Key=="Action" && (string)values[0]=="Отменить" &&
                    MessageBox.Show(this,"Отменить заказ? Выданные в цех материалы останутся списанными.",
                        "Отмена заказа",MessageBoxButton.YesNo, MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                    return;
                save(values);
                DialogResult = true;
            }
            catch (Exception ex) { Error.Text=Database.Explain(ex); }
        }
    }
}
