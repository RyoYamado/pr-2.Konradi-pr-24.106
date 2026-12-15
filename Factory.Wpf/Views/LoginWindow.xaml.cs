using System;
using System.Threading.Tasks;
using System.Windows;

namespace Factory
{
    public partial class LoginWindow : Window
    {
        private bool first, ready;

        public LoginWindow()
        {
            InitializeComponent();
            MaxHeight = SystemParameters.WorkArea.Height - 30;
        }

        private async void LoadDatabase(object sender, RoutedEventArgs e)
        {
            Submit.IsEnabled = false;
            Heading.Text = "Подключение к базе...";
            Error.Text = "";
            try
            {
                first = await Task.Run(() => Database.Initialize());
                ready = true;
                Title = first ? "Первый запуск" : "Вход";
                Heading.Text = first ? "Создание администратора" : "Вход в систему";
                PasswordLabel.Content = first ? "_Пароль от 8 символов" : "_Пароль";
                ConfirmPanel.Visibility = first ? Visibility.Visible : Visibility.Collapsed;
                Submit.Content = first ? "Создать и войти" : "Войти";
                if (first) { Login.Text = "admin"; Secret.Focus(); }
                else Login.Focus();
            }
            catch (Exception ex)
            {
                ready = false;
                Heading.Text = "Нет подключения";
                Error.Text = Database.Explain(ex);
                Submit.Content = "Повторить подключение";
            }
            finally { Submit.IsEnabled = true; }
        }

        private async void Submit_Click(object sender, RoutedEventArgs e)
        {
            if (!ready) { LoadDatabase(sender, e); return; }
            if (first && Secret.Password != Confirm.Password)
            {
                Error.Text = "Пароли не совпадают.";
                Confirm.Clear();
                Confirm.Focus();
                return;
            }

            string login = Login.Text.Trim(), password = Secret.Password;
            Submit.IsEnabled = false;
            Error.Text = "";
            try
            {
                var user = await Task.Run(() => Account.Enter(login, password, first));
                if (!IsVisible) return;
                var main = new MainWindow(user);
                Application.Current.MainWindow = main;
                main.Show();
                Close();
            }
            catch (Exception ex)
            {
                Secret.Clear();
                Confirm.Clear();
                Secret.Focus();
                Error.Text = Database.Explain(ex);
            }
            finally { Submit.IsEnabled = true; }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
