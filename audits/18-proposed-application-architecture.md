# 18 – Proposed Application Architecture

## Purpose
Define the modular C# (.NET Framework 4.6.2) WPF MVVM architecture for `NextDriverFinder`.

## Project & Folder Structure
Keeping `NextDriverFinder.slnx` and `NextDriverFinder.csproj` (with an optional `NextDriverFinder.Tests` project for automated unit/integration tests):
- `Models/` – `DeviceInfo`, `DriverCandidate`, `DriverMatchResult`, `SoftwarePackage`, `OsEnvironmentInfo`, `SecurityValidationResult`, `DownloadItem`, `InstallationRecord`, `RepositoryHealthInfo`, `BackupPackageInfo`
- `Infrastructure/` – `NativeMethods` (SetupAPI, CfgMgr32, WinTrust, Ntdll `RtlGetVersion`, Firmware), `LoggingService` (rotating structured logs), `ArchiveService` (safe 7z/zip/cab extraction with path traversal protection), `ProcessRunner`
- `Services/` – `OsDetectionService`, `HardwareDetectionService`, `DriverIndexService` (SQLite adapter for `db.sqlite`), `InfParserService`, `DriverMatchingService`, `SecurityValidationService`, `DriverInstallationService`, `SoftwareManagerService`, `OnlineDiscoveryService`, `DownloadManagerService`, `RepositoryUpdateService`, `DriverBackupService`, `SettingsService`
- `ViewModels/` – `ObservableObject`, `RelayCommand`, `AsyncRelayCommand`, `MainViewModel`, and dedicated ViewModels for all 13 navigation sections
- `Views/` – XAML `UserControl` views for all 13 sections, 100% Visual Studio WPF Designer compatible
- `Controls/` & `Themes/` & `Converters/` – Modern dark/slate WPF styles, status badges, confirmation dialogs

## Key NuGet Dependencies (.NET Framework 4.6.2 & Win7 SP1 Compatible)
- `System.Data.SQLite.Core` (or `Stub.System.Data.SQLite.Core.NetFramework`) for native fast parameterized SQLite access to `db.sqlite`.
- `SharpCompress` (version compatible with .NET 4.6.2) or `7z` CLI wrapper with path-traversal sanitization for `.7z` extraction.
- `Newtonsoft.Json` for structured logs, settings, and JSON columns (`allow`, `disallow`, `resources`, `dependencies`).
