using System;
using System.IO;
using Microsoft.UI.Xaml;

namespace PostBridge
{
    public partial class App : Microsoft.UI.Xaml.Application
    {
        private Window? _window;

        public App()
        {
            InitializeComponent();

            UnhandledException += (_, e) => LogCrash("UI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash("DOMAIN", e.ExceptionObject);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => LogCrash("TASK", e.Exception);
        }

        private static void LogCrash(string source, object error)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "postbridge-crash.log"),
                    $"{DateTime.Now:O} {source} {error}\n\n");
            }
            catch
            {
            }
        }

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            _window = new MainWindow();
            _window.Activate();
        }

        public void OnRedirected()
        {
            if (_window is not MainWindow mw) return;
            mw.DispatcherQueue.TryEnqueue(mw.BringToForeground);
        }

        public async void SwitchLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language)) return;

            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
            Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values["AppLanguage"] = language;

            if (_window is MainWindow mw)
                await mw.PrepareForLanguageSwitchAsync();

            Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
        }
    }
}
