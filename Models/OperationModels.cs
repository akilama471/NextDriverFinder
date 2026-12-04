using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace NextDriverFinder.Models
{
    public enum DownloadStatus
    {
        Queued,
        Downloading,
        Paused,
        Completed,
        Failed,
        Cancelled,
        Validating,
        Quarantined
    }

    public class DownloadItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string PackageName { get; set; }
        public string Source { get; set; }
        public string Url { get; set; }
        public string DestinationPath { get; set; }

        private long _bytesReceived;
        public long BytesReceived
        {
            get => _bytesReceived;
            set { _bytesReceived = value; OnPropertyChanged(); OnPropertyChanged(nameof(ProgressPercent)); }
        }

        private long _totalBytes;
        public long TotalBytes
        {
            get => _totalBytes;
            set { _totalBytes = value; OnPropertyChanged(); OnPropertyChanged(nameof(ProgressPercent)); }
        }

        public double ProgressPercent => TotalBytes > 0 ? (BytesReceived * 100.0 / TotalBytes) : 0;

        private string _speedText;
        public string SpeedText
        {
            get => _speedText;
            set { _speedText = value; OnPropertyChanged(); }
        }

        private DownloadStatus _status;
        public DownloadStatus Status
        {
            get => _status;
            set { _status = value; OnPropertyChanged(); }
        }

        private string _errorMessage;
        public string ErrorMessage
        {
            get => _errorMessage;
            set { _errorMessage = value; OnPropertyChanged(); }
        }

        public string ExpectedSha256 { get; set; }

        private string _actualSha256;
        public string ActualSha256
        {
            get => _actualSha256;
            set { _actualSha256 = value; OnPropertyChanged(); }
        }

        [Newtonsoft.Json.JsonIgnore]
        public System.Threading.CancellationTokenSource CancellationSource { get; set; }
        [Newtonsoft.Json.JsonIgnore]
        public bool PauseRequested { get; set; }
    }

    public class OnlineDriverResult
    {
        public string Source { get; set; }
        public string PackageName { get; set; }
        public string Provider { get; set; }
        public string Version { get; set; }
        public string SupportedOs { get; set; }
        public string Architecture { get; set; }
        public string DownloadUrl { get; set; }
        public string PublicationDate { get; set; }
        public string SignatureInfo { get; set; }
        public string HardwareId { get; set; }
        public bool IsDirectDownload { get; set; }
    }

    public class InstallationRecord
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string ItemType { get; set; } // Driver / Software / BackupRestore
        public string ItemName { get; set; }
        public string TargetHardwareId { get; set; }
        public string Command { get; set; }
        public int ExitCode { get; set; }
        public bool Success { get; set; }
        public bool RebootRequired { get; set; }
        public string SecurityStatus { get; set; }
        public string OutputSummary { get; set; }
    }

    public class RepositoryHealthInfo
    {
        public string RepositoryRoot { get; set; }
        public bool Exists { get; set; }
        public string DatabasePath { get; set; }
        public bool DatabaseExists { get; set; }
        public long DatabaseSizeBytes { get; set; }
        public int DriverPackArchiveCount { get; set; }
        public string DriversFolderPath { get; set; }
        public string SoftwareFolderPath { get; set; }
        public int SoftwarePackageCount { get; set; }
        public long IndexedDevicesCount { get; set; }
        public long IndexedDriversCount { get; set; }
        public string StatusSummary { get; set; }
    }

    public class BackupPackageInfo
    {
        public string BackupName { get; set; }
        public string BackupPath { get; set; }
        public DateTime CreatedAt { get; set; }
        public string OsVersion { get; set; }
        public int DriverCount { get; set; }
        public long TotalSizeBytes { get; set; }
        public string SizeDisplay => TotalSizeBytes > 0
            ? (TotalSizeBytes >= 1024 * 1024 ? $"{TotalSizeBytes / (1024.0 * 1024.0):F1} MB" : $"{TotalSizeBytes / 1024.0:F0} KB")
            : "-";
    }

    public class AppSettings
    {
        public string RepositoryRoot { get; set; } = @"D:\DriverPack";
        public string BackupDirectory { get; set; } = @"C:\DriverPackBackup";
        public string DownloadDirectory { get; set; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NextDriverFinder", "Downloads");
        public string QuarantineDirectory { get; set; } = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NextDriverFinder", "Quarantine");
        public bool BlockUnsignedDrivers { get; set; } = true;
        public bool RequireExplicitConsent { get; set; } = true;
        public bool EnableOnlineDiscovery { get; set; } = true;
        public string[] AllowedSoftwareArgs { get; set; } = new[]
        {
            "/S", "/s", "/SILENT", "/VERYSILENT", "/NORESTART", "/SUPPRESSMSGBOXES",
            "/quiet", "/qn", "/norestart", "-s", "-y", "-gm2", "-fm0"
        };
    }
}
