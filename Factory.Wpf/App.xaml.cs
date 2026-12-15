using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

namespace Factory
{
    public partial class App : Application
    {
        public App()
        {
            var culture = CultureInfo.GetCultureInfo("ru-RU");
            Thread.CurrentThread.CurrentCulture = culture;
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
                new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.Name)));
        }
    }
}
