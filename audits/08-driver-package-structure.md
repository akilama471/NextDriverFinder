# 08 – Driver Package Structure

## Purpose
Document the structure of `.7z` driver archives in `D:\DriverPack\drivers\`.

## Files Analyzed
- `D:\DriverPack\drivers\` (66 `.7z` files)
- `D:\DriverPack\drivers\DP_CardReader_26072.7z` (read-only listing via `driverpack-7za.exe l`)

## Technical Findings (Confirmed)
- **Archive Format**: 7-Zip (`.7z`), LZMA2/BCJ2 solid compression.
- **Categories (66 packs)**: Biometric, Camera, CardReader, Chipset, LAN (Intel, Others, Realtek-NT, Realtek-XP), MassStorage, Misc, Modem, Monitor, Printer, Sound (CMedia, Conexant, Creative, IDT, Intel, Others, Thesycon, VIA, Waves, HDMI, Realtek, Realtek_DCH, RealtekDRP), ThermoPrinter, Touchpad (Alps, Cypress, Elan, Others, Synaptics), TV (Aver, Beholder, Others), Vendor, Video (Intel DCH/NT/XP, nVIDIA DCH/Legacy/Server/NT/XP, AMD DCH/Legacy/Server/NT/XP, Others), wBluetooth, WebCam, WLAN-WiFi, xMobile (Android, Telephone, WWAN), xUSB, xUSB-EXE.
- **Internal Layout**: `<Vendor>/<OS_or_FORCED>/<SubPath>/<inf_and_driver_files>`, e.g. `A-Trust\All7x86x64`, `ACS\Allx64\1.0.0.1`, `ACS\WinAll\ACR122U`.

## Identified Risks
- Solid `.7z` archives can be large (up to ~3.49 GB for `DP_Videos_AMD_DCH31_26054.7z`); extracting the entire archive would waste gigabytes of disk space and minutes of I/O.
- Path traversal (`..` or rooted paths) must always be checked when extracting archives.

## Implementation Recommendations
- Extract only the specific `directory` subpath (`<pack>.7z` -> `<directory>\*`) into an isolated temporary staging folder.
- Validate extracted `.inf`, `.cat`, `.sys`, and `.dll` files against `WinVerifyTrust` and catalog membership before passing to `pnputil.exe` / SetupAPI.
