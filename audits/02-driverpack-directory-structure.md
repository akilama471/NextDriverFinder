# 02 – DriverPack Directory Structure

## Purpose
Document the complete directory layout of `D:\DriverPack` based on read-only inventory.

## Files & Directories Analyzed
- `D:\DriverPack\` (root)
- `D:\DriverPack\bin\`
- `D:\DriverPack\catalog\`
- `D:\DriverPack\drivers\`
- `D:\DriverPack\index\`
- `D:\DriverPack\programs\` (Note: named `programs`, not `software` or `softwear`)

## Technical Findings (Confirmed)
- **Root**:
  - `Autorun.inf` (57 bytes) -> launches `DriverPack.exe`, icon `bin\Tools\Icon.ico`.
  - `DriverPack.exe` (96,696 bytes) -> Signed by `CN=Kuzyakov Artur Vyacheslavovich IP`.
  - `DriverPack_17.10.14-26082.7z` (107,354,146 bytes).
  - `Readme.txt` (817 bytes).
- **`bin\`**:
  - `run.hta` (2,493 bytes), `DriverPackSolution.html` (4,663 bytes), `drp.js` (2,656,003 bytes), `drp.css` (128,517 bytes), `config.js` (3,123 bytes), `settings.json` (1,598 bytes).
  - `js\soft.js` (72,583 bytes) – software catalog & targeting rules.
  - `languages\*.js` – 49 localization files.
  - `css\` & `img\` – UI stylesheets, fonts (`ProximaNova`, `Open-Sans`, `Roboto`, `DRPicons`, `DRPcheckbox`), and icons.
  - `programs\` – 5 partner/downloader executables (`AvastAntivirusA.exe`, `AvastAntivirusWorldwideA.exe`, `downloader_browser.exe`, `downloader_browser_tr.exe`, `downloader_elements.exe`).
  - `Tools\` – `devcon.exe`, `devcon64.exe`, `driverpack-7za.exe`, `driverpack-wget.exe`, `aria2c.exe`, `patch.reg`, `run.hta`, `modules\bugreport.hta`, `ddriver\` (Double Driver GUI automation), `openhardwaremonitor\`.
- **`catalog\`**:
  - `node.exe` (11,720,344 bytes), `cli.js` (837,662 bytes), `parser.js` (1,081,900 bytes), `sqlite3.dll`, `package.json` (`delorean` v1.14.23), `node_modules\`.
- **`drivers\`**:
  - 66 `.7z` archives (`DP_Biometric_26082.7z` through `DP_xUSB-EXE_26000.7z`).
- **`index\`**:
  - `db.sqlite` (748,748,800 bytes).
- **`programs\`**:
  - 45 files (installers such as `7-Zip.exe`, `7-Zip64.exe`, `DirectX.exe`, `DotNet.exe`, `VisualCplus.exe`, `FirefoxEn.exe`, `PotPlayer.exe`, `FoxitReader.exe`, etc.).

## Implementation Recommendations
- Auto-detect software folder names (`programs`, `software`, `softwear`) in the repository resolver so the app works across DriverPack variants, while defaulting to `programs` for this distribution.
