# NextDriverFinder

**Native C# WPF (.NET Framework 4.6.2) Offline & Online Driver and Software Manager**

NextDriverFinder is a native Windows desktop application that re-engineers the DriverPack Solution offline distribution (`17.10.14-26082`) into a modern, high-performance, security-focused C# WPF MVVM application—completely eliminating the legacy HTA/MSHTML host, ActiveX/COM (`WScript.Shell`, `Shell.Application`), `node.exe` subprocesses, and unsigned `devcon.exe` / GUI-automated backup scripts.

---

## Author

- **Name:** Akila Madhushanka
- **GitHub:** [@akilama471](https://github.com/akilama471)

---

## Key Features

### 1. Native Hardware & OS Detection
- **Windows SetupAPI & Configuration Manager (`CfgMgr32`)**: Enumerates present devices, Device Instance IDs, multiple Hardware IDs, Compatible IDs, Class GUIDs, problem codes (`CM_Get_DevNode_Status`), and installed driver metadata (`ProviderName`, `DriverVersion`, `DriverDate`, `InfPath`).
- **Accurate Runtime OS Detection**: Uses `RtlGetVersion` (`ntdll.dll`) and Windows Registry metadata to accurately identify Windows 7 SP1, Windows 8, Windows 8.1, Windows 10 (x86/x64), and Windows 11 (x64), plus CPU, RAM, .NET Framework version, Administrator status, UEFI Secure Boot, and Memory Integrity (HVCI).
- **Device Categorization**: Automatically groups devices into Audio, Bluetooth, Chipset, Display, Network, USB, Storage, System devices, and Other devices, while flagging virtual/software and intentionally disabled devices.

### 2. Direct Offline DriverPack Index Integration
- **In-Process SQLite Queries**: Queries `index/db.sqlite` directly using parameterized `System.Data.SQLite` queries (`Devices`, `Usable`, `Sections`, `Drivers`, `Vendors`) without spawning Node.js.
- **Hardware ID Normalization & Two-Pass Matching**: Replicates and extends DriverPack's `DriverSelector` logic:
  1. Exact normalized Hardware ID match (`PCI\VEN_...`, `USB\VID_...`, `ACPI\...`, `*PNP...`)
  2. Failover Vendor/Device Main ID match
  3. Compatible ID fallback
  4. OS (`Usable.system`), build (`Sections.build`), and version/date comparison with confidence scores and match explanations.

### 3. Security Validation Engine
- **Authenticode & Catalog Verification**: Uses Windows `WinVerifyTrust` and `CryptCATAdmin*` APIs to verify `.cat` digital signatures **and** validate that `.inf`, `.sys`, and `.dll` files in the package actually belong to the signed catalog.
- **Path-Traversal-Safe Extraction**: Extracts only the matched driver directory from `.7z` / `.zip` archives using `SharpCompress` with canonical path prefix enforcement.
- **Default Trust Policy**: Blocks unsigned, expired, revoked, untrusted-chain, missing-catalog, or catalog-mismatched packages.

### 4. Driver & Software Installation with Explicit Consent
- **Driver Installation**: Extracts validated packages to an isolated staging directory and installs them using Windows `pnputil.exe` (`/add-driver "<inf>" /install`), supporting both individual and sequential bulk installations. Never auto-restarts Windows.
- **Software Manager**: Auto-detects `programs/` (or `software/` / `softwear/`), inspects PE metadata and Authenticode signatures, enforces a configurable allowlist for silent installation arguments, and requires explicit user confirmation before launching any installer.

### 5. Online Discovery, Downloads, Repository Updates & Backup
- **Online Driver Center**: Extensible `IOnlineDriverProvider` architecture with **Microsoft Update Catalog** search and **Official Manufacturer Portals** (Intel, AMD, NVIDIA, Realtek).
- **Download Manager**: Asynchronous `HttpClient` downloads with TLS 1.2+, progress/speed tracking, cancellation, and SHA-256 verification.
- **Repository Update Engine**: Safely extracts, parses INFs, validates signatures, quarantines invalid packages, backs up existing files, and ingests verified updates.
- **Driver Backup & Restore**: Exports installed drivers via `pnputil /export-driver` (Win 10/11), `dism /Export-Driver` (Win 8+), or DriverStore FileRepository copy (Win 7 SP1), and restores backups via `pnputil`.

### 6. Modern WPF MVVM Interface (13 Sections)
All views are written in XAML and remain editable in Visual Studio's WPF XAML Designer:
1. **Dashboard**
2. **Hardware Scan**
3. **Driver Manager**
4. **Driver Installation**
5. **Software Manager**
6. **Online Driver Center**
7. **Download Manager**
8. **Driver Repository**
9. **Driver Backup & Restore**
10. **Security Center**
11. **Installation History**
12. **Settings**
13. **About**

---

## Project Structure

```text
NextDriverFinder/
├── NextDriverFinder.slnx               # Visual Studio solution
├── NextDriverFinder.csproj             # WPF application (.NET Framework 4.6.2)
├── App.xaml / MainWindow.xaml          # Application entry & 13-section navigation shell
├── Converters/                         # WPF value converters
├── Themes/                             # Dark-slate XAML ResourceDictionary
├── Views/                              # ConfirmationDialog & XAML views
├── ViewModels/                         # MVVM ViewModelBase & MainViewModel
├── Models/                             # Domain models (Devices, Drivers, Security, Software, OS)
├── Infrastructure/                     # NativeMethods (P/Invoke), ArchiveService, LoggingService, ProcessRunner
├── Services/                           # Hardware, OS, Index, Matching, Security, Install, Software, Online, Backup
├── audits/                             # Complete reverse-engineering & architecture audit docs (00–21 + status)
└── tests/
    └── NextDriverFinder.Tests/         # MSTest unit & integration tests
```

---

## Supported Operating Systems

| OS | x86 | x64 | Notes |
| --- | :---: | :---: | --- |
| Windows 7 SP1 | Supported | Supported | TLS 1.2 requires KB3140245; backup uses DriverStore copy |
| Windows 8 / 8.1 | Supported | Supported | Backup uses DISM /Export-Driver |
| Windows 10 | Supported | Supported | Full PnPUtil & Secure Boot/HVCI detection |
| Windows 11 | Not Supported | Supported | Microsoft does not ship Windows 11 x86 |

---

## Prerequisites & NuGet Dependencies

- **Target Framework**: `.NET Framework 4.6.2`
- **Build Tools**: Visual Studio 2022 / MSBuild (with `.NET Framework 4.6.2` targeting pack)
- **NuGet Packages**:
  - `System.Data.SQLite.Core` (`1.0.118.0`)
  - `Newtonsoft.Json` (`13.0.3`)
  - `SharpCompress` (`0.37.2`)
- **Offline Repository**: Point **Settings -> DriverPack Repository Root** to your DriverPack directory (default: `D:\DriverPack`) containing `index\db.sqlite`, `drivers\*.7z`, and `programs\`.

---

## Building & Running Tests

### Build (Debug / Release)
```powershell
msbuild NextDriverFinder.csproj /t:Restore,Build /p:Configuration=Release
```

### Run Automated Tests
```powershell
msbuild tests\NextDriverFinder.Tests\NextDriverFinder.Tests.csproj /t:Restore,Build /p:Configuration=Debug
dotnet test tests\NextDriverFinder.Tests\NextDriverFinder.Tests.csproj --no-build --verbosity normal
```

---

## Audit Documentation

Full reverse-engineering, database schema, security risk assessment, and architecture documentation is available in [`audits/`](audits/IMPLEMENTATION-STATUS.md).

---

## License

See [LICENSE](LICENSE) for details.
