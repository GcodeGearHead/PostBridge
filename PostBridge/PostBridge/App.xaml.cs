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

        /// <summary>
        /// Applies a UI language immediately by recreating the main window under the new
        /// PrimaryLanguageOverride — WinUI does not re-evaluate x:Uid resources in place, so
        /// rebuilding the window is the reliable way to switch without restarting the process.
        /// All persisted state lives on disk, so the fresh window reloads it transparently.
        /// </summary>
        public async void SwitchLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language)) return;

            Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["AppLanguage"] = language;

            // WinUI does not re-evaluate x:Uid resources in place, and recreating the window
            // in-process was unreliable (black flash / minimized window). A fast process restart
            // applies the language cleanly: the relaunched instance reads the saved language in
            // its constructor (before InitializeComponent), so all resources load translated.
            if (_window is MainWindow mw)
                await mw.PrepareForLanguageSwitchAsync(); // release server + tray first

            Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
        }
    }
}
