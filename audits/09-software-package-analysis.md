# 09 – Software Package Analysis

## Purpose
Analyze `D:\DriverPack\programs\`, `D:\DriverPack\bin\programs\`, and `D:\DriverPack\bin\js\soft.js`.

## Files Analyzed
- `D:\DriverPack\bin\js\soft.js` (55 software entries)
- `D:\DriverPack\programs\` (45 files)
- `D:\DriverPack\bin\programs\` (5 files)

## Technical Findings (Confirmed)
- **Catalog**: `soft.js` defines 55 entries with `ID`, `Name`, `URL`, `Publisher`, `Version`, `Registry_32`/`Registry_64` detection keys, `Keys` (silent install arguments), `OfflineKeys` (optional), `Category`, `Targeting` (geoip/OS function), and `Checked` (default selection).
- **Silent Switches Observed**:
  - NSIS/Standard: `/S` (`7-Zip.exe`, `PotPlayer.exe`, `FirefoxEn.exe`, `TeamViewer.exe`, `WinRARx86Eng.exe`, `Chrone.exe`, `FSImage.exe`)
  - Inno Setup: `/VERYSILENT /NORESTART /SUPPRESSMSGBOXES` (`K-Lite.exe`, `Backupper.exe`)
  - Opera: `-install -silent -launchopera=1 -setdefaultbrowser=1`
  - 7z SFX: `-y -gm2 -fm0` (`FoxitReader.exe`, `FlashPlayer.exe`), `-aiA -gm2 -fm0` (`uTorrent.exe`)
  - AIMP: `/AUTO="%PROGRAMFILES%\AIMP"`
  - Runtimes: `DirectX.exe`, `VisualCplus.exe`, `DotNet.exe` (empty `Keys`), `RuntimePack.exe` (`-s`)
- **Note**: `soft.js` marks several browsers/utilities with `Checked: true` and includes `bin\programs\AvastAntivirus*.exe`, `downloader_browser.exe`, `SearcherBar.exe` (geo-targeted partner/adware-adjacent installers).

## Identified Risks
- Executing `soft.js` `Checked: true` items automatically or passing unvalidated `Keys` from `soft.js` (such as partner tracking flags `--partner 129773 ...`) violates user consent and security principles.
- Filename alone does not prove publisher identity.

## Implementation Recommendations
- Never auto-select or auto-install any software package.
- Verify Authenticode signature, publisher, and file metadata before displaying/installing.
- Use an explicit allowlist of safe silent switches and always show the exact command line and signature status in a confirmation dialog before execution.
