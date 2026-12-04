using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;
using NextDriverFinder.Services;
using NextDriverFinder.Views;

namespace NextDriverFinder.ViewModels
{
    public class MainViewModel : ObservableObject
    {
        private readonly OsDetectionService _osService = new OsDetectionService();
        private readonly HardwareDetectionService _hardwareService = new HardwareDetectionService();
        private readonly DriverIndexService _indexService = new DriverIndexService();
        private readonly DriverMatchingService _matchingService;
        private readonly ArchiveService _archiveService = new ArchiveService();
        private readonly InfParserService _infParser = new InfParserService();
        private readonly SecurityValidationService _securityService = new SecurityValidationService();
        private readonly DriverInstallationService _installService;
        private readonly SoftwareManagerService _softwareService;
        private readonly OnlineDiscoveryService _onlineService = new OnlineDiscoveryService();
        private readonly DownloadManagerService _downloadService = new DownloadManagerService();
        private readonly RepositoryUpdateService _repoUpdateService;
        private readonly DriverBackupService _backupService = new DriverBackupService();
        private readonly SettingsService _settingsService = new SettingsService();

        private CancellationTokenSource _scanCts;
        private CancellationTokenSource _installCts;
        private CancellationTokenSource _backupCts;

        public MainViewModel()
        {
            _matchingService = new DriverMatchingService(_indexService);
            _installService = new DriverInstallationService(_archiveService, _infParser, _securityService);
            _softwareService = new SoftwareManagerService(_indexService, _securityService);
            _repoUpdateService = new RepositoryUpdateService(_archiveService, _infParser, _securityService);

            NavigationSections = new ObservableCollection<string>
            {
                "Dashboard",
                "Hardware Scan",
                "Driver Manager",
                "Driver Installation",
                "Software Manager",
                "Online Driver Center",
                "Download Manager",
                "Driver Repository",
                "Driver Backup & Restore",
                "Security Center",
                "Installation History",
                "Settings",
                "About"
            };

            DevicesView = CollectionViewSource.GetDefaultView(Devices);
            DevicesView.Filter = FilterDevice;

            SoftwareView = CollectionViewSource.GetDefaultView(SoftwarePackages);
            SoftwareView.Filter = FilterSoftware;

            LoggingService.Instance.EntryAdded += entry =>
            {
                Application.Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    Logs.Insert(0, entry);
                    while (Logs.Count > 300) Logs.RemoveAt(Logs.Count - 1);
                }));
            };

            ScanCommand = new AsyncRelayCommand(_ => ScanAllAsync());
            CancelOperationCommand = new RelayCommand(_ => CancelCurrentOperation(), _ => IsBusy);
            InstallSingleDriverCommand = new AsyncRelayCommand(_ => InstallSingleDriverAsync(), _ => SelectedDevice?.RecommendedDriver != null && !IsBusy);
            InstallSelectedDriversCommand = new AsyncRelayCommand(_ => InstallSelectedDriversAsync(), _ => Devices.Any(d => d.IsSelectedForInstall && d.RecommendedDriver != null) && !IsBusy);
            RetryFailedDriversCommand = new AsyncRelayCommand(_ => RetryFailedDriversAsync(), _ => FailedDrivers.Count > 0 && !IsBusy);
            SelectAllActionableDriversCommand = new RelayCommand(_ => SelectAllActionableDrivers(), _ => Devices.Any(d => d.RecommendedDriver != null && d.Status != DeviceDriverStatus.UpToDate));
            ClearDriverSelectionCommand = new RelayCommand(_ => ClearDriverSelection(), _ => Devices.Any(d => d.IsSelectedForInstall));
            ScanSoftwareCommand = new AsyncRelayCommand(_ => LoadSoftwareAsync(), _ => !IsBusy);
            RebuildSoftwareDbCommand = new AsyncRelayCommand(_ => RebuildSoftwareDbAsync(), _ => !IsBusy);
            AddSoftwareCommand = new AsyncRelayCommand(_ => AddSoftwareAsync(), _ => !IsBusy);
            EditSoftwareCommand = new AsyncRelayCommand(_ => EditSoftwareAsync(), _ => SelectedSoftware != null && !IsBusy);
            InstallSelectedSoftwareCommand = new AsyncRelayCommand(_ => InstallSelectedSoftwareAsync(), _ => SoftwarePackages.Any(s => s.IsSelected) && !IsBusy);
            SearchOnlineCommand = new AsyncRelayCommand(_ => SearchOnlineAsync(), _ => SelectedDevice != null && !IsBusy);
            OpenOnlineUrlCommand = new RelayCommand(p => OpenUrl(p as OnlineDriverResult));
            QueueDownloadCommand = new AsyncRelayCommand(p => QueueAndDownloadAsync(p as OnlineDriverResult));
            PauseDownloadCommand = new RelayCommand(p => PauseDownload(p as DownloadItem));
            ResumeDownloadCommand = new AsyncRelayCommand(p => ResumeOrRetryDownloadAsync(p as DownloadItem, resume: true));
            CancelDownloadCommand = new RelayCommand(p => CancelDownload(p as DownloadItem));
            CreateBackupCommand = new AsyncRelayCommand(_ => CreateBackupAsync(), _ => !IsBusy);
            AbortBackupCommand = new RelayCommand(_ => AbortBackup(), _ => IsBusy);
            RestoreBackupCommand = new AsyncRelayCommand(_ => RestoreSelectedBackupAsync(), _ => SelectedBackup != null && !IsBusy);
            DeleteBackupCommand = new RelayCommand(_ => DeleteSelectedBackup(), _ => SelectedBackup != null && !IsBusy);
            RefreshRepoCommand = new AsyncRelayCommand(_ => RefreshRepositoryAsync());
            ImportDriverPackageCommand = new AsyncRelayCommand(_ => ImportDriverPackageAsync(), _ => !IsBusy);
            SaveSettingsCommand = new RelayCommand(_ => SaveSettings());
            BrowseFolderCommand = new RelayCommand(p => BrowseFolder(p as string));
            ExportDiagnosticsCommand = new RelayCommand(_ => ExportDiagnostics());

            SelectedSection = "Dashboard";
            _ = InitializeAsync();
        }

        public ObservableCollection<string> NavigationSections { get; }
        public ObservableCollection<DeviceInfo> Devices { get; } = new ObservableCollection<DeviceInfo>();
        public ICollectionView DevicesView { get; }
        public ObservableCollection<SoftwarePackage> SoftwarePackages { get; } = new ObservableCollection<SoftwarePackage>();
        public ICollectionView SoftwareView { get; }
        public ObservableCollection<OnlineDriverResult> OnlineResults { get; } = new ObservableCollection<OnlineDriverResult>();
        public ObservableCollection<DownloadItem> Downloads { get; } = new ObservableCollection<DownloadItem>();
        public ObservableCollection<BackupPackageInfo> Backups { get; } = new ObservableCollection<BackupPackageInfo>();
        public ObservableCollection<InstallationRecord> InstallationHistory { get; } = new ObservableCollection<InstallationRecord>();
        public ObservableCollection<LogEntry> Logs { get; } = new ObservableCollection<LogEntry>();
        public List<DeviceInfo> FailedDrivers { get; } = new List<DeviceInfo>();
        public int FailedDriversCount => FailedDrivers.Count;
        public bool HasFailedDrivers => FailedDrivers.Count > 0;

        public List<string> CategoryFilters { get; } = new List<string>
        {
            "All Categories", "Audio", "Bluetooth", "Chipset", "Display", "Network", "USB", "Storage", "System devices", "Other devices"
        };

        public List<string> StatusFilters { get; } = new List<string>
        {
            "All Statuses", "Missing / Error", "Outdated", "Actionable (Missing + Outdated)", "Up To Date", "No Offline Match"
        };

        private string _selectedSection;
        public string SelectedSection
        {
            get => _selectedSection;
            set => SetProperty(ref _selectedSection, value);
        }

        private OsEnvironmentInfo _osInfo;
        public OsEnvironmentInfo OsInfo
        {
            get => _osInfo;
            set
            {
                if (SetProperty(ref _osInfo, value))
                    SoftwareView?.Refresh();
            }
        }

        private RepositoryHealthInfo _repoHealth;
        public RepositoryHealthInfo RepoHealth
        {
            get => _repoHealth;
            set => SetProperty(ref _repoHealth, value);
        }

        private AppSettings _settings = new AppSettings();
        public AppSettings Settings
        {
            get => _settings;
            set
            {
                if (SetProperty(ref _settings, value))
                    OnPropertyChanged(nameof(AllowedSoftwareArgsText));
            }
        }

        public string AllowedSoftwareArgsText
        {
            get => Settings?.AllowedSoftwareArgs != null ? string.Join(" ", Settings.AllowedSoftwareArgs) : string.Empty;
            set
            {
                if (Settings == null) return;
                Settings.AllowedSoftwareArgs = (value ?? string.Empty)
                    .Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                OnPropertyChanged();
            }
        }

        private DeviceInfo _selectedDevice;
        public DeviceInfo SelectedDevice
        {
            get => _selectedDevice;
            set => SetProperty(ref _selectedDevice, value);
        }

        private SoftwarePackage _selectedSoftware;
        public SoftwarePackage SelectedSoftware
        {
            get => _selectedSoftware;
            set => SetProperty(ref _selectedSoftware, value);
        }

        private bool _showCompatibleSoftwareOnly = true;
        public bool ShowCompatibleSoftwareOnly
        {
            get => _showCompatibleSoftwareOnly;
            set { if (SetProperty(ref _showCompatibleSoftwareOnly, value)) SoftwareView.Refresh(); }
        }

        private BackupPackageInfo _selectedBackup;
        public BackupPackageInfo SelectedBackup
        {
            get => _selectedBackup;
            set => SetProperty(ref _selectedBackup, value);
        }

        private string _searchQuery = string.Empty;
        public string SearchQuery
        {
            get => _searchQuery;
            set { if (SetProperty(ref _searchQuery, value)) DevicesView.Refresh(); }
        }

        private string _selectedCategoryFilter = "All Categories";
        public string SelectedCategoryFilter
        {
            get => _selectedCategoryFilter;
            set { if (SetProperty(ref _selectedCategoryFilter, value)) DevicesView.Refresh(); }
        }

        private string _selectedStatusFilter = "All Statuses";
        public string SelectedStatusFilter
        {
            get => _selectedStatusFilter;
            set { if (SetProperty(ref _selectedStatusFilter, value)) DevicesView.Refresh(); }
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (SetProperty(ref _isBusy, value))
                    CommandManager.InvalidateRequerySuggested();
            }
        }

        private string _statusMessage = "Ready.";
        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        // Dashboard Counters
        public int TotalDevicesCount => Devices.Count;
        public int InstalledDriversCount => Devices.Count(d => d.Status == DeviceDriverStatus.UpToDate);
        public int MissingDriversCount => Devices.Count(d => d.Status == DeviceDriverStatus.MissingDriver || d.Status == DeviceDriverStatus.DriverError || d.Status == DeviceDriverStatus.NoCompatibleDriver);
        public int OutdatedDriversCount => Devices.Count(d => d.Status == DeviceDriverStatus.OutdatedDriver);
        public int AvailableOfflineDriversCount => Devices.Count(d => d.RecommendedDriver != null && d.Status != DeviceDriverStatus.UpToDate);
        public int PendingInstallCount => Devices.Count(d => d.IsSelectedForInstall);
        public int SoftwareCount => SoftwarePackages.Count;

        public ICommand ScanCommand { get; }
        public ICommand CancelOperationCommand { get; }
        public ICommand InstallSingleDriverCommand { get; }
        public ICommand InstallSelectedDriversCommand { get; }
        public ICommand RetryFailedDriversCommand { get; }
        public ICommand SelectAllActionableDriversCommand { get; }
        public ICommand ClearDriverSelectionCommand { get; }
        public ICommand ScanSoftwareCommand { get; }
        public ICommand RebuildSoftwareDbCommand { get; }
        public ICommand AddSoftwareCommand { get; }
        public ICommand EditSoftwareCommand { get; }
        public ICommand InstallSelectedSoftwareCommand { get; }
        public ICommand SearchOnlineCommand { get; }
        public ICommand OpenOnlineUrlCommand { get; }
        public ICommand QueueDownloadCommand { get; }
        public ICommand PauseDownloadCommand { get; }
        public ICommand ResumeDownloadCommand { get; }
        public ICommand CancelDownloadCommand { get; }
        public ICommand CreateBackupCommand { get; }
        public ICommand AbortBackupCommand { get; }
        public ICommand RestoreBackupCommand { get; }
        public ICommand DeleteBackupCommand { get; }
        public ICommand RefreshRepoCommand { get; }
        public ICommand ImportDriverPackageCommand { get; }
        public ICommand SaveSettingsCommand { get; }
        public ICommand BrowseFolderCommand { get; }
        public ICommand ExportDiagnosticsCommand { get; }

        private async Task InitializeAsync()
        {
            try
            {
                Settings = _settingsService.Load();
                OsInfo = await Task.Run(() => _osService.Detect());
                await RefreshRepositoryAsync();
                RefreshBackups();
                await LoadSoftwareAsync();
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Error("Startup", "Initialization failed", ex);
                StatusMessage = $"Initialization warning: {ex.Message}";
            }
        }

        private async Task RefreshRepositoryAsync()
        {
            RepoHealth = await _indexService.InspectRepositoryAsync(Settings.RepositoryRoot);
        }

        private async Task ImportDriverPackageAsync()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Downloaded Driver Archive to Validate & Import",
                Filter = "Driver Archives (*.zip;*.7z;*.cab)|*.zip;*.7z;*.cab|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            IsBusy = true;
            StatusMessage = $"Validating and importing '{Path.GetFileName(dlg.FileName)}'...";
            try
            {
                var res = await _repoUpdateService.IngestDownloadedPackageAsync(dlg.FileName, Settings, OsInfo);
                await RefreshRepositoryAsync();
                StatusMessage = res.Summary;
                MessageBox.Show(
                    res.Summary,
                    res.Accepted ? "Driver Package Imported" : "Package Quarantined",
                    MessageBoxButton.OK,
                    res.Accepted ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Import failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void RefreshBackups()
        {
            Backups.Clear();
            foreach (var b in _backupService.ListBackups(Settings.BackupDirectory))
                Backups.Add(b);
        }

        private async Task ScanAllAsync()
        {
            _scanCts?.Cancel();
            _scanCts = new CancellationTokenSource();
            IsBusy = true;
            StatusMessage = "Scanning Windows hardware via SetupAPI...";

            try
            {
                var scanned = await _hardwareService.ScanHardwareAsync(_scanCts.Token);
                StatusMessage = $"Detected {scanned.Count} devices. Matching against offline DriverPack index...";
                await _matchingService.MatchDevicesAsync(scanned, OsInfo, Settings.RepositoryRoot, _scanCts.Token);

                Devices.Clear();
                foreach (var d in scanned.OrderBy(x => x.Category).ThenBy(x => x.Name))
                {
                    d.PropertyChanged += (s, e) =>
                    {
                        if (e.PropertyName == nameof(DeviceInfo.IsSelectedForInstall))
                        {
                            OnPropertyChanged(nameof(PendingInstallCount));
                            CommandManager.InvalidateRequerySuggested();
                        }
                    };
                    Devices.Add(d);
                }

                RaiseDashboardCounters();
                DevicesView.Refresh();
                StatusMessage = $"Scan complete: {TotalDevicesCount} devices, {MissingDriversCount} missing/error, {OutdatedDriversCount} outdated.";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Hardware scan cancelled.";
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Error("Scan", "Scan failed", ex);
                StatusMessage = $"Scan error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task InstallSingleDriverAsync()
        {
            if (SelectedDevice?.RecommendedDriver == null) return;
            var drv = SelectedDevice.RecommendedDriver;

            var sb = new StringBuilder();
            sb.AppendLine($"Device:      {SelectedDevice.Name}");
            sb.AppendLine($"Hardware ID: {SelectedDevice.PrimaryHardwareId}");
            sb.AppendLine($"Driver Pack: {drv.Pack}");
            sb.AppendLine($"Directory:   {drv.Directory}");
            sb.AppendLine($"INF File:    {drv.InfFileName}");
            sb.AppendLine($"Version:     {drv.Version} ({drv.DateDisplay})");
            sb.AppendLine($"Match Info:  {drv.MatchExplanation}");
            sb.AppendLine();
            sb.AppendLine("Security: Package will be extracted safely and verified via WinVerifyTrust & catalog hash before PnPUtil installation.");

            var dlg = new ConfirmationDialog(
                "Confirm Driver Installation",
                "Review the driver details below. Installation will only proceed with your explicit confirmation.",
                sb.ToString(),
                "Install Driver");

            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true) return;

            _installCts = new CancellationTokenSource();
            IsBusy = true;
            StatusMessage = $"Validating and installing {drv.InfFileName} for {SelectedDevice.Name}...";

            try
            {
                var rec = await _installService.PrepareAndInstallDriverAsync(SelectedDevice, drv, OsInfo, Settings.BlockUnsignedDrivers, _installCts.Token);
                InstallationHistory.Insert(0, rec);
                if (rec.Success)
                {
                    SelectedDevice.Status = DeviceDriverStatus.UpToDate;
                    SelectedDevice.IsSelectedForInstall = false;
                    RaiseDashboardCounters();
                    DevicesView.Refresh();
                }
                StatusMessage = rec.Success
                    ? (rec.RebootRequired ? $"Installed {SelectedDevice.Name}. Reboot required to complete." : $"Installed {SelectedDevice.Name} successfully.")
                    : $"Failed: {rec.OutputSummary}";

                if (rec.RebootRequired)
                    MessageBox.Show($"Driver for '{SelectedDevice.Name}' was installed, but a Windows restart is required to complete setup. Windows will NOT restart automatically.", "Reboot Required", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void SelectAllActionableDrivers()
        {
            foreach (var d in Devices)
            {
                if (d.RecommendedDriver != null && d.Status != DeviceDriverStatus.UpToDate)
                    d.IsSelectedForInstall = true;
            }
            OnPropertyChanged(nameof(PendingInstallCount));
            CommandManager.InvalidateRequerySuggested();
        }

        private void ClearDriverSelection()
        {
            foreach (var d in Devices)
                d.IsSelectedForInstall = false;
            OnPropertyChanged(nameof(PendingInstallCount));
            CommandManager.InvalidateRequerySuggested();
        }

        private async Task InstallSelectedDriversAsync()
        {
            var selected = Devices.Where(d => d.IsSelectedForInstall && d.RecommendedDriver != null).ToList();
            if (selected.Count == 0) return;

            await ExecuteBulkDriverInstallAsync(selected, "Confirm Bulk Driver Installation", $"Install {selected.Count} Drivers");
        }

        private async Task RetryFailedDriversAsync()
        {
            if (FailedDrivers.Count == 0) return;
            var toRetry = FailedDrivers.Where(d => d.RecommendedDriver != null).ToList();
            if (toRetry.Count == 0) return;

            await ExecuteBulkDriverInstallAsync(toRetry, "Confirm Retry Failed Drivers", $"Retry {toRetry.Count} Failed Driver(s)");
        }

        private async Task ExecuteBulkDriverInstallAsync(List<DeviceInfo> targets, string dialogTitle, string confirmLabel)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Selected Drivers ({targets.Count}):");
            sb.AppendLine(new string('-', 55));
            foreach (var d in targets)
            {
                sb.AppendLine($"• {d.Name}");
                sb.AppendLine($"  HWID: {d.PrimaryHardwareId}");
                sb.AppendLine($"  Pack: {d.RecommendedDriver.Pack} | Ver: {d.RecommendedDriver.Version} | INF: {d.RecommendedDriver.InfFileName}");
            }

            var dlg = new ConfirmationDialog(
                dialogTitle,
                "Each package will be individually extracted, verified with WinVerifyTrust/catalog checks, and installed via PnPUtil.",
                sb.ToString(),
                confirmLabel);

            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true) return;

            _installCts = new CancellationTokenSource();
            IsBusy = true;
            int succeeded = 0, failed = 0;
            bool anyReboot = false;
            var newlyFailed = new List<DeviceInfo>();
            var reportLines = new StringBuilder();

            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (_installCts.IsCancellationRequested) break;
                    var dev = targets[i];
                    StatusMessage = $"Installing ({i + 1}/{targets.Count}): {dev.Name}...";
                    var rec = await _installService.PrepareAndInstallDriverAsync(dev, dev.RecommendedDriver, OsInfo, Settings.BlockUnsignedDrivers, _installCts.Token);
                    InstallationHistory.Insert(0, rec);
                    if (rec.Success)
                    {
                        succeeded++;
                        dev.Status = DeviceDriverStatus.UpToDate;
                        dev.IsSelectedForInstall = false;
                        reportLines.AppendLine($"[OK] {dev.Name} (Exit {rec.ExitCode})");
                    }
                    else
                    {
                        failed++;
                        newlyFailed.Add(dev);
                        reportLines.AppendLine($"[FAILED] {dev.Name}: {rec.OutputSummary}");
                    }
                    if (rec.RebootRequired) anyReboot = true;
                }

                FailedDrivers.Clear();
                FailedDrivers.AddRange(newlyFailed);
                OnPropertyChanged(nameof(FailedDriversCount));
                OnPropertyChanged(nameof(HasFailedDrivers));

                RaiseDashboardCounters();
                DevicesView.Refresh();
                string summary = $"Bulk installation finished: {succeeded} succeeded, {failed} failed." + (anyReboot ? " Reboot required." : "");
                StatusMessage = summary;

                MessageBox.Show(
                    $"{summary}\n\n{reportLines}",
                    "Bulk Installation Summary Report",
                    MessageBoxButton.OK,
                    failed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task LoadSoftwareAsync()
        {
            if (IsBusy) return;
            IsBusy = true;
            StatusMessage = "Loading software catalog from index\\software.sqlite...";
            try
            {
                var list = await _softwareService.DiscoverPackagesAsync(Settings.RepositoryRoot);
                SoftwarePackages.Clear();
                foreach (var p in list) SoftwarePackages.Add(p);
                SoftwareView.Refresh();
                OnPropertyChanged(nameof(SoftwareCount));
                StatusMessage = $"Loaded {list.Count} software package(s) from index\\software.sqlite.";
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Error("Software", "Failed to load software packages", ex);
                StatusMessage = $"Software load error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task RebuildSoftwareDbAsync()
        {
            IsBusy = true;
            StatusMessage = "Rebuilding index\\software.sqlite from programs directory...";
            try
            {
                var list = await _softwareService.RebuildDatabaseAsync(Settings.RepositoryRoot);
                SoftwarePackages.Clear();
                foreach (var p in list) SoftwarePackages.Add(p);
                OnPropertyChanged(nameof(SoftwareCount));
                StatusMessage = $"Rebuilt software.sqlite with {list.Count} program(s).";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task AddSoftwareAsync()
        {
            var dlg = new AddSoftwareDialog(Settings.RepositoryRoot, _softwareService.IndexService);
            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true || dlg.ResultPackage == null) return;

            try
            {
                _softwareService.IndexService.AddOrUpdateProgram(Settings.RepositoryRoot, dlg.ResultPackage);
                await LoadSoftwareAsync();
                StatusMessage = $"Added '{dlg.ResultPackage.Name}' to index\\software.sqlite.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Add Program Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async Task EditSoftwareAsync()
        {
            if (SelectedSoftware == null) return;
            var dlg = new AddSoftwareDialog(Settings.RepositoryRoot, _softwareService.IndexService, SelectedSoftware);
            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true || dlg.ResultPackage == null) return;

            try
            {
                _softwareService.IndexService.AddOrUpdateProgram(Settings.RepositoryRoot, dlg.ResultPackage);
                await LoadSoftwareAsync();
                StatusMessage = $"Updated '{dlg.ResultPackage.Name}' in index\\software.sqlite.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Edit Program Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private bool FilterSoftware(object obj)
        {
            if (!(obj is SoftwarePackage pkg)) return false;
            if (ShowCompatibleSoftwareOnly && !pkg.IsCompatibleWithOs(OsInfo))
                return false;
            return true;
        }

        private async Task InstallSelectedSoftwareAsync()
        {
            var selected = SoftwarePackages.Where(s => s.IsSelected).ToList();
            if (selected.Count == 0) return;

            var sb = new StringBuilder();
            foreach (var s in selected)
            {
                sb.AppendLine($"• {s.Name} ({s.Version})");
                sb.AppendLine($"  Publisher: {s.Publisher}");
                sb.AppendLine($"  Path:      {s.PackagePath}");
                sb.AppendLine($"  Signature: {s.SignatureDisplay}");
                sb.AppendLine($"  Args:      {(string.IsNullOrEmpty(s.ProposedArgs) ? "(Interactive)" : s.ProposedArgs)}");
                sb.AppendLine();
            }

            var dlg = new ConfirmationDialog(
                "Confirm Software Installation",
                "Software packages are NEVER executed automatically. Review the publisher, signature, and arguments below:",
                sb.ToString(),
                $"Install {selected.Count} Package(s)");

            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true) return;

            _installCts = new CancellationTokenSource();
            IsBusy = true;
            try
            {
                foreach (var pkg in selected)
                {
                    if (_installCts.IsCancellationRequested) break;
                    StatusMessage = $"Installing software: {pkg.Name}...";
                    var rec = await _softwareService.InstallSoftwareAsync(pkg, Settings.AllowedSoftwareArgs, _installCts.Token);
                    InstallationHistory.Insert(0, rec);
                }
                StatusMessage = "Software installation batch complete.";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task SearchOnlineAsync()
        {
            if (SelectedDevice == null) return;
            IsBusy = true;
            StatusMessage = $"Searching online sources for {SelectedDevice.Name} ({SelectedDevice.PrimaryHardwareId})...";
            try
            {
                var results = await _onlineService.DiscoverAsync(SelectedDevice, OsInfo);
                OnlineResults.Clear();
                foreach (var r in results) OnlineResults.Add(r);
                SelectedSection = "Online Driver Center";
                StatusMessage = $"Online search returned {results.Count} result(s).";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void OpenUrl(OnlineDriverResult result)
        {
            if (result == null || string.IsNullOrWhiteSpace(result.DownloadUrl)) return;
            try { Process.Start(new ProcessStartInfo(result.DownloadUrl) { UseShellExecute = true }); }
            catch (Exception ex) { StatusMessage = $"Could not open URL: {ex.Message}"; }
        }

        private async Task QueueAndDownloadAsync(OnlineDriverResult result)
        {
            if (result == null) return;
            if (!result.IsDirectDownload)
            {
                OpenUrl(result);
                return;
            }

            var item = new DownloadItem
            {
                PackageName = result.PackageName,
                Source = result.Source,
                Url = result.DownloadUrl,
                DestinationPath = Path.Combine(Settings.DownloadDirectory, Path.GetFileName(new Uri(result.DownloadUrl).LocalPath)),
                Status = DownloadStatus.Queued
            };
            Downloads.Insert(0, item);
            SelectedSection = "Download Manager";
            await ExecuteDownloadAsync(item, resume: false);
        }

        private void PauseDownload(DownloadItem item)
        {
            if (item == null || item.Status != DownloadStatus.Downloading) return;
            item.PauseRequested = true;
            item.CancellationSource?.Cancel();
        }

        private void CancelDownload(DownloadItem item)
        {
            if (item == null) return;
            item.PauseRequested = false;
            item.CancellationSource?.Cancel();
        }

        private async Task ResumeOrRetryDownloadAsync(DownloadItem item, bool resume)
        {
            if (item == null || item.Status == DownloadStatus.Downloading) return;
            await ExecuteDownloadAsync(item, resume);
        }

        private async Task ExecuteDownloadAsync(DownloadItem item, bool resume)
        {
            item.PauseRequested = false;
            item.CancellationSource = new CancellationTokenSource();
            await _downloadService.DownloadAsync(item, null, resume, item.CancellationSource.Token);

            if (item.Status == DownloadStatus.Cancelled && item.PauseRequested)
            {
                item.Status = DownloadStatus.Paused;
                item.ErrorMessage = "Paused by user.";
            }
            else if (item.Status == DownloadStatus.Completed)
            {
                var ingest = await _repoUpdateService.IngestDownloadedPackageAsync(item.DestinationPath, Settings, OsInfo);
                StatusMessage = ingest.Summary;
            }
        }

        private async Task CreateBackupAsync()
        {
            _backupCts?.Cancel();
            _backupCts = new CancellationTokenSource();
            IsBusy = true;
            StatusMessage = "Creating driver backup...";
            try
            {
                var info = await _backupService.CreateBackupAsync(Settings.BackupDirectory, OsInfo, _backupCts.Token);
                RefreshBackups();
                StatusMessage = $"Backup created: {info.BackupName} ({info.DriverCount} drivers).";
            }
            catch (OperationCanceledException)
            {
                RefreshBackups();
                StatusMessage = "Driver backup aborted by user.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Backup failed: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void AbortBackup()
        {
            _backupCts?.Cancel();
            StatusMessage = "Aborting driver backup...";
        }

        private void DeleteSelectedBackup()
        {
            if (SelectedBackup == null) return;
            var dlg = new ConfirmationDialog(
                "Confirm Delete Backup",
                "Are you sure you want to permanently delete this driver backup?",
                $"Backup: {SelectedBackup.BackupName}\nOS: {SelectedBackup.OsVersion}\nDrivers: {SelectedBackup.DriverCount}\nPath: {SelectedBackup.BackupPath}",
                "Delete Backup");
            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true) return;

            try
            {
                var name = SelectedBackup.BackupName;
                _backupService.DeleteBackup(SelectedBackup);
                RefreshBackups();
                StatusMessage = $"Deleted backup '{name}'.";
            }
            catch (Exception ex)
            {
                StatusMessage = $"Delete backup failed: {ex.Message}";
            }
        }

        private async Task RestoreSelectedBackupAsync()
        {
            if (SelectedBackup == null) return;
            var dlg = new ConfirmationDialog(
                "Confirm Driver Backup Restore",
                "This will install drivers from the selected backup using Windows PnPUtil.",
                $"Backup: {SelectedBackup.BackupName}\nPath: {SelectedBackup.BackupPath}\nDrivers: {SelectedBackup.DriverCount}",
                "Restore Backup");
            if (Application.Current?.MainWindow != null) dlg.Owner = Application.Current.MainWindow;
            if (dlg.ShowDialog() != true) return;

            IsBusy = true;
            StatusMessage = $"Restoring drivers from {SelectedBackup.BackupName}...";
            try
            {
                var rec = await _backupService.RestoreBackupAsync(SelectedBackup, OsInfo);
                InstallationHistory.Insert(0, rec);
                StatusMessage = rec.Success ? "Backup restore completed." : $"Restore error: {rec.OutputSummary}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private void SaveSettings()
        {
            _settingsService.Save(Settings);
            _ = RefreshRepositoryAsync();
            StatusMessage = "Settings saved.";
        }

        private void BrowseFolder(string target)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = $"Select {target} Directory";
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

                switch (target)
                {
                    case "Repository": Settings.RepositoryRoot = dlg.SelectedPath; break;
                    case "Backup": Settings.BackupDirectory = dlg.SelectedPath; break;
                    case "Download": Settings.DownloadDirectory = dlg.SelectedPath; break;
                    case "Quarantine": Settings.QuarantineDirectory = dlg.SelectedPath; break;
                }
                OnPropertyChanged(nameof(Settings));
            }
        }

        private void ExportDiagnostics()
        {
            string outPath = Path.Combine(LoggingService.Instance.LogDirectory, $"DiagnosticReport_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            LoggingService.Instance.ExportDiagnosticReport(outPath);
            StatusMessage = $"Diagnostic report exported to {outPath}";
            try { Process.Start("explorer.exe", $"/select,\"{outPath}\""); } catch { }
        }

        private void CancelCurrentOperation()
        {
            _scanCts?.Cancel();
            _installCts?.Cancel();
            _backupCts?.Cancel();
            StatusMessage = "Cancellation requested...";
        }

        private bool FilterDevice(object obj)
        {
            if (!(obj is DeviceInfo d)) return false;

            if (!string.IsNullOrWhiteSpace(SelectedCategoryFilter) && SelectedCategoryFilter != "All Categories")
            {
                if (!string.Equals(d.Category, SelectedCategoryFilter, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            switch (SelectedStatusFilter)
            {
                case "Missing / Error":
                    if (d.Status != DeviceDriverStatus.MissingDriver && d.Status != DeviceDriverStatus.DriverError && d.Status != DeviceDriverStatus.NoCompatibleDriver)
                        return false;
                    break;
                case "Outdated":
                    if (d.Status != DeviceDriverStatus.OutdatedDriver) return false;
                    break;
                case "Actionable (Missing + Outdated)":
                    if (d.Status != DeviceDriverStatus.MissingDriver && d.Status != DeviceDriverStatus.DriverError && d.Status != DeviceDriverStatus.OutdatedDriver)
                        return false;
                    break;
                case "Up To Date":
                    if (d.Status != DeviceDriverStatus.UpToDate) return false;
                    break;
                case "No Offline Match":
                    if (d.Status != DeviceDriverStatus.NoCompatibleDriver) return false;
                    break;
            }

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                string q = SearchQuery.Trim();
                bool match = (d.Name?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                             (d.Manufacturer?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                             (d.PrimaryHardwareId?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) ||
                             (d.InstalledInfName?.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!match) return false;
            }

            return true;
        }

        private void RaiseDashboardCounters()
        {
            OnPropertyChanged(nameof(TotalDevicesCount));
            OnPropertyChanged(nameof(InstalledDriversCount));
            OnPropertyChanged(nameof(MissingDriversCount));
            OnPropertyChanged(nameof(OutdatedDriversCount));
            OnPropertyChanged(nameof(AvailableOfflineDriversCount));
            OnPropertyChanged(nameof(PendingInstallCount));
        }
    }
}
