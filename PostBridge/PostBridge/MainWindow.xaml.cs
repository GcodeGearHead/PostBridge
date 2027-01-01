using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using WinRT.Interop;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using PostBridge.Application.UseCases;
using PostBridge.Domain.Entities;
using PostBridge.Domain.Enums;
using PostBridge.Domain.Interfaces;
using PostBridge.Infrastructure.Bridge;
using PostBridge.Infrastructure.Services;

namespace PostBridge
{
    public sealed partial class MainWindow : Window
    {
        private readonly GetPrintersUseCase _getPrintersUseCase;
        private readonly PrintTicketUseCase _printTicketUseCase;
        private readonly IPrintBridgeServer _server;
        private readonly IPrinterAutoConfigService _autoConfig;
        private readonly IUsbDriverService _usbDriver;
        private readonly IAppSettingsStore _settingsStore;
        private readonly IPrintedTicketRepository _ticketRepo;
        private readonly IRequestLogRepository _requestRepo;
        private AppSettings _settings = new();

        private bool _networkExposed;
        private bool _usbLoadedOnce;
        private string _localEndpoint = string.Empty;
        private string _networkEndpoint = string.Empty;

        public ObservableCollection<UsbDeviceVm> UsbDevices { get; } = new();

        private readonly Microsoft.Windows.ApplicationModel.Resources.ResourceLoader _res = new();
        private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();

        private readonly DispatcherTimer _uptimeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
        private DateTime? _serverStartedAt;

        public class OriginInfo
        {
            public string Url { get; set; } = string.Empty;
            public string Status { get; set; } = "Inactive";
            public string Uptime { get; set; } = "-";
            public string LastConnection { get; set; } = "-";
        }

        public ObservableCollection<OriginInfo> CorsOrigins { get; } = new();

        /// <summary>Live log of HTTP requests handled by the bridge (newest first).</summary>
        public ObservableCollection<RequestLogEntry> RequestLog { get; } = new();

        /// <summary>Network / serial printers the user added manually.</summary>
        public ObservableCollection<ConfiguredPrinter> ConfiguredPrinters { get; } = new();

        /// <summary>Connection tokens registered for the bridge.</summary>
        public ObservableCollection<ConnectionToken> ConnectionTokens { get; } = new();

        private readonly IPrinterTransportFactory _transportFactory =
            new PostBridge.Infrastructure.Transport.PrinterTransportFactory();

        private bool _isInitializing = true;
        private readonly AppWindow _appWindow;
        private bool _exiting;
        private bool _trayHintShown;

        public MainWindow()
        {
            if (Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values.TryGetValue("AppLanguage", out var savedAppLanguage) && savedAppLanguage is string savedLang)
            {
                Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = savedLang;
            }

            InitializeComponent();

            if (Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride == "es-ES")
            {
                LanguageComboBox.SelectedIndex = 1;
            }
            else
            {
                LanguageComboBox.SelectedIndex = 0;
            }

            if (Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values.TryGetValue("AppTheme", out var savedAppTheme) && savedAppTheme is int themeIdx && themeIdx is >= 0 and <= 2)
            {
                ThemeComboBox.SelectedIndex = themeIdx;
            }

            if (Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values.TryGetValue("AppMica", out var savedAppMica) && savedAppMica is bool micaOn)
            {
                MicaToggleSwitch.IsOn = micaOn;
            }

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            _appWindow = GetAppWindow();
            _appWindow.Closing += AppWindow_Closing;

            try
            {
                var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "PostBridge.ico");
                if (File.Exists(iconPath)) _appWindow.SetIcon(iconPath);
            }
            catch { }

            var dbPath = Path.Combine(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName, "postbridge.db");
            _ticketRepo = new SqlitePrintedTicketRepository(dbPath);
            _requestRepo = new SqliteRequestLogRepository(dbPath);

            var encoder = new PostBridge.Infrastructure.EscPos.EscPosEncoder();
            var printerService = new PrinterService(encoder, _transportFactory, () => _settings.ConfiguredPrinters);
            _getPrintersUseCase = new GetPrintersUseCase(printerService);
            _printTicketUseCase = new PrintTicketUseCase(printerService, _ticketRepo);
            var encodeTicketUseCase = new EncodeTicketUseCase(encoder);
            _server = new HttpBridgeServer(_getPrintersUseCase, _printTicketUseCase, encodeTicketUseCase, _requestRepo);
            _server.RequestLogged += OnRequestLogged;
            _server.TokenUsageUpdated += OnTokenUsageUpdated;
            _autoConfig = new PrinterAutoConfigService();
            _usbDriver = new UsbDriverService();

            UsbDevicesList.ItemsSource = UsbDevices;
            RequestLogListView.ItemsSource = RequestLog;
            foreach (var e in _requestRepo.GetRecent(200)) RequestLog.Add(e);

            // Persisted connector settings (network mode + CORS origins).
            _settingsStore = new JsonAppSettingsStore(
                Path.Combine(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName, "app_settings.json"));
            _settings = _settingsStore.Load();
            _networkExposed = _settings.ExposeOnNetwork;
            NetworkToggle.IsOn = _networkExposed;
            PortNumberBox.Value = BridgePort;
            UpdateRequestLogEmpty();
            foreach (var cp in _settings.ConfiguredPrinters) ConfiguredPrinters.Add(cp);
            ConfiguredPrintersList.ItemsSource = ConfiguredPrinters;
            RefreshComPorts();
            UpdateConfiguredEmpty();
            foreach (var origin in _settings.AllowedOrigins)
                CorsOrigins.Add(new OriginInfo
                {
                    Url = origin,
                    Status = "Saved",
                    Uptime = "-",
                    LastConnection = "-",
                });

            // Load connection tokens.
            foreach (var t in _settings.ConnectionTokens) ConnectionTokens.Add(t);
            if (TokenToggleSwitch != null) TokenToggleSwitch.IsOn = _settings.EnableTokenAuth;

            _uptimeTimer.Tick += UptimeTimer_Tick;

            RootGrid.Loaded += async (_, _) =>
            {
                await LoadPrintersAsync();
                await InitStartupToggleAsync();
                ServerToggle.IsOn = _settings.AutoStartServer;
                if (_settings.StartMinimizedToTray) _appWindow.Hide();
            };

            OriginsListView.ItemsSource = CorsOrigins;

            TemplateComboBox.ItemsSource = Templates;
            TicketElements.CollectionChanged += TicketElements_CollectionChanged;
            TicketVariables.CollectionChanged += TicketVariables_CollectionChanged;
            DesignerVariablesList.ItemsSource = TicketVariables;
            LoadProject();

            _uiSettings.ColorValuesChanged += UiSettings_ColorValuesChanged;
            ApplyThemeFromSelection();
            ApplyMica(MicaToggleSwitch.IsOn);

            _isInitializing = false;
        }

        private AppWindow GetAppWindow()
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var id = Win32Interop.GetWindowIdFromWindow(hwnd);
            return AppWindow.GetFromWindowId(id);
        }

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_exiting) return;
            args.Cancel = true;
            sender.Hide();

            // Let the user know the app is still alive in the tray (only once).
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                ShowTrayNotification(_res.GetString("TrayHintMessage"));
            }
        }

        private void ShowTrayNotification(string message)
        {
            try
            {
                TrayIcon?.ShowNotification(title: "PostBridge", message: message);
            }
            catch { }
        }

        private void ShowMainWindow_Click(object sender, RoutedEventArgs e)
        {
            ShowMainWindow();
        }

        private void TrayIcon_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            ShowMainWindow();
        }

        private void TrayViewPrinters_Click(object sender, RoutedEventArgs e) => NavigateTo("printers");

        private void TrayOpenSettings_Click(object sender, RoutedEventArgs e) => NavigateTo("settings");

        private void TrayStatus_Click(object sender, RoutedEventArgs e) => NavigateTo("bridge");

        private void ShowMainWindow() => BringToForeground();

        public void BringToForeground()
        {
            if (_appWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
                presenter.Restore();

            _appWindow.Show();
            Activate();

            var hwnd = WindowNative.GetWindowHandle(this);
            SetForegroundWindow(hwnd);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>Shows the window and selects the navigation page with the given tag.</summary>
        private void NavigateTo(string tag)
        {
            ShowMainWindow();
            var navItem = NavView.MenuItems.OfType<NavigationViewItem>()
                .FirstOrDefault(i => (string)i.Tag == tag);
            if (navItem != null)
                NavView.SelectedItem = navItem;
        }

        // Cached printer list so the tray menu can be filled synchronously while it opens.
        private List<PrinterInfo> _trayPrinters = new();

        private void TrayMenu_Opening(object sender, object e)
        {
            UpdateTrayStatus();
            PopulateTrayPrinters(_trayPrinters);
            _ = RefreshTrayPrintersAsync(); // keep the cache fresh for the next open
        }

        private void UpdateTrayStatus()
        {
            if (TrayStatusItem == null) return;

            bool active = _serverStartedAt.HasValue;
            TrayStatusItem.Text = active
                ? string.Format(_res.GetString("TrayBridgeActive"), BridgePort)
                : _res.GetString("TrayBridgeStopped");

            if (TrayStatusIcon != null)
            {
                TrayStatusIcon.Glyph = active ? "" : "";
                TrayStatusIcon.Foreground = ResBrush(active ? "StatusOnlineBrush" : "StatusOfflineBrush");
            }
        }

        private async Task RefreshTrayPrintersAsync()
        {
            try { _trayPrinters = (await _getPrintersUseCase.ExecuteAsync())?.ToList() ?? new(); }
            catch { /* leave the previous cache in place */ }
        }

        /// <summary>Rebuilds the connected-printer items between the header and the separator.</summary>
        private void PopulateTrayPrinters(List<PrinterInfo> printers)
        {
            if (TrayMenu == null) return;

            var items = TrayMenu.Items;
            int headerIndex = items.IndexOf(TrayPrintersHeader);
            int sepIndex = items.IndexOf(TrayPrintersSeparator);
            if (headerIndex < 0 || sepIndex < 0) return;

            for (int i = sepIndex - 1; i > headerIndex; i--)
                items.RemoveAt(i);

            int insertAt = headerIndex + 1;
            if (printers.Count == 0)
            {
                items.Insert(insertAt, new MenuFlyoutItem { Text = _res.GetString("TrayNoPrinters"), IsEnabled = false });
                TrayPrintersHeader.Text = _res.GetString("TrayPrintersHeader.Text");
                return;
            }

            foreach (var p in printers)
            {
                string name = p.Name;
                var sub = new MenuFlyoutSubItem
                {
                    Text = name,
                    Icon = new FontIcon { Glyph = "" },
                };

                var open = new MenuFlyoutItem { Text = _res.GetString("TrayOpenManage") };
                open.Click += (_, _) => NavigateTo("printers");

                var test = new MenuFlyoutItem { Text = _res.GetString("TrayTestPrint") };
                test.Click += async (_, _) => await TestPrintAsync(name);

                sub.Items.Add(open);
                sub.Items.Add(test);
                items.Insert(insertAt++, sub);
            }

            TrayPrintersHeader.Text = string.Format(
                _res.GetString(printers.Count == 1 ? "TrayConnectedOne" : "TrayConnectedMany"), printers.Count);
        }

        /// <summary>Sends a small built-in test ticket to verify a printer end to end.</summary>
        private async Task TestPrintAsync(string printerName)
        {
            var job = new PrintJob
            {
                PrinterName = printerName,
                PaperWidthMm = 80,
                Elements = BuildTestTicket(),
            };
            bool ok = await _printTicketUseCase.ExecuteAsync(job);
            ShowTrayNotification(ok
                ? string.Format(_res.GetString("TestPrintSent"), printerName)
                : string.Format(_res.GetString("TestPrintFailed"), printerName, job.ErrorMessage ?? string.Empty));
        }

        private List<TicketElement> BuildTestTicket() => new()
        {
            new TicketElement { ElementType = "Text", ContentPreview = "PostBridge", TextAlignment = "Center", IsBold = true, FontSize = 22 },
            new TicketElement { ElementType = "Text", ContentPreview = _res.GetString("TestTicketTitle"), TextAlignment = "Center", FontSize = 16 },
            new TicketElement { ElementType = "Separator" },
            new TicketElement { ElementType = "Text", ContentPreview = _res.GetString("TestTicketBody"), TextAlignment = "Left", FontSize = 14 },
            new TicketElement { ElementType = "QRCode", ContentPreview = "https://postbridge.local", Scale = 100 },
            new TicketElement { ElementType = "Separator" },
        };

        private async void ExitApplication_Click(object sender, RoutedEventArgs e)
        {
            _exiting = true;
            try
            {
                await _server.StopAsync();
            }
            catch { }

            Microsoft.UI.Xaml.Application.Current.Exit();
        }

        private static Brush ResBrush(string key)
        {
            try
            {
                if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue(key, out var val) && val is Brush b)
                    return b;
            }
            catch { }
            try
            {
                if (Microsoft.UI.Xaml.Application.Current.Resources.TryGetValue("BrandAccentBrush", out var val) && val is Brush b)
                    return b;
            }
            catch { }
            return new SolidColorBrush(Microsoft.UI.Colors.RoyalBlue);
        }

        private async void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (ConnectionPanel == null || BridgePanel == null || PrintersPanel == null ||
                SettingsPanel == null || RequestsPanel == null)
                return;

            if (args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
                return;

            ConnectionPanel.Visibility = tag == "connection" ? Visibility.Visible : Visibility.Collapsed;
            BridgePanel.Visibility = tag == "bridge" ? Visibility.Visible : Visibility.Collapsed;
            PrintersPanel.Visibility = tag == "printers" ? Visibility.Visible : Visibility.Collapsed;
            TicketDesignerPanel.Visibility = tag == "designer" ? Visibility.Visible : Visibility.Collapsed;
            RequestsPanel.Visibility = tag == "requests" ? Visibility.Visible : Visibility.Collapsed;
            SettingsPanel.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

            // The Printers page is now the single place to manage connected
            // printers and their driver mode; enumerate USB devices on first open.
            if (tag == "printers" && !_usbLoadedOnce)
            {
                _usbLoadedOnce = true;
                await LoadUsbDevicesAsync();
            }
        }

        private async void ServerToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (ServerToggle.IsOn)
                await StartServerAsync();
            else
                await StopServerAsync();
        }

        // The connector port comes from persisted settings; falls back to 8080 if invalid.
        private int BridgePort => _settings?.Port is int p && p is > 0 and <= 65535 ? p : 8080;

        private async Task StartServerAsync(bool notify = true)
        {
            try
            {
                SetStatus(_res.GetString("StatusStartingTitle"), _res.GetString("StatusStartingSub"), StatusKind.Warning);

                await _server.StopAsync();
                string templatePath = Path.Combine(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName, "ticket_layout.json");
                await _server.StartAsync(BridgePort, templatePath, _networkExposed, _settings.AllowedOrigins);
                _server.UpdateSettings(_settings);

                _serverStartedAt = DateTime.Now;
                _uptimeTimer.Start();

                UpdateEndpoints();
                string host = _networkExposed ? GetLocalIpAddress() : "localhost";
                SetStatus(_res.GetString("StatusConnectedTitle"),
                    _networkExposed
                        ? string.Format(_res.GetString("StatusConnectedNet"), host, BridgePort)
                        : string.Format(_res.GetString("StatusConnectedLocal"), BridgePort),
                    StatusKind.Online);

                // Only notify when the user explicitly starts/stops the server,
                // not on every network-mode restart (avoids notification spam).
                if (notify)
                    ShowTrayNotification($"{_res.GetString("TrayServerStarted")} - http://{host}:{BridgePort}");
            }
            catch (Exception ex)
            {
                _serverStartedAt = null;
                _uptimeTimer.Stop();
                SetStatus(_res.GetString("StatusErrorTitle"), ex.Message, StatusKind.Offline);
            }
        }

        /// <summary>Refreshes the local and network endpoint fields in the UI.</summary>
        private void UpdateEndpoints()
        {
            _localEndpoint = $"http://localhost:{BridgePort}";
            _networkEndpoint = $"http://{GetLocalIpAddress()}:{BridgePort}";

            if (LocalEndpointText != null) LocalEndpointText.Text = _localEndpoint;
            if (NetworkEndpointText != null) NetworkEndpointText.Text = _networkEndpoint;

            string active = _networkExposed ? _networkEndpoint : _localEndpoint;
            if (PillEndpoint != null) PillEndpoint.Text = active;
            if (HomeEndpointPill != null) HomeEndpointPill.Text = active;

            NetworkHintActive();
        }

        private void CopyEndpoint_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string which) return;
            string value = which == "network" ? _networkEndpoint : _localEndpoint;
            if (string.IsNullOrEmpty(value)) return;

            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(value);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);

            if (CopyInfoBar != null)
            {
                CopyInfoBar.Message = string.Format(_res.GetString("CopyDoneFormat"), value);
                CopyInfoBar.IsOpen = true;
            }
        }

        private async Task StopServerAsync()
        {
            await _server.StopAsync();
            _serverStartedAt = null;
            _uptimeTimer.Stop();
            PillUptime.Text = _res.GetString("PillUptimeDown");
            SetStatus(_res.GetString("StatusStoppedTitle"), _res.GetString("StatusStoppedSub"), StatusKind.Muted);
            if (!_isInitializing) ShowTrayNotification(_res.GetString("TrayServerStopped"));
        }

        private enum StatusKind { Online, Warning, Offline, Muted }

        private void SetStatus(string title, string subtitle, StatusKind kind)
        {
            var brush = kind switch
            {
                StatusKind.Online => ResBrush("StatusOnlineBrush"),
                StatusKind.Warning => ResBrush("StatusWarningBrush"),
                StatusKind.Offline => ResBrush("StatusOfflineBrush"),
                _ => ResBrush("StatusMutedBrush"),
            };

            StatusDot.Fill = brush;
            StatusTitle.Text = title;
            StatusSubtitle.Text = subtitle;

            TitleStatusDot.Fill = brush;
            TitleStatusText.Text = title;

            if (HomeStatusDot != null) HomeStatusDot.Fill = brush;
            if (HomeStatusText != null) HomeStatusText.Text = subtitle;
        }

        private void UptimeTimer_Tick(object? sender, object e)
        {
            if (_serverStartedAt is not DateTime started) return;
            var up = DateTime.Now - started;
            PillUptime.Text = up.TotalHours >= 1
                ? string.Format(_res.GetString("PillUptimeHm"), (int)up.TotalHours, up.Minutes)
                : string.Format(_res.GetString("PillUptimeMs"), up.Minutes, up.Seconds);
        }

        private async Task LoadPrintersAsync()
        {
            try
            {
                var printers = (await _getPrintersUseCase.ExecuteAsync())?.ToList();
                _trayPrinters = printers ?? new();
                var selectedPrinter = DesignerPrinterComboBox.SelectedItem as string;
                var printerNames = _trayPrinters.Select(p => p.Name).ToList();
                DesignerPrinterComboBox.ItemsSource = printerNames;
                DesignerPrinterComboBox.SelectedItem = printerNames.FirstOrDefault(n => n == selectedPrinter)
                    ?? printerNames.FirstOrDefault(n => string.Equals(n, "POS-58", StringComparison.OrdinalIgnoreCase))
                    ?? printerNames.FirstOrDefault();
                PrintDesignerButton.IsEnabled = printerNames.Count > 0;
                int count = printers?.Count ?? 0;
                PillPrinters.Text = count == 1
                    ? _res.GetString("PillPrintersOne")
                    : string.Format(_res.GetString("PillPrintersMany"), count);
                if (HomePrintersPill != null)
                    HomePrintersPill.Text = string.Format(
                        _res.GetString(count == 1 ? "HomePrintersOne" : "HomePrintersMany"), count);
            }
            catch (Exception ex)
            {
                PillPrinters.Text = string.Format(_res.GetString("PillPrintersMany"), 0);
                SetStatus(_res.GetString("StatusErrorTitle"), string.Format(_res.GetString("StatusEnumErr"), ex.Message), StatusKind.Offline);
            }
        }

        private async void PrintDesigner_Click(object sender, RoutedEventArgs e)
        {
            if (DesignerPrinterComboBox.SelectedItem is not string printerName || _activeTemplate == null)
            {
                DesignerPrintStatus.Text = "Select a printer and ticket first.";
                return;
            }
            PrintDesignerButton.IsEnabled = false;
            DesignerPrintStatus.Text = "Sending ticket...";
            try
            {
                SyncAndSave();
                var job = new PrintJob
                {
                    PrinterName = printerName,
                    TicketId = _activeTemplate.Id,
                    PaperWidthMm = _activeTemplate.PaperWidthMm,
                    FontFamily = _activeTemplate.FontFamily,
                    Elements = TicketElements.Select(CloneElement).ToList(),
                    LegacyVariables = BuildPreviewTokens()
                };
                bool ok = await _printTicketUseCase.ExecuteAsync(job, "Ticket designer");
                DesignerPrintStatus.Text = ok ? $"Ticket sent to {printerName}." : $"Printing failed: {job.ErrorMessage}";
            }
            catch (Exception ex)
            {
                DesignerPrintStatus.Text = $"Printing failed: {ex.Message}";
            }
            finally
            {
                PrintDesignerButton.IsEnabled = true;
            }
        }
        private async void RefreshPrinters_Click(object sender, RoutedEventArgs e)
        {
            _usbLoadedOnce = true;
            await LoadPrintersAsync();
            await LoadUsbDevicesAsync();
        }

        private async void OpenPrinterSettings_Click(object sender, RoutedEventArgs e)
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:printers"));
        }

        // =====================================================================
        //  CONNECTOR — local / network (pillar 5)
        // =====================================================================
        private async void NetworkToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _networkExposed = NetworkToggle.IsOn;
            NetworkHintActive();
            PersistSettings();
            if (ServerToggle.IsOn)
                await StartServerAsync(notify: false); // silent restart with the new binding scope
            else
                UpdateEndpoints();
        }

        private async void PortNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_isInitializing || PortNumberBox == null) return;
            if (double.IsNaN(args.NewValue) || args.NewValue is < 1 or > 65535) return;

            int newPort = (int)args.NewValue;
            if (_settings.Port == newPort) return;

            _settings.Port = newPort;
            PersistSettings();
            if (ServerToggle.IsOn)
                await StartServerAsync(notify: false); // rebind on the new port
            else
                UpdateEndpoints();
        }

        private void OnRequestLogged(object? sender, RequestLogEntry entry)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                RequestLog.Insert(0, entry);
                while (RequestLog.Count > 200) RequestLog.RemoveAt(RequestLog.Count - 1);
                UpdateRequestLogEmpty();
            });
        }

        private void UpdateRequestLogEmpty()
        {
            if (ReqLogEmpty != null)
                ReqLogEmpty.Visibility = RequestLog.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ClearRequestLog_Click(object sender, RoutedEventArgs e)
        {
            RequestLog.Clear();
            try { _requestRepo.Clear(); } catch { }
            UpdateRequestLogEmpty();
            if (RequestDetailPanel != null) RequestDetailPanel.Visibility = Visibility.Collapsed;
        }

        private void RequestLog_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (RequestLogListView.SelectedItem is not RequestLogEntry entry)
            {
                RequestDetailPanel.Visibility = Visibility.Collapsed;
                return;
            }

            DetailTitle.Text = $"{entry.Method} {entry.FullPath}";

            var meta = new List<string>
            {
                $"Status {entry.StatusCode} ({entry.StatusText})",
                entry.DurationText,
                entry.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
            };
            if (!string.IsNullOrWhiteSpace(entry.ClientAddress)) meta.Add(entry.ClientAddress);
            if (!string.IsNullOrWhiteSpace(entry.Origin)) meta.Add(entry.Origin);
            if (!string.IsNullOrWhiteSpace(entry.ContentType)) meta.Add(entry.ContentType);
            if (!string.IsNullOrWhiteSpace(entry.TokenLabel)) meta.Add("🔑 " + entry.TokenLabel);
            DetailMeta.Text = string.Join("   ·   ", meta);

            DetailErrorSection.Visibility = entry.HasError ? Visibility.Visible : Visibility.Collapsed;
            DetailError.Text = entry.Error;

            DetailHeaders.Text = entry.RequestHeaders;

            DetailRequestSection.Visibility = entry.HasRequestBody ? Visibility.Visible : Visibility.Collapsed;
            DetailRequestBody.Text = entry.RequestBody;

            DetailResponseSection.Visibility = entry.HasResponseBody ? Visibility.Visible : Visibility.Collapsed;
            DetailResponseBody.Text = entry.ResponseBody;

            RequestDetailPanel.Visibility = Visibility.Visible;
        }

        private void CloseRequestDetail_Click(object sender, RoutedEventArgs e)
        {
            RequestLogListView.SelectedItem = null;
            RequestDetailPanel.Visibility = Visibility.Collapsed;
        }

        // ---- Connection Tokens ----

        private void OnTokenUsageUpdated(object? sender, EventArgs e)
        {
            // The bridge fires this from a thread-pool thread; persist on the UI thread.
            DispatcherQueue.TryEnqueue(() =>
            {
                _settings.ConnectionTokens = ConnectionTokens.ToList();
                PersistSettings();
            });
        }

        private void TokenToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_isInitializing) return;
            _settings.EnableTokenAuth = (sender as ToggleSwitch)?.IsOn ?? false;
            _server.UpdateSettings(_settings);
            PersistSettings();
        }

        private async void GenerateToken_Click(object sender, RoutedEventArgs e)
        {
            var labelBox = new TextBox
            {
                Header = _res.GetString("GenClientLabelHeader"),
                PlaceholderText = _res.GetString("GenClientLabelPh"),
            };
            var dialog = new ContentDialog
            {
                Title = _res.GetString("GenTokenDialogTitle"),
                Content = labelBox,
                PrimaryButtonText = _res.GetString("GenerateAction"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            var label = (labelBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(label)) label = string.Format(_res.GetString("GenClientDefault"), ConnectionTokens.Count + 1);

            var token = new ConnectionToken { Label = label };
            ConnectionTokens.Add(token);
            _settings.ConnectionTokens = ConnectionTokens.ToList();
            _server.UpdateSettings(_settings);
            PersistSettings();

            var copyDialog = new ContentDialog
            {
                Title = _res.GetString("TokGenTitle"),
                Content = new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock { Text = _res.GetString("TokGenBody"), TextWrapping = TextWrapping.Wrap },
                        new TextBox { Text = token.Token, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap },
                    }
                },
                PrimaryButtonText = _res.GetString("TokGenCopyClose"),
                CloseButtonText = _res.GetString("CommonClose"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };
            if (await copyDialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(token.Token);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            }
        }

        private void CopyToken_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is ConnectionToken t)
            {
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(t.Token);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);

                if (CopyInfoBar != null)
                {
                    CopyInfoBar.Message = string.Format(_res.GetString("TokenCopiedMsg"), t.TokenPreview);
                    CopyInfoBar.IsOpen = true;
                }
            }
        }

        private async void ViewToken_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not ConnectionToken t) return;

            var dialog = new ContentDialog
            {
                Title = _res.GetString("ApiKeyTitlePlain"),
                Content = new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock { Text = _res.GetString("ViewKeyBody"), TextWrapping = TextWrapping.Wrap },
                        new TextBox { Text = t.Token, IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap },
                    }
                },
                PrimaryButtonText = _res.GetString("CommonCopy"),
                CloseButtonText = _res.GetString("CommonClose"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
                data.SetText(t.Token);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            }
        }

        // ---- Network / serial printers ----

        private void AddPrinterType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (AddPrinterNetRow == null || AddPrinterSerialRow == null) return;
            bool serial = AddPrinterType.SelectedIndex == 1;
            AddPrinterNetRow.Visibility = serial ? Visibility.Collapsed : Visibility.Visible;
            AddPrinterSerialRow.Visibility = serial ? Visibility.Visible : Visibility.Collapsed;
            if (serial) RefreshComPorts();
        }

        private void RefreshComPorts_Click(object sender, RoutedEventArgs e) => RefreshComPorts();

        private void RefreshComPorts()
        {
            if (AddPrinterCom == null) return;
            var current = AddPrinterCom.SelectedItem as string;
            AddPrinterCom.ItemsSource = PostBridge.Infrastructure.Transport.SerialRawTransport.AvailablePorts();
            if (current != null) AddPrinterCom.SelectedItem = current;
        }

        private ConfiguredPrinter? BuildPrinterFromForm()
        {
            string name = AddPrinterName.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name)) return null;

            int paper = !double.IsNaN(AddPrinterPaper.Value) && AddPrinterPaper.Value > 0
                ? (int)AddPrinterPaper.Value : 80;

            if (AddPrinterType.SelectedIndex == 1) // serial
            {
                if (AddPrinterCom.SelectedItem is not string com || string.IsNullOrWhiteSpace(com)) return null;
                return new ConfiguredPrinter
                {
                    Name = name,
                    ConnectionType = PostBridge.Domain.Enums.ConnectionType.Serial,
                    ComPort = com,
                    PaperWidthMm = paper,
                };
            }

            string host = AddPrinterHost.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(host)) return null;
            int port = !double.IsNaN(AddPrinterPort.Value) && AddPrinterPort.Value >= 1
                ? (int)AddPrinterPort.Value : 9100;
            return new ConfiguredPrinter
            {
                Name = name,
                ConnectionType = PostBridge.Domain.Enums.ConnectionType.Network,
                Host = host,
                Port = port,
                PaperWidthMm = paper,
            };
        }

        private async void ProbePrinter_Click(object sender, RoutedEventArgs e)
        {
            var p = BuildPrinterFromForm();
            if (p == null) { AddPrinterStatus.Text = _res.GetString("AddPrinterInvalid"); return; }
            AddPrinterStatus.Text = "…";
            bool ok = await _transportFactory.Create(p).ProbeAsync();
            AddPrinterStatus.Text = _res.GetString(ok ? "ProbeOk" : "ProbeFail");
        }

        private async void AddPrinterManually_Click(object sender, RoutedEventArgs e)
        {
            if (AddPrinterStatus != null) AddPrinterStatus.Text = string.Empty;
            AddPrinterDialog.XamlRoot = this.Content.XamlRoot;
            await AddPrinterDialog.ShowAsync();
        }

        private void AddPrinterDialog_Add(ContentDialog sender, ContentDialogButtonClickEventArgs args)
        {
            var p = BuildPrinterFromForm();
            if (p == null)
            {
                AddPrinterStatus.Text = _res.GetString("AddPrinterInvalid");
                args.Cancel = true; // keep the dialog open on invalid input
                return;
            }

            // Replace any existing printer with the same name.
            _settings.ConfiguredPrinters.RemoveAll(c => string.Equals(c.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            var dup = ConfiguredPrinters.FirstOrDefault(c => string.Equals(c.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (dup != null) ConfiguredPrinters.Remove(dup);

            _settings.ConfiguredPrinters.Add(p);
            ConfiguredPrinters.Add(p);
            _settingsStore.Save(_settings);
            UpdateConfiguredEmpty();

            AddPrinterName.Text = string.Empty;
            AddPrinterHost.Text = string.Empty;
            AddPrinterStatus.Text = string.Empty;
            _ = LoadPrintersAsync();
        }

        private void UpdateConfiguredEmpty()
        {
            if (ConfiguredEmptyText != null)
                ConfiguredEmptyText.Visibility = ConfiguredPrinters.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void TestConfiguredPrinter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string name)
                await TestPrintAsync(name);
        }

        private async void ProbeConfiguredPrinter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string name) return;
            var p = _settings.ConfiguredPrinters.FirstOrDefault(c => c.Name == name);
            if (p == null) return;
            AddPrinterStatus.Text = "…";
            bool ok = await _transportFactory.Create(p).ProbeAsync();
            AddPrinterStatus.Text = $"{name}: " + _res.GetString(ok ? "ProbeOk" : "ProbeFail");
        }

        private async void RemoveConfiguredPrinter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string name) return;
            _settings.ConfiguredPrinters.RemoveAll(c => c.Name == name);
            var existing = ConfiguredPrinters.FirstOrDefault(c => c.Name == name);
            if (existing != null) ConfiguredPrinters.Remove(existing);
            _settingsStore.Save(_settings);
            UpdateConfiguredEmpty();
            await LoadPrintersAsync();
        }

        /// <summary>Saves the current connector configuration to disk.</summary>
        private void PersistSettings()
        {
            if (_settingsStore == null) return;
            _settings.ExposeOnNetwork = _networkExposed;
            if (PortNumberBox != null && !double.IsNaN(PortNumberBox.Value) &&
                PortNumberBox.Value is >= 1 and <= 65535)
                _settings.Port = (int)PortNumberBox.Value;
            _settings.AllowedOrigins = CorsOrigins.Select(o => o.Url).ToList();
            _settingsStore.Save(_settings);
        }

        private void NetworkHintActive()
        {
            // Dim the network row when it is not actually being served.
            if (NetworkEndpointText != null)
                NetworkEndpointText.Opacity = _networkExposed ? 1.0 : 0.5;
        }

        private static string GetLocalIpAddress()
        {
            try
            {
                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                    foreach (var ip in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ip.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            return ip.Address.ToString();
                    }
                }
            }
            catch { }
            return "localhost";
        }

        // =====================================================================
        //  USB DEVICES / DRIVER (pillars 1 & 2)
        // =====================================================================
        private async Task LoadUsbDevicesAsync()
        {
            try
            {
                UsbDevices.Clear();

                // 1) Real printers installed on this machine (Windows print queues).
                var installed = (await _getPrintersUseCase.ExecuteAsync())?.ToList()
                                ?? new List<PrinterInfo>();
                foreach (var p in installed)
                    UsbDevices.Add(new UsbDeviceVm(p));

                // 2) Raw USB devices we can swap the driver on, skipping ones that
                //    already match an installed queue by name.
                var usb = await _usbDriver.EnumerateUsbPrintersAsync();
                foreach (var d in usb)
                {
                    bool already = installed.Any(p =>
                        !string.IsNullOrEmpty(p.Name) &&
                        (p.Name.Contains(d.Name, StringComparison.OrdinalIgnoreCase) ||
                         d.Name.Contains(p.Name, StringComparison.OrdinalIgnoreCase)));
                    // Always surface WebUSB-bound devices (they have no print queue).
                    if (!already || d.DriverMode == Domain.Enums.DriverMode.WebUsb)
                        UsbDevices.Add(new UsbDeviceVm(d));
                }

                UsbEmptyText.Visibility = UsbDevices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                await ShowMessageAsync("PostBridge", string.Format(_res.GetString("ErrorPrefix"), ex.Message));
            }
        }

        private async void RefreshUsb_Click(object sender, RoutedEventArgs e)
        {
            _usbLoadedOnce = true;
            await LoadUsbDevicesAsync();
        }

        private void AutoConfig_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not UsbDeviceVm vm) return;
            var caps = _autoConfig.Recommend(vm.Info);
            string yes = _res.GetString("CommonYes");
            string no = _res.GetString("CommonNo");
            vm.RecommendationText = string.Format(_res.GetString("AutoConfigReco"),
                caps.Source, caps.Confidence, caps.PaperWidthMm, caps.DotsPerLine, caps.Dpi,
                caps.SupportsAutoCut ? yes : no, caps.SupportsCashDrawer ? yes : no,
                caps.CodePage, caps.Density, caps.Speed);
        }

        private async void InstallWebUsb_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not UsbDeviceVm vm) return;
            var confirm = await ShowConfirmAsync(
                _res.GetString("WebUsbConfirmTitle"),
                string.Format(_res.GetString("WebUsbConfirmMsg"), vm.Name));
            if (!confirm) return;

            var result = await _usbDriver.InstallWebUsbDriverAsync(vm.Info);
            await ShowMessageAsync(result.Success ? _res.GetString("WebUsbOkTitle") : _res.GetString("WebUsbFailTitle"), result.Message);
            await LoadUsbDevicesAsync();
        }

        private async void RestoreNative_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not UsbDeviceVm vm) return;
            var confirm = await ShowConfirmAsync(
                _res.GetString("RestoreConfirmTitle"),
                string.Format(_res.GetString("RestoreConfirmMsg"), vm.Name));
            if (!confirm) return;

            var result = await _usbDriver.RestoreNativeDriverAsync(vm.Info);
            await ShowMessageAsync(result.Success ? _res.GetString("RestoreOkTitle") : _res.GetString("RestoreFailTitle"), result.Message);
            await LoadUsbDevicesAsync();
        }

        // ---- small dialog helpers ----
        private async Task ShowMessageAsync(string title, string message)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = _res.GetString("CommonClose"),
                XamlRoot = RootGrid.XamlRoot,
            };
            await dialog.ShowAsync();
        }

        private async Task<bool> ShowConfirmAsync(string title, string message)
        {
            var dialog = new ContentDialog
            {
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = _res.GetString("CommonContinue"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = RootGrid.XamlRoot,
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }

        private void AddOrigin_Click(object sender, RoutedEventArgs e)
        {
            var originUrl = NewOriginTextBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(originUrl) && !CorsOrigins.Any(o => o.Url == originUrl))
            {
                CorsOrigins.Add(new OriginInfo
                {
                    Url = originUrl,
                    Status = "Connected",
                    Uptime = "0m",
                    LastConnection = DateTime.Now.ToString("HH:mm:ss")
                });
                NewOriginTextBox.Text = string.Empty;
                CORSStatusText.Text = string.Format(_res.GetString("CorsAllowingN"), CorsOrigins.Count);
                PersistSettings();
            }
        }

        private void RemoveOrigin_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is OriginInfo originInfo)
            {
                CorsOrigins.Remove(originInfo);
                CORSStatusText.Text = CorsOrigins.Count == 0
                    ? _res.GetString("CorsAllowingAll")
                    : string.Format(_res.GetString("CorsAllowingN"), CorsOrigins.Count);
                PersistSettings();
            }
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ThemeComboBox == null) return;
            Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values["AppTheme"] = ThemeComboBox.SelectedIndex;
            ApplyThemeFromSelection();
        }

        // Resolves the chosen theme explicitly. For "System default" we read the live OS
        // theme so a change in Windows updates the app immediately (ElementTheme.Default
        // does not re-evaluate on its own).
        private void ApplyThemeFromSelection()
        {
            if (this.Content is not FrameworkElement root || ThemeComboBox == null) return;
            root.RequestedTheme = ThemeComboBox.SelectedIndex switch
            {
                0 => ElementTheme.Light,
                1 => ElementTheme.Dark,
                _ => IsSystemDark() ? ElementTheme.Dark : ElementTheme.Light,
            };
        }

        private bool IsSystemDark()
        {
            var c = _uiSettings.GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
            // Background is black in dark mode, white in light mode.
            return c.R < 128;
        }

        private void UiSettings_ColorValuesChanged(Windows.UI.ViewManagement.UISettings sender, object args)
        {
            // Fires on a background thread when the OS theme/accent changes.
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ThemeComboBox?.SelectedIndex == 2) ApplyThemeFromSelection();
            });
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || LanguageComboBox == null) return;

            string selectedLang = LanguageComboBox.SelectedIndex == 1 ? "es-ES" : "en-US";
            if (Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride == selectedLang) return;

            // Apply immediately by rebuilding the window under the new language (no restart).
            ((App)Microsoft.UI.Xaml.Application.Current).SwitchLanguage(selectedLang);
        }

        /// <summary>Tears down this window's external resources before the language switch recreates it.</summary>
        public async Task PrepareForLanguageSwitchAsync()
        {
            _exiting = true; // let AppWindow_Closing actually close instead of hiding to tray
            try { await _server.StopAsync(); } catch { }
            try { TrayIcon?.Dispose(); } catch { }
        }

        public void CloseForLanguageSwitch()
        {
            try { this.Close(); } catch { }
        }

        private void MicaToggleSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            bool on = MicaToggleSwitch?.IsOn ?? true;
            ApplyMica(on);
            Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalSettings.Values["AppMica"] = on;
        }

        private void ApplyMica(bool on)
        {
            // When Mica is on, the solid background layer must be hidden so the
            // translucent backdrop is actually visible.
            this.SystemBackdrop = on ? new MicaBackdrop() : null;
            if (BackgroundLayer != null)
                BackgroundLayer.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        private bool _syncingStartupToggle;

        private async void StartupToggleSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_syncingStartupToggle || StartupToggleSwitch == null) return;

            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync("PostBridgeStartup");
                if (StartupToggleSwitch.IsOn)
                {
                    var state = await task.RequestEnableAsync();
                    if (state is Windows.ApplicationModel.StartupTaskState.DisabledByUser
                              or Windows.ApplicationModel.StartupTaskState.DisabledByPolicy)
                    {
                        _syncingStartupToggle = true;
                        StartupToggleSwitch.IsOn = false;
                        _syncingStartupToggle = false;
                        await ShowStartupBlockedAsync();
                    }
                }
                else
                {
                    task.Disable();
                }
            }
            catch { }
        }

        private async Task InitStartupToggleAsync()
        {
            if (StartupToggleSwitch == null) return;
            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync("PostBridgeStartup");
                bool on = task.State is Windows.ApplicationModel.StartupTaskState.Enabled
                                     or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;

                _syncingStartupToggle = true;
                StartupToggleSwitch.IsOn = on;
                _syncingStartupToggle = false;

                if (task.State is Windows.ApplicationModel.StartupTaskState.DisabledByUser
                              or Windows.ApplicationModel.StartupTaskState.DisabledByPolicy
                              or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy)
                    StartupToggleSwitch.IsEnabled = false;
            }
            catch { }
        }

        private async Task ShowStartupBlockedAsync()
        {
            var dialog = new ContentDialog
            {
                Title = _res.GetString("StartupBlockedTitle"),
                Content = _res.GetString("StartupBlockedMessage"),
                CloseButtonText = _res.GetString("CommonOk"),
                XamlRoot = RootGrid.XamlRoot,
            };
            await dialog.ShowAsync();
        }

        // --- Navigation from Home Cards ---
        private void ActionCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string tag)
            {
                var navItem = NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == tag);
                if (navItem != null)
                {
                    NavView.SelectedItem = navItem;
                }
            }
        }

        // =====================================================================
        //  TICKET DESIGNER
        // =====================================================================
        public ObservableCollection<TicketElement> TicketElements { get; } = new();
        public ObservableCollection<TicketTemplate> Templates { get; } = new();
        public ObservableCollection<TicketVariable> TicketVariables { get; } = new();

        private TicketTemplate? _activeTemplate;
        private bool _loadingTemplate;
        private int _previewVersion;

        private static string TemplatesFilePath =>
            Path.Combine(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName, "ticket_templates.json");

        private static string LayoutFilePath =>
            Path.Combine(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName, "ticket_layout.json");

        private void LoadProject()
        {
            TicketProject? project = null;
            try
            {
                if (File.Exists(TemplatesFilePath))
                {
                    project = JsonSerializer.Deserialize<TicketProject>(File.ReadAllText(TemplatesFilePath));
                }
                else if (File.Exists(LayoutFilePath))
                {
                    // Migrate a legacy single-layout file into one template.
                    var legacy = TryLoadLegacyLayout(File.ReadAllText(LayoutFilePath));
                    if (legacy != null)
                    {
                        project = new TicketProject { Templates = { legacy }, ActiveId = legacy.Id };
                    }
                }
            }
            catch { }

            Templates.Clear();
            if (project?.Templates != null && project.Templates.Count > 0)
            {
                foreach (var t in project.Templates) Templates.Add(t);
            }
            else
            {
                Templates.Add(CreateDefaultTemplate());
            }

            _activeTemplate = Templates.FirstOrDefault(t => t.Id == project?.ActiveId) ?? Templates[0];

            TemplateComboBox.SelectedItem = _activeTemplate;
            LoadActiveIntoEditor();
            SaveProject();
        }

        private static TicketTemplate? TryLoadLegacyLayout(string json)
        {
            try
            {
                // New layout object?
                var layout = JsonSerializer.Deserialize<TicketLayout>(json);
                if (layout?.Elements != null && layout.Elements.Count > 0)
                    return new TicketTemplate { Name = "Ticket 1", PaperWidthMm = layout.PaperWidthMm, Elements = layout.Elements };
            }
            catch { }
            try
            {
                // Bare element array?
                var elements = JsonSerializer.Deserialize<List<TicketElement>>(json);
                if (elements != null && elements.Count > 0)
                    return new TicketTemplate { Name = "Ticket 1", Elements = elements };
            }
            catch { }
            return null;
        }

        private TicketTemplate CreateDefaultTemplate()
        {
            return new TicketTemplate
            {
                Name = "Ticket 1",
                PaperWidthMm = 80,
                Elements =
                {
                    new TicketElement { ElementType = "Text", ContentPreview = "PostBridge", IsBold = true, TextAlignment = "Center", FontSize = 24 },
                    new TicketElement { ElementType = "Text", ContentPreview = "Thank you for your purchase!", TextAlignment = "Center", FontSize = 16 },
                    new TicketElement { ElementType = "Separator", ContentPreview = "--------------------" },
                    new TicketElement { ElementType = "QRCode", ContentPreview = "https://postbridge.app", ForegroundColorHex = "#000000" },
                }
            };
        }

        private void LoadActiveIntoEditor()
        {
            if (_activeTemplate == null) return;

            _loadingTemplate = true;

            foreach (var el in TicketElements) el.PropertyChanged -= TicketElement_PropertyChanged;
            TicketElements.Clear();
            foreach (var el in _activeTemplate.Elements)
            {
                WireColumns(el);
                TicketElements.Add(el);
            }

            foreach (var v in TicketVariables) v.PropertyChanged -= TicketVariable_PropertyChanged;
            TicketVariables.Clear();
            foreach (var v in _activeTemplate.Variables) TicketVariables.Add(v);

            PaperSizeComboBox.SelectedIndex = _activeTemplate.PaperWidthMm <= 58 ? 0 : 1;
            SelectTicketFont(_activeTemplate.FontFamily);

            _loadingTemplate = false;
            RefreshPreview();
        }

        // =====================================================================
        //  TICKET VARIABLES
        // =====================================================================
        private void TicketVariables_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
                foreach (TicketVariable v in e.NewItems) v.PropertyChanged += TicketVariable_PropertyChanged;
            if (e.OldItems != null)
                foreach (TicketVariable v in e.OldItems) v.PropertyChanged -= TicketVariable_PropertyChanged;

            if (!_loadingTemplate) SaveVariables();
        }

        private void TicketVariable_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_loadingTemplate) SaveVariables();
        }

        private void SaveVariables()
        {
            if (_activeTemplate == null) return;
            _activeTemplate.Variables = TicketVariables.ToList();
            SaveProject();
        }

        private async void AddVariable_Click(object sender, RoutedEventArgs e)
        {
            var v = new TicketVariable { Name = SuggestVariableName() };
            if (await ShowVariableFormAsync(v))
                TicketVariables.Add(v); // subscription + save happen on add
        }

        private async void EditVariable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is TicketVariable v)
                await ShowVariableFormAsync(v); // edits raise PropertyChanged -> SaveVariables
        }

        private string SuggestVariableName()
        {
            string baseName = "variable";
            string name = baseName;
            int i = 2;
            while (TicketVariables.Any(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase)))
                name = baseName + i++;
            return name;
        }

        /// <summary>Modal form to create/edit a variable. Returns true if accepted.</summary>
        private async Task<bool> ShowVariableFormAsync(TicketVariable target)
        {
            var nameBox = new TextBox
            {
                Text = target.Name,
                Header = _res.GetString("VarFormName"),
                PlaceholderText = "total",
            };

            // --- Type selector ---
            var typeCombo = new ComboBox
            {
                Header = _res.GetString("VarTypeHeader"),
                HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            };
            typeCombo.Items.Add(_res.GetString("VarTypeText"));
            typeCombo.Items.Add(_res.GetString("VarTypeNumber"));
            typeCombo.Items.Add(_res.GetString("VarTypeArray"));
            typeCombo.Items.Add(_res.GetString("VarTypeImage"));
            typeCombo.SelectedIndex = (int)target.Type;

            var defBox = new TextBox
            {
                Text = target.DefaultValue,
                Header = _res.GetString("VarFormDefault"),
            };
            var descBox = new TextBox
            {
                Text = target.Description,
                Header = _res.GetString("VarFormDesc"),
            };

            // --- Number format (conditional) ---
            var formatBox = new TextBox
            {
                Text = target.NumberFormat,
                Header = _res.GetString("VarNumFormatHeader"),
                PlaceholderText = "N2",
                Visibility = target.Type == VariableType.Number ? Visibility.Visible : Visibility.Collapsed,
            };

            var workingFields = new List<ArrayFieldDefinition>();
            foreach (var f in target.Fields)
                workingFields.Add(new ArrayFieldDefinition { Name = f.Name, Type = f.Type, Description = f.Description });

            var fieldsContainer = new StackPanel { Spacing = 8 };

            var exampleBox = new TextBox
            {
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                MaxHeight = 180,
            };

            void RefreshExample()
            {
                string varName = (nameBox.Text ?? string.Empty).Trim().Replace(" ", "_");
                if (string.IsNullOrEmpty(varName)) varName = "items";

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine("  \"variables\": {");
                sb.AppendLine($"    \"{varName}\": [");
                sb.AppendLine("      {");
                var usable = workingFields.Where(f => !string.IsNullOrWhiteSpace(f.Name)).ToList();
                for (int i = 0; i < usable.Count; i++)
                {
                    var f = usable[i];
                    string sample = f.Type switch
                    {
                        VariableType.Number => "9.99",
                        VariableType.Image => "\"data:image/png;base64,...\"",
                        _ => "\"texto\"",
                    };
                    string comma = i < usable.Count - 1 ? "," : string.Empty;
                    sb.AppendLine($"        \"{f.Name}\": {sample}{comma}");
                }
                if (usable.Count == 0)
                    sb.AppendLine("        \"campo\": \"texto\"");
                sb.AppendLine("      }");
                sb.AppendLine("    ]");
                sb.AppendLine("  }");
                sb.Append("}");
                exampleBox.Text = sb.ToString();
            }

            void AddFieldRow(ArrayFieldDefinition def)
            {
                var fieldNameBox = new TextBox { Text = def.Name, PlaceholderText = _res.GetString("FieldNamePh"), Width = 200, Header = _res.GetString("FieldNameHeader") };
                fieldNameBox.TextChanged += (_, _) => { def.Name = fieldNameBox.Text ?? string.Empty; RefreshExample(); };

                var typeCombo2 = new ComboBox { Header = _res.GetString("FieldTypeHeader"), Width = 130 };
                typeCombo2.Items.Add(_res.GetString("VarTypeText"));
                typeCombo2.Items.Add(_res.GetString("VarTypeNumber"));
                typeCombo2.Items.Add(_res.GetString("VarTypeImage"));
                typeCombo2.SelectedIndex = def.Type switch
                {
                    VariableType.Number => 1,
                    VariableType.Image => 2,
                    _ => 0,
                };
                typeCombo2.SelectionChanged += (_, _) =>
                {
                    def.Type = typeCombo2.SelectedIndex switch
                    {
                        1 => VariableType.Number,
                        2 => VariableType.Image,
                        _ => VariableType.String,
                    };
                    RefreshExample();
                };

                var removeBtn = new Button { Content = _res.GetString("CommonRemove"), VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom };

                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(fieldNameBox);
                row.Children.Add(typeCombo2);
                row.Children.Add(removeBtn);

                removeBtn.Click += (_, _) =>
                {
                    workingFields.Remove(def);
                    fieldsContainer.Children.Remove(row);
                    RefreshExample();
                };

                fieldsContainer.Children.Add(row);
            }

            foreach (var f in workingFields) AddFieldRow(f);

            var addFieldBtn = new Button { Content = _res.GetString("FieldAddBtn"), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
            addFieldBtn.Click += (_, _) =>
            {
                var nf = new ArrayFieldDefinition { Type = VariableType.String };
                workingFields.Add(nf);
                AddFieldRow(nf);
                RefreshExample();
            };

            var arrayGroup = new StackPanel
            {
                Spacing = 8,
                Visibility = target.Type == VariableType.Array ? Visibility.Visible : Visibility.Collapsed,
            };
            arrayGroup.Children.Add(new TextBlock { Text = _res.GetString("ArrayStructTitle"), FontSize = 13 });
            arrayGroup.Children.Add(new TextBlock
            {
                Text = _res.GetString("ArrayStructHint"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(180, 150, 150, 150)),
                FontSize = 12,
            });
            arrayGroup.Children.Add(fieldsContainer);
            arrayGroup.Children.Add(addFieldBtn);
            arrayGroup.Children.Add(new TextBlock { Text = _res.GetString("ArrayJsonTitle"), FontSize = 13, Margin = new Thickness(0, 6, 0, 0) });
            arrayGroup.Children.Add(exampleBox);
            RefreshExample();
            nameBox.TextChanged += (_, _) => RefreshExample();

            // --- Image hint (conditional) ---
            var imageHint = new TextBlock
            {
                Text = _res.GetString("ImageHint"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(180, 150, 150, 150)),
                FontSize = 12,
                Visibility = target.Type == VariableType.Image ? Visibility.Visible : Visibility.Collapsed,
            };

            typeCombo.SelectionChanged += (_, _) =>
            {
                int idx = typeCombo.SelectedIndex;
                formatBox.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
                arrayGroup.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
                imageHint.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
                defBox.Visibility = idx == 2 ? Visibility.Collapsed : Visibility.Visible;
            };

            var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
            panel.Children.Add(nameBox);
            panel.Children.Add(typeCombo);
            panel.Children.Add(defBox);
            panel.Children.Add(formatBox);
            panel.Children.Add(arrayGroup);
            panel.Children.Add(imageHint);
            panel.Children.Add(descBox);

            var dialog = new ContentDialog
            {
                Title = _res.GetString("VarFormTitle"),
                Content = panel,
                PrimaryButtonText = _res.GetString("CommonSave"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return false;

            // Normalize the name into a valid token key (no spaces).
            string name = (nameBox.Text ?? string.Empty).Trim().Replace(" ", "_");
            if (string.IsNullOrEmpty(name)) return false;

            target.Name = name;
            target.Type = (VariableType)typeCombo.SelectedIndex;
            target.DefaultValue = defBox.Text ?? string.Empty;
            target.NumberFormat = formatBox.Text ?? string.Empty;
            target.Description = descBox.Text ?? string.Empty;

            target.Fields.Clear();
            if (target.Type == VariableType.Array)
                foreach (var f in workingFields)
                    if (!string.IsNullOrWhiteSpace(f.Name))
                    {
                        f.Name = f.Name.Trim().Replace(" ", "_");
                        target.Fields.Add(f);
                    }
            return true;
        }

        private void RemoveVariable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is TicketVariable v)
                TicketVariables.Remove(v);
        }

        private void InsertVariable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not TicketVariable v) return;
            if (string.IsNullOrWhiteSpace(v.Name)) return;
            // Insert the token as a styleable text element the user can format.
            TicketElements.Add(new TicketElement
            {
                ElementType = "Text",
                ContentPreview = v.Token,
                TextAlignment = "Left",
                FontSize = 16,
            });
        }

        /// <summary>
        /// Opens a menu of the ticket's variables and inserts the chosen token at
        /// the caret of the associated TextBox (text content or a column cell).
        /// </summary>
        private List<(string Name, string Token)> AvailableTokens()
        {
            var list = TicketVariables
                .Where(v => !string.IsNullOrWhiteSpace(v.Name))
                .Select(v => (v.Name, v.Token))
                .ToList();
            foreach (var (name, _) in SystemTicketVariables.Definitions)
                if (!list.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
                    list.Add((name, "{{" + name + "}}"));
            return list;
        }

        private void InsertVarIntoBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not TextBox box) return;

            var flyout = new MenuFlyout();
            var tokens = AvailableTokens();
            if (tokens.Count == 0)
            {
                flyout.Items.Add(new MenuFlyoutItem { Text = _res.GetString("DesignerVarsEmpty"), IsEnabled = false });
            }
            else
            {
                foreach (var (_, token) in tokens)
                {
                    var item = new MenuFlyoutItem { Text = token };
                    var captured = token;
                    item.Click += (_, _) => InsertAtCaret(box, captured);
                    flyout.Items.Add(item);
                }
            }
            flyout.ShowAt(btn);
        }

        private void VarAutoComplete_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox box) return;
            int caret = box.SelectionStart;
            string text = box.Text ?? string.Empty;
            if (caret < 2 || text[caret - 1] != '{' || text[caret - 2] != '{') return;

            var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom };
            foreach (var (name, _) in AvailableTokens())
            {
                var item = new MenuFlyoutItem { Text = name };
                var completion = name + "}}";
                item.Click += (_, _) => InsertAtCaret(box, completion);
                flyout.Items.Add(item);
            }
            if (flyout.Items.Count > 0) flyout.ShowAt(box);
        }

        private static void InsertAtCaret(TextBox box, string text)
        {
            int i = Math.Clamp(box.SelectionStart, 0, box.Text?.Length ?? 0);
            string current = box.Text ?? string.Empty;
            box.Text = current[..i] + text + current[i..];
            box.SelectionStart = i + text.Length;
            box.Focus(FocusState.Programmatic);
        }

        private void SyncAndSave()
        {
            if (_activeTemplate == null) return;
            _activeTemplate.Elements = TicketElements.ToList();
            SaveProject();
            RefreshPreview();
        }

        private void SaveProject()
        {
            if (_activeTemplate == null) return;
            try
            {
                var project = new TicketProject
                {
                    ActiveId = _activeTemplate.Id,
                    Templates = Templates.ToList()
                };
                File.WriteAllText(TemplatesFilePath, JsonSerializer.Serialize(project));

                // Flattened active layout consumed by the HTTP bridge when printing.
                var layout = new TicketLayout
                {
                    PaperWidthMm = _activeTemplate.PaperWidthMm,
                    FontFamily = _activeTemplate.FontFamily,
                    Elements = _activeTemplate.Elements,
                    Variables = _activeTemplate.Variables
                };
                File.WriteAllText(LayoutFilePath, JsonSerializer.Serialize(layout));
            }
            catch { }
        }

        private void TicketElements_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
                foreach (TicketElement item in e.NewItems) item.PropertyChanged += TicketElement_PropertyChanged;
            if (e.OldItems != null)
                foreach (TicketElement item in e.OldItems) item.PropertyChanged -= TicketElement_PropertyChanged;

            if (!_loadingTemplate)
            {
                SyncAndSave();
                // Auto-select a newly added element so its editor opens.
                if (e.NewItems is { Count: > 0 } && DesignerListView != null)
                    DesignerListView.SelectedItem = e.NewItems[^1];
            }
        }

        private void TicketElement_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Selection/display-only changes must not trigger a save+preview rebuild.
            if (e.PropertyName is nameof(TicketElement.IsEditing)
                or nameof(TicketElement.DisplayName)
                or nameof(TicketElement.TypeLabel)) return;
            if (!_loadingTemplate) SyncAndSave();
        }

        private void DesignerListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var selected = DesignerListView.SelectedItem as TicketElement;
            foreach (var el in TicketElements)
                el.IsEditing = ReferenceEquals(el, selected);
            UpdatePreviewSelectionHighlight(selected);
        }

        private void UpdatePreviewSelectionHighlight(TicketElement? selected)
        {
            if (PreviewStack == null) return;
            var accent = ResBrush("BrandAccentBrush");
            var transparent = new SolidColorBrush(Colors.Transparent);
            foreach (var child in PreviewStack.Children)
                if (child is Border b)
                    b.BorderBrush = ReferenceEquals(b.Tag, selected) ? accent : transparent;
        }

        // Bound the designer to the visible viewport so the elements list and the
        // preview scroll internally and the preview stays pinned (doesn't scroll away).
        private void ContentScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (DesignerBody == null) return;
            double available = ContentScroll.ViewportHeight;
            if (available <= 0) available = e.NewSize.Height;
            double h = available - 84;
            DesignerBody.Height = h > 360 ? h : 360;

            ApplyDesignerResponsiveLayout(e.NewSize.Width);
        }

        private void ApplyDesignerResponsiveLayout(double width)
        {
            if (PaletteColumn == null || PaletteCard == null) return;

            bool showPalette = width >= 760;
            PaletteCard.Visibility = showPalette ? Visibility.Visible : Visibility.Collapsed;
            PaletteColumn.Width = showPalette
                ? new GridLength(width < 1000 ? 176 : 220)
                : new GridLength(0);
        }

        // --- Template management ---
        private void TemplateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _loadingTemplate) return;
            if (TemplateComboBox.SelectedItem is not TicketTemplate t) return;
            if (t == _activeTemplate) return;

            if (_activeTemplate != null) _activeTemplate.Elements = TicketElements.ToList();
            _activeTemplate = t;
            LoadActiveIntoEditor();
            SaveProject();
        }

        private void PaperSize_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _loadingTemplate || _activeTemplate == null) return;
            if (PaperSizeComboBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out int mm))
            {
                _activeTemplate.PaperWidthMm = mm;
                SaveProject();
                RefreshPreview();
            }
        }

        /// <summary>Selects the matching item in the ticket-level font picker (falls back to Consolas).</summary>
        private void SelectTicketFont(string? fontFamily)
        {
            if (TicketFontComboBox == null) return;
            var target = string.IsNullOrWhiteSpace(fontFamily) ? "Consolas" : fontFamily;
            foreach (var obj in TicketFontComboBox.Items)
            {
                if (obj is ComboBoxItem it && string.Equals(it.Content as string, target, StringComparison.OrdinalIgnoreCase))
                {
                    TicketFontComboBox.SelectedItem = it;
                    return;
                }
            }
            TicketFontComboBox.SelectedIndex = 0;
        }

        private void TicketFont_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _loadingTemplate || _activeTemplate == null) return;
            if (TicketFontComboBox.SelectedItem is ComboBoxItem item && item.Content is string font && !string.IsNullOrWhiteSpace(font))
            {
                _activeTemplate.FontFamily = font;
                SaveProject();
                RefreshPreview();
            }
        }

        private void NewTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_activeTemplate != null) _activeTemplate.Elements = TicketElements.ToList();

            var t = new TicketTemplate
            {
                Name = _res.GetString("NewTemplateName"),
                PaperWidthMm = 80,
                Elements = { new TicketElement { ElementType = "Text", ContentPreview = "New ticket", TextAlignment = "Center", FontSize = 16 } }
            };
            Templates.Add(t);
            _activeTemplate = t;
            TemplateComboBox.SelectedItem = t; // guarded handler won't re-switch
            LoadActiveIntoEditor();
            SaveProject();
        }

        private async void RenameTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_activeTemplate == null) return;

            var input = new TextBox { Text = _activeTemplate.Name, PlaceholderText = _res.GetString("RenamePlaceholder") };
            var dialog = new ContentDialog
            {
                Title = _res.GetString("RenameTitle"),
                Content = input,
                PrimaryButtonText = _res.GetString("CommonSave"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.Content.XamlRoot
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                var name = input.Text?.Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    _activeTemplate.Name = name;
                    SaveProject();
                }
            }
        }

        private void DuplicateTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_activeTemplate == null) return;
            _activeTemplate.Elements = TicketElements.ToList();

            var copy = new TicketTemplate
            {
                Name = _activeTemplate.Name + _res.GetString("CopySuffix"),
                PaperWidthMm = _activeTemplate.PaperWidthMm,
                FontFamily = _activeTemplate.FontFamily,
                Elements = _activeTemplate.Elements.Select(CloneElement).ToList()
            };
            Templates.Add(copy);
            _activeTemplate = copy;
            TemplateComboBox.SelectedItem = copy;
            LoadActiveIntoEditor();
            SaveProject();
        }

        private static TicketElement CloneElement(TicketElement s) => new()
        {
            ElementType = s.ElementType,
            ContentPreview = s.ContentPreview,
            IsBold = s.IsBold,
            TextAlignment = s.TextAlignment,
            FontSize = s.FontSize,
            SpaceLines = s.SpaceLines,
            BarcodeType = s.BarcodeType,
            Scale = s.Scale,
            ForegroundColorHex = s.ForegroundColorHex,
            QrLogoPath = s.QrLogoPath,
            ImagePath = s.ImagePath,
            DynamicImageVariable = s.DynamicImageVariable,
            ArrayVariableName = s.ArrayVariableName,
            ShowArrayHeader = s.ShowArrayHeader,
            ArraySeparatorStyle = s.ArraySeparatorStyle,
            Columns = new System.Collections.ObjectModel.ObservableCollection<TicketColumn>(
                s.Columns.Select(c => new TicketColumn
                {
                    Text = c.Text,
                    TextAlignment = c.TextAlignment,
                    IsBold = c.IsBold,
                    FontSize = c.FontSize,
                    Width = c.Width,
                })),
            ArrayColumns = new System.Collections.ObjectModel.ObservableCollection<ArrayColumnDefinition>(
                s.ArrayColumns.Select(c => new ArrayColumnDefinition
                {
                    PropertyName = c.PropertyName,
                    Header = c.Header,
                    TextAlignment = c.TextAlignment,
                    Width = c.Width,
                    Format = c.Format,
                    IsBold = c.IsBold,
                    IsItalic = c.IsItalic,
                    FontSize = c.FontSize,
                }))
        };

        private async void DeleteTemplate_Click(object sender, RoutedEventArgs e)
        {
            if (_activeTemplate == null) return;

            var dialog = new ContentDialog
            {
                Title = _res.GetString("DeleteTemplateTitle"),
                Content = _res.GetString("DeleteTemplateMessage"),
                PrimaryButtonText = _res.GetString("CommonDelete"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.Content.XamlRoot
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            if (Templates.Count > 1)
            {
                Templates.Remove(_activeTemplate);
                _activeTemplate = Templates[0];
                TemplateComboBox.SelectedItem = _activeTemplate;
                LoadActiveIntoEditor();
                SaveProject();
            }
            else
            {
                // Last template: just clear its content.
                _loadingTemplate = true;
                foreach (var el in TicketElements) el.PropertyChanged -= TicketElement_PropertyChanged;
                TicketElements.Clear();
                _activeTemplate.Elements = new List<TicketElement>();
                _loadingTemplate = false;
                SaveProject();
                RefreshPreview();
            }
        }

        // --- Add elements ---
        private void AddTextElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "Text", ContentPreview = "Normal text sample..." });

        private void AddQRElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "QRCode", ContentPreview = "https://example.com", ForegroundColorHex = "#000000" });

        private void AddBarcodeElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "Barcode", ContentPreview = "123456789012", BarcodeType = "CODE_128" });

        private void AddLogoElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "Image" });

        private void AddSeparatorElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "Separator", ContentPreview = "--------------------" });

        private void AddSpaceElement_Click(object sender, RoutedEventArgs e)
            => TicketElements.Add(new TicketElement { ElementType = "Space", SpaceLines = 1 });

        private void AddColumnsElement_Click(object sender, RoutedEventArgs e)
        {
            // Two cells by default: a left label and a right value (receipt line).
            var el = new TicketElement { ElementType = "Columns" };
            el.Columns.Add(new TicketColumn { Text = "Producto", TextAlignment = "Left" });
            el.Columns.Add(new TicketColumn { Text = "0.00", TextAlignment = "Right" });
            WireColumns(el);
            TicketElements.Add(el);
        }

        private void AddArrayTableElement_Click(object sender, RoutedEventArgs e)
        {
            var arrayVars = TicketVariables.Where(v => v.Type == VariableType.Array).ToList();
            string varName = arrayVars.FirstOrDefault()?.Name ?? "items";

            var el = new TicketElement
            {
                ElementType = "ArrayTable",
                ArrayVariableName = varName,
                ShowArrayHeader = true,
                ArraySeparatorStyle = "None",
            };
            var matchingVar = arrayVars.FirstOrDefault(v =>
                string.Equals(v.Name, varName, StringComparison.OrdinalIgnoreCase));
            if (matchingVar?.Fields is { Count: > 0 })
            {
                foreach (var f in matchingVar.Fields)
                    el.ArrayColumns.Add(new ArrayColumnDefinition
                    {
                        PropertyName = f.Name,
                        Header = f.Name,
                        TextAlignment = f.Type == VariableType.Number ? "Right" : "Left",
                        Width = 1,
                        Format = f.Type == VariableType.Number ? "N2" : string.Empty,
                    });
            }
            else
            {
                el.ArrayColumns.Add(new ArrayColumnDefinition { PropertyName = "nombre", Header = "Producto", TextAlignment = "Left", Width = 3 });
                el.ArrayColumns.Add(new ArrayColumnDefinition { PropertyName = "qty", Header = "Cant.", TextAlignment = "Center", Width = 1 });
                el.ArrayColumns.Add(new ArrayColumnDefinition { PropertyName = "precio", Header = "Precio", TextAlignment = "Right", Width = 2, Format = "N2" });
            }
            TicketElements.Add(el);
        }

        private async void ConfigureArrayTable_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not TicketElement el || !el.IsArrayTableElement) return;

            var arrayVars = TicketVariables.Where(v => v.Type == VariableType.Array).ToList();
            if (arrayVars.Count == 0)
            {
                var warn = new ContentDialog
                {
                    Title = _res.GetString("ArrayTableTitle"),
                    Content = _res.GetString("ArrayWarnMsg"),
                    CloseButtonText = _res.GetString("CommonGotIt"),
                    XamlRoot = RootGrid.XamlRoot,
                };
                await warn.ShowAsync();
                return;
            }

            var arrayCombo = new ComboBox { Header = _res.GetString("ArrayComboHeader"), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch };
            foreach (var v in arrayVars) arrayCombo.Items.Add(v.Name);
            arrayCombo.SelectedItem = arrayVars.Any(v => v.Name == el.ArrayVariableName) ? el.ArrayVariableName : arrayVars[0].Name;

            var headerToggle = new ToggleSwitch { Header = _res.GetString("HeaderToggleHeader"), IsOn = el.ShowArrayHeader };

            var workingCols = new List<ArrayColumnDefinition>();
            foreach (var c in el.ArrayColumns)
                workingCols.Add(new ArrayColumnDefinition
                {
                    PropertyName = c.PropertyName,
                    Header = c.Header,
                    TextAlignment = c.TextAlignment,
                    Width = c.Width,
                    Format = c.Format,
                    IsBold = c.IsBold,
                    IsItalic = c.IsItalic,
                    FontSize = c.FontSize,
                });

            var colsContainer = new StackPanel { Spacing = 8 };

            List<string> FieldNames() => arrayVars
                .FirstOrDefault(v => v.Name == (arrayCombo.SelectedItem as string))?.Fields
                .Select(f => f.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? new List<string>();

            var propCombos = new List<ComboBox>();

            void AddColumnRow(ArrayColumnDefinition def)
            {
                var propCombo = new ComboBox { Header = _res.GetString("FieldNameHeader"), Width = 150, IsEditable = false };
                foreach (var n in FieldNames()) propCombo.Items.Add(n);
                if (!string.IsNullOrEmpty(def.PropertyName) && !propCombo.Items.Contains(def.PropertyName))
                    propCombo.Items.Add(def.PropertyName);
                propCombo.SelectedItem = def.PropertyName;
                propCombo.SelectionChanged += (_, _) => def.PropertyName = propCombo.SelectedItem as string ?? string.Empty;
                propCombos.Add(propCombo);

                var headerBox = new TextBox { Text = def.Header, PlaceholderText = _res.GetString("ColHeaderLabel"), Width = 130, Header = _res.GetString("ColHeaderLabel") };
                headerBox.TextChanged += (_, _) => def.Header = headerBox.Text ?? string.Empty;

                var alignCombo = new ComboBox { Header = _res.GetString("AlignHeader"), Width = 110 };
                alignCombo.Items.Add("Left");
                alignCombo.Items.Add("Center");
                alignCombo.Items.Add("Right");
                alignCombo.SelectedItem = def.TextAlignment is "Center" or "Right" ? def.TextAlignment : "Left";
                alignCombo.SelectionChanged += (_, _) => def.TextAlignment = alignCombo.SelectedItem as string ?? "Left";

                var widthBox = new NumberBox { Header = _res.GetString("WidthHeader"), Value = def.Width, Minimum = 1, Maximum = 12, SmallChange = 1, Width = 90 };
                widthBox.ValueChanged += (_, _) => { if (!double.IsNaN(widthBox.Value) && widthBox.Value >= 1) def.Width = (int)widthBox.Value; };

                var fmtBox = new TextBox { Text = def.Format, PlaceholderText = "N2", Width = 90, Header = _res.GetString("FormatHeader") };
                fmtBox.TextChanged += (_, _) => def.Format = fmtBox.Text ?? string.Empty;

                var sizeBox = new NumberBox { Header = _res.GetString("ColFontSizeHeader"), Value = def.FontSize > 0 ? def.FontSize : double.NaN, PlaceholderText = "auto", Minimum = 6, Maximum = 48, SmallChange = 1, Width = 90 };
                sizeBox.ValueChanged += (_, _) => def.FontSize = double.IsNaN(sizeBox.Value) ? 0 : (int)sizeBox.Value;

                var boldToggle = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton { Content = _res.GetString("ColBoldLabel"), IsChecked = def.IsBold, VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom };
                boldToggle.Checked += (_, _) => def.IsBold = true;
                boldToggle.Unchecked += (_, _) => def.IsBold = false;

                var italicToggle = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton { Content = _res.GetString("ColItalicLabel"), IsChecked = def.IsItalic, VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom };
                italicToggle.Checked += (_, _) => def.IsItalic = true;
                italicToggle.Unchecked += (_, _) => def.IsItalic = false;

                var line1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line1.Children.Add(propCombo);
                line1.Children.Add(headerBox);

                var line2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line2.Children.Add(alignCombo);
                line2.Children.Add(widthBox);
                line2.Children.Add(fmtBox);

                var line3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Bottom };
                line3.Children.Add(sizeBox);
                line3.Children.Add(boldToggle);
                line3.Children.Add(italicToggle);

                var removeBtn = new Button { Content = _res.GetString("CommonRemove"), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Right };

                var inner = new StackPanel { Spacing = 6 };
                inner.Children.Add(line1);
                inner.Children.Add(line2);
                inner.Children.Add(line3);
                inner.Children.Add(removeBtn);

                var card = new Border
                {
                    BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(60, 150, 150, 150)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10),
                    Child = inner,
                };

                removeBtn.Click += (_, _) =>
                {
                    workingCols.Remove(def);
                    propCombos.Remove(propCombo);
                    colsContainer.Children.Remove(card);
                };

                colsContainer.Children.Add(card);
            }

            foreach (var c in workingCols) AddColumnRow(c);

            arrayCombo.SelectionChanged += (_, _) =>
            {
                var names = FieldNames();
                foreach (var combo in propCombos)
                {
                    var current = combo.SelectedItem as string;
                    combo.Items.Clear();
                    foreach (var n in names) combo.Items.Add(n);
                    if (!string.IsNullOrEmpty(current) && !combo.Items.Contains(current)) combo.Items.Add(current);
                    combo.SelectedItem = current;
                }
            };

            var addColBtn = new Button { Content = _res.GetString("ColAddBtn"), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
            addColBtn.Click += (_, _) =>
            {
                var nc = new ArrayColumnDefinition { TextAlignment = "Left", Width = 1 };
                workingCols.Add(nc);
                AddColumnRow(nc);
            };

            var panel = new StackPanel { Spacing = 12, MinWidth = 420 };
            panel.Children.Add(arrayCombo);
            panel.Children.Add(headerToggle);
            panel.Children.Add(new TextBlock { Text = _res.GetString("ColsTitle"), FontSize = 13 });
            panel.Children.Add(colsContainer);
            panel.Children.Add(addColBtn);

            var dialog = new ContentDialog
            {
                Title = _res.GetString("ArrayCfgTitle"),
                Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 520 },
                PrimaryButtonText = _res.GetString("CommonSave"),
                CloseButtonText = _res.GetString("CommonCancel"),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            el.ArrayVariableName = arrayCombo.SelectedItem as string ?? el.ArrayVariableName;
            el.ShowArrayHeader = headerToggle.IsOn;
            el.ArrayColumns.Clear();
            foreach (var c in workingCols)
                if (!string.IsNullOrWhiteSpace(c.PropertyName))
                    el.ArrayColumns.Add(c);

            SyncAndSave();
            RefreshPreview();
        }

        // Persist + refresh when any cell of a Columns element changes.
        private void WireColumns(TicketElement el)
        {
            if (!el.IsColumnsElement) return;
            el.Columns.CollectionChanged -= Columns_CollectionChanged;
            el.Columns.CollectionChanged += Columns_CollectionChanged;
            foreach (var col in el.Columns)
            {
                col.PropertyChanged -= Column_PropertyChanged;
                col.PropertyChanged += Column_PropertyChanged;
            }
        }

        private void Columns_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.NewItems != null)
                foreach (TicketColumn c in e.NewItems) { c.PropertyChanged -= Column_PropertyChanged; c.PropertyChanged += Column_PropertyChanged; }
            if (!_loadingTemplate) SyncAndSave();
        }

        private void Column_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_loadingTemplate) SyncAndSave();
        }

        private void AddColumn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is TicketElement el && el.IsColumnsElement)
            {
                el.Columns.Add(new TicketColumn { Text = "", TextAlignment = "Right" });
                WireColumns(el);
            }
        }

        private void RemoveColumn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is TicketColumn col)
            {
                foreach (var el in TicketElements)
                    if (el.IsColumnsElement && el.Columns.Contains(col))
                    {
                        el.Columns.Remove(col);
                        break;
                    }
            }
        }

        private void RemoveElement_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TicketElement element)
                TicketElements.Remove(element);
        }

        private void MoveElementUp_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TicketElement element)
            {
                int index = TicketElements.IndexOf(element);
                if (index > 0) TicketElements.Move(index, index - 1);
            }
        }

        private void MoveElementDown_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TicketElement element)
            {
                int index = TicketElements.IndexOf(element);
                if (index >= 0 && index < TicketElements.Count - 1) TicketElements.Move(index, index + 1);
            }
        }

        // --- QR color / image pickers ---
        private void QrColor_Changed(ColorPicker sender, ColorChangedEventArgs args)
        {
            if (sender.Tag is TicketElement element)
                element.ForegroundColorHex = HexColor.ToHex(args.NewColor);
        }

        private async void ChooseImage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TicketElement element)
            {
                var path = await PickAndStoreImageAsync();
                if (path != null) element.ImagePath = path;
            }
        }

        private async void ChooseQrLogo_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is TicketElement element)
            {
                var path = await PickAndStoreImageAsync();
                if (path != null) element.QrLogoPath = path;
            }
        }

        private async Task<string?> PickAndStoreImageAsync()
        {
            var picker = new FileOpenPicker();
            var hwnd = WindowNative.GetWindowHandle(this);
            InitializeWithWindow.Initialize(picker, hwnd);
            picker.SuggestedStartLocation = PickerLocationId.PicturesLibrary;
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".gif");

            var file = await picker.PickSingleFileAsync();
            if (file == null) return null;

            var dest = await (await Windows.Storage.StorageFolder.GetFolderFromPathAsync(System.IO.Directory.CreateDirectory(Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged("PostBridge", "PostBridge").LocalPath).FullName)).CreateFolderAsync("ticket_assets", CreationCollisionOption.OpenIfExists);
            var copy = await file.CopyAsync(dest, $"{Guid.NewGuid()}{file.FileType}", NameCollisionOption.ReplaceExisting);
            return copy.Path;
        }

        // --- Live preview ---
        private async void RefreshPreview()
        {
            if (PreviewStack == null) return;

            int version = ++_previewVersion;
            PreviewStack.Children.Clear();

            if (_activeTemplate != null && PreviewPaper != null)
                PreviewPaper.Width = _activeTemplate.PaperWidthMm <= 58 ? 210 : 290;

            double paperWidth = PreviewPaper?.Width ?? 290;
            var black = new SolidColorBrush(Colors.Black);
            var tokens = BuildPreviewTokens();

            foreach (var el in TicketElements.ToList())
            {
                if (version != _previewVersion) return;

                FrameworkElement? fe = null;
                try { fe = await BuildPreviewElementAsync(el, black, paperWidth, tokens); }
                catch { }

                if (version != _previewVersion) return;
                if (fe != null) PreviewStack.Children.Add(WrapSelectablePreview(fe, el));
            }
        }

        private FrameworkElement WrapSelectablePreview(FrameworkElement content, TicketElement el)
        {
            var host = new Border
            {
                Child = content,
                Padding = new Thickness(2),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                BorderBrush = el.IsEditing ? ResBrush("BrandAccentBrush") : new SolidColorBrush(Colors.Transparent),
                Background = new SolidColorBrush(Colors.Transparent),
                Tag = el,
            };
            host.Tapped += PreviewElement_Tapped;
            return host;
        }

        private void PreviewElement_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is TicketElement el)
                DesignerListView.SelectedItem = el;
        }

        private Dictionary<string, string> BuildPreviewTokens()
        {
            var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in TicketVariables)
            {
                if (string.IsNullOrWhiteSpace(v.Name)) continue;
                if (v.Type is VariableType.Array or VariableType.Image) continue;
                if (!string.IsNullOrEmpty(v.DefaultValue)) tokens[v.Name] = v.DefaultValue;
            }
            SystemTicketVariables.ApplyDefaults(tokens);
            return tokens;
        }

        private static string ResolvePreviewTokens(string? text, Dictionary<string, string> tokens)
        {
            if (string.IsNullOrEmpty(text)) return text ?? string.Empty;
            foreach (var kvp in tokens)
                text = text.Replace("{{" + kvp.Key + "}}", kvp.Value, StringComparison.OrdinalIgnoreCase);
            return text;
        }

        private async Task<FrameworkElement?> BuildPreviewElementAsync(TicketElement el, Brush black, double paperWidth, Dictionary<string, string> tokens)
        {
            var ticketFont = new FontFamily(string.IsNullOrWhiteSpace(_activeTemplate?.FontFamily) ? "Consolas" : _activeTemplate!.FontFamily);

            if (el.IsTextElement)
            {
                return new TextBlock
                {
                    Text = ResolvePreviewTokens(el.ContentPreview, tokens),
                    Foreground = black,
                    FontFamily = ticketFont,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = el.FontSize > 0 ? el.FontSize : 16,
                    FontWeight = el.IsBold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                    TextAlignment = el.TextAlignment switch
                    {
                        "Center" => TextAlignment.Center,
                        "Right" => TextAlignment.Right,
                        _ => TextAlignment.Left
                    },
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 4)
                };
            }

            if (el.IsColumnsElement && el.Columns is { Count: > 0 })
            {
                var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                foreach (var col in el.Columns)
                {
                    int w = col.Width > 0 ? col.Width : 1;
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
                }
                int i = 0;
                foreach (var col in el.Columns)
                {
                    var tb = new TextBlock
                    {
                        Text = ResolvePreviewTokens(col.Text, tokens),
                        Foreground = black,
                        FontFamily = ticketFont,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = col.FontSize > 0 ? col.FontSize : 16,
                        FontWeight = col.IsBold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                        TextAlignment = col.TextAlignment switch
                        {
                            "Center" => TextAlignment.Center,
                            "Right" => TextAlignment.Right,
                            _ => TextAlignment.Left
                        },
                    };
                    Grid.SetColumn(tb, i++);
                    grid.Children.Add(tb);
                }
                return grid;
            }

            if (el.IsArrayTableElement && el.ArrayColumns is { Count: > 0 })
            {
                var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 4), Spacing = 2 };

                Grid BuildRow(Func<ArrayColumnDefinition, string> text, bool isHeader)
                {
                    var g = new Grid();
                    foreach (var cd in el.ArrayColumns)
                        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cd.Width > 0 ? cd.Width : 1, GridUnitType.Star) });
                    int i = 0;
                    foreach (var cd in el.ArrayColumns)
                    {
                        bool bold = isHeader || cd.IsBold;
                        bool italic = !isHeader && cd.IsItalic;
                        var tb = new TextBlock
                        {
                            Text = text(cd),
                            Foreground = black,
                            FontFamily = ticketFont,
                            FontSize = cd.FontSize > 0 ? cd.FontSize : 14,
                            FontWeight = bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                            FontStyle = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                            TextAlignment = cd.TextAlignment switch
                            {
                                "Center" => TextAlignment.Center,
                                "Right" => TextAlignment.Right,
                                _ => TextAlignment.Left
                            },
                        };
                        Grid.SetColumn(tb, i++);
                        g.Children.Add(tb);
                    }
                    return g;
                }

                if (el.ShowArrayHeader)
                    stack.Children.Add(BuildRow(cd => string.IsNullOrEmpty(cd.Header) ? cd.PropertyName : cd.Header, true));
                stack.Children.Add(BuildRow(cd => "{" + cd.PropertyName + "}", false));
                return stack;
            }

            if (el.IsSeparatorElement)
            {
                return new Microsoft.UI.Xaml.Shapes.Rectangle
                {
                    Height = 1,
                    Fill = new SolidColorBrush(Colors.Gray),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 6, 0, 6)
                };
            }

            if (el.IsSpaceElement)
            {
                return new Border
                {
                    Height = (el.SpaceLines < 1 ? 1 : el.SpaceLines) * 16,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Background = new SolidColorBrush(Colors.Transparent),
                };
            }

            if (el.IsQRCodeElement && !string.IsNullOrEmpty(el.ContentPreview))
            {
                string content = ResolvePreviewTokens(el.ContentPreview, tokens);
                if (string.IsNullOrEmpty(content)) return null;
                string hex = el.ForegroundColorHex;
                string? logo = string.IsNullOrEmpty(el.QrLogoPath) ? null : el.QrLogoPath;
                byte[] png = await Task.Run(() => CodeImageService.GenerateQrPng(content, hex, logo, 8));
                double qrWidth = Math.Min(paperWidth - 16, 120 * (el.Scale > 0 ? el.Scale : 100) / 100.0);
                return await PngToImageAsync(png, qrWidth);
            }

            if (el.IsBarcodeElement && !string.IsNullOrEmpty(el.ContentPreview))
            {
                string content = ResolvePreviewTokens(el.ContentPreview, tokens);
                if (string.IsNullOrEmpty(content)) return null;
                string type = el.BarcodeType;
                byte[] png = await Task.Run(() => CodeImageService.GenerateBarcodePng(content, type, 320, 90));
                return await PngToImageAsync(png, paperWidth - 32);
            }

            if (el.IsImageElement && !string.IsNullOrEmpty(el.ImagePath) && File.Exists(el.ImagePath))
            {
                var bmp = new BitmapImage(new Uri(el.ImagePath));
                double imgWidth = Math.Min(paperWidth - 16, paperWidth * 0.7 * (el.Scale > 0 ? el.Scale : 100) / 100.0);
                return new Image
                {
                    Source = bmp,
                    Stretch = Stretch.Uniform,
                    MaxWidth = imgWidth,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 4)
                };
            }

            return null;
        }

        private static async Task<Image> PngToImageAsync(byte[] png, double width)
        {
            var bmp = new BitmapImage();
            using (var stream = new InMemoryRandomAccessStream())
            {
                await stream.WriteAsync(png.AsBuffer());
                stream.Seek(0);
                await bmp.SetSourceAsync(stream);
            }

            return new Image
            {
                Source = bmp,
                Width = width > 0 ? width : 120,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 4)
            };
        }
    }

    /// <summary>
    /// View-model for one printer row on the Printers page. Wraps a
    /// <see cref="PostBridge.Domain.Entities.PrinterInfo"/> from either the
    /// installed Windows print queues or the raw USB enumeration.
    /// </summary>
    public class UsbDeviceVm : INotifyPropertyChanged
    {
        private static readonly Microsoft.Windows.ApplicationModel.Resources.ResourceLoader Res = new();

        public PostBridge.Domain.Entities.PrinterInfo Info { get; }

        public UsbDeviceVm(PostBridge.Domain.Entities.PrinterInfo info) => Info = info;

        public string Name => Info.Name;

        /// <summary>True only for raw USB devices we can rebind the driver on.</summary>
        private bool IsUsb =>
            Info.ConnectionType == PostBridge.Domain.Enums.ConnectionType.Usb && Info.VendorId > 0;

        public string HardwareId => IsUsb
            ? "USB\\" + (string.IsNullOrEmpty(Info.HardwareId) ? Info.ConnectionTarget : Info.HardwareId)
            : Info.Id;

        public string ModeText
        {
            get
            {
                if (Info.ConnectionType == PostBridge.Domain.Enums.ConnectionType.System)
                    return Res.GetString("PrinterModeInstalled");
                return Info.DriverMode switch
                {
                    PostBridge.Domain.Enums.DriverMode.WebUsb => Res.GetString("PrinterModeWebUsb"),
                    PostBridge.Domain.Enums.DriverMode.Native => Res.GetString("PrinterModeNative"),
                    _ => Res.GetString("PrinterModeUnknown"),
                };
            }
        }

        public Microsoft.UI.Xaml.Media.Brush ModeBrush
        {
            get
            {
                Windows.UI.Color c;
                if (Info.ConnectionType == PostBridge.Domain.Enums.ConnectionType.System)
                    c = Windows.UI.Color.FromArgb(255, 0x25, 0x63, 0xEB);
                else
                    c = Info.DriverMode switch
                    {
                        PostBridge.Domain.Enums.DriverMode.WebUsb => Windows.UI.Color.FromArgb(255, 0xDB, 0x27, 0x77),
                        PostBridge.Domain.Enums.DriverMode.Native => Windows.UI.Color.FromArgb(255, 0x16, 0xA3, 0x4A),
                        _ => Windows.UI.Color.FromArgb(255, 0x71, 0x71, 0x7A),
                    };
                return new Microsoft.UI.Xaml.Media.SolidColorBrush(c);
            }
        }

        // Driver swap only applies to raw USB devices with a known VID/PID.
        public Visibility CanInstallVisibility =>
            IsUsb && Info.DriverMode != PostBridge.Domain.Enums.DriverMode.WebUsb
                ? Visibility.Visible : Visibility.Collapsed;

        public Visibility CanRestoreVisibility =>
            Info.DriverMode == PostBridge.Domain.Enums.DriverMode.WebUsb ? Visibility.Visible : Visibility.Collapsed;

        private string _recommendationText = string.Empty;
        public string RecommendationText
        {
            get => _recommendationText;
            set
            {
                if (_recommendationText != value)
                {
                    _recommendationText = value;
                    OnPropertyChanged(nameof(RecommendationText));
                    OnPropertyChanged(nameof(HasRecommendation));
                }
            }
        }

        public Visibility HasRecommendation =>
            string.IsNullOrEmpty(_recommendationText) ? Visibility.Collapsed : Visibility.Visible;

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    /// <summary>Maps a <see cref="PostBridge.Domain.Enums.PrintJobStatus"/> to a localized label.</summary>
    public class QueueStatusTextConverter : Microsoft.UI.Xaml.Data.IValueConverter
    {
        private static readonly Microsoft.Windows.ApplicationModel.Resources.ResourceLoader Res = new();

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var key = value switch
            {
                PostBridge.Domain.Enums.PrintJobStatus.Queued => "QueueStatusQueued",
                PostBridge.Domain.Enums.PrintJobStatus.Printing => "QueueStatusPrinting",
                PostBridge.Domain.Enums.PrintJobStatus.Completed => "QueueStatusCompleted",
                PostBridge.Domain.Enums.PrintJobStatus.Failed => "QueueStatusFailed",
                PostBridge.Domain.Enums.PrintJobStatus.Cancelled => "QueueStatusCancelled",
                _ => null,
            };
            return key != null ? Res.GetString(key) : value?.ToString() ?? string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
    }

    public class BoolToFontWeightConverter : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
            => (value is bool b && b) ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
    }

    public class StringToTextAlignmentConverter : Microsoft.UI.Xaml.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value is string s)
            {
                return s switch
                {
                    "Center" => Microsoft.UI.Xaml.TextAlignment.Center,
                    "Right" => Microsoft.UI.Xaml.TextAlignment.Right,
                    _ => Microsoft.UI.Xaml.TextAlignment.Left
                };
            }
            return Microsoft.UI.Xaml.TextAlignment.Left;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
    }
}
