# 19 – Implementation Roadmap

## Phases
1. **Phase 1–3 (Audit & Reverse Engineering)**: Completed.
2. **Phase 4 (Architecture & Packages)**: Add `.NET 4.6.2`-compatible NuGet packages (`System.Data.SQLite.Core`, `Newtonsoft.Json`, `SharpCompress`), configure folder structure and `app.manifest` (for OS compatibility & optional elevation).
3. **Phase 5 (Core Engine)**: Implement `OsDetectionService`, `HardwareDetectionService` (SetupAPI + CM32 + WMI), `DriverIndexService` (`db.sqlite`), `InfParserService`, `DriverMatchingService`.
4. **Phase 6 (Security Engine)**: Implement `SecurityValidationService` (`WinVerifyTrust`, catalog membership/hash checks, SHA-256, publisher/OS/arch validation).
5. **Phase 7 (WPF UI)**: Implement XAML ResourceDictionaries, `MainWindow` navigation shell, and all 13 Designer-editable Views + ViewModels.
6. **Phase 8 (Installation Engine)**: Implement individual and sequential bulk driver installation via `pnputil.exe` / SetupAPI with explicit confirmation dialogs and reboot reporting.
7. **Phase 9 (Software Manager)**: Implement `programs\` discovery, PE/Authenticode inspection, allowlisted silent switches, and explicit consent UI.
8. **Phase 10–11 (Online Discovery, Downloads, Repository Updates & Backup)**: Implement `OnlineDiscoveryService`, `DownloadManagerService`, `RepositoryUpdateService`, and `DriverBackupService`.
9. **Phase 12 (Testing & Optimization)**: Add `NextDriverFinder.Tests` unit/integration tests, verify MSBuild Release/Debug builds, and run automated tests.
