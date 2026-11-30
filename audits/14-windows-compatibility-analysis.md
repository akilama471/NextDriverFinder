# 14 – Windows Compatibility Analysis

## Purpose
Document OS, architecture, .NET Framework 4.6.2, and TLS requirements across Windows 7 SP1 through Windows 11.

## Target Matrix
- Windows 7 SP1 (x86 / x64)
- Windows 8 (x86 / x64)
- Windows 8.1 (x86 / x64)
- Windows 10 (x86 / x64)
- Windows 11 (x64 only; x86 is not supported)

## Technical Findings (Confirmed)
- **OS Version Detection**: `Environment.OSVersion` returns `6.2` on Windows 8.1/10/11 unless an application manifest declares `<supportedOS>` GUIDs or `RtlGetVersion` (`ntdll.dll`) is called. `RtlGetVersion` + Registry `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion` (`CurrentBuildNumber`, `DisplayVersion`) provides accurate version and build detection across all targets.
- **TLS on Windows 7 SP1 / .NET 4.6.2**:
  - .NET Framework 4.6.2 defaults to TLS 1.0/1.1/1.2 depending on OS/registry (`SchUseStrongCrypto`). Explicitly setting `ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12` (and `Tls11` fallback if needed) is required for HTTPS on Windows 7 SP1 (which also requires KB3140245 / EasyFix for TLS 1.2 if not already patched).
- **Driver Export (`pnputil /export-driver`)**:
  - `pnputil /export-driver` is available on Windows 10 (1607+) and Windows 11, and `DISM /Online /Export-Driver` on Windows 8.1/10/11. On Windows 7 SP1 / 8, native SetupAPI/FileStore copy from `%SystemRoot%\System32\DriverStore\FileRepository` is required.
- **Secure Boot & HVCI**:
  - `Confirm-SecureBootUEFI` / `GetFirmwareEnvironmentVariable` (UEFI only) and Registry `HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity\Enabled` are available on Win 8+/10+/11; must gracefully report `NotSupported` on Windows 7 SP1 or Legacy BIOS.
