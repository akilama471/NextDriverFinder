# 05 – JavaScript & VBScript Analysis

## Purpose
Analyze `drp.js`, `config.js`, `soft.js`, `catalog/cli.js`, and `catalog/parser.js` to map internal workflows and external tool invocations.

## Files Analyzed
- `D:\DriverPack\bin\config.js` (79 lines)
- `D:\DriverPack\bin\drp.js` (2,656,003 bytes, webpack bundle)
- `D:\DriverPack\bin\js\soft.js` (72,583 bytes, 55 software definitions)
- `D:\DriverPack\catalog\cli.js` (837,662 bytes, `delorean` v1.14.23)
- `D:\DriverPack\catalog\parser.js` (1,081,900 bytes)

## Technical Findings (Confirmed)
- **VBScript**: No standalone `.vbs` files are used; all logic is webpack-bundled ES5/ES6-transpiled JavaScript.
- **Database Query Bridge**: `drp.js` serializes hardware scan results to a temporary JSON file and executes:
  `..\catalog\node ../catalog/cli -d ../index/db.sqlite -i "<inputFile>" >"<outputFile>" 2>"<errorFile>"`
- **Archive Extraction**: `drp.js` invokes `bin\Tools\driverpack-7za.exe` (7-Zip 18.05) to extract matched driver directories into `%temp%\drp\unzip\drp\<pack>\<directory>`.
- **Driver Installation**: `drp.js` invokes `bin\Tools\devcon.exe` (x86) or `bin\Tools\devcon64.exe` (x64) with `update "<inf>" "<hwid>"`, logging output to `%AppData%\DRPsu\temp\devcon_<jobId>.txt`.
- **Backup Automation**: `bin\Tools\ddriver\ddriver.bat` runs `ddriver.ps1` with `-ExecutionPolicy Bypass`, launching `dd.exe` (Double Driver) hidden and automating its Delphi UI (`TMainDlg`, `TCoolBar`, `TBackupDlg`) via `user32.dll` `FindWindow`/`SendMessage`.
- **Online Endpoints in `config.js`** (disabled in offline mode via `window.isOnline = false`):
  - `http://update.drp.su/v2/`, `http://update.drp.su/api`, `http://dl.drp.su`, `http://download.driverpacks.net`.

## Identified Risks
- `devcon.exe` / `devcon64.exe` in `Tools\` are unsigned 2002/2005 binaries.
- `ddriver.ps1` GUI automation is fragile and depends on window titles/pixel coordinates (`1638475`).
- All `drp.su` endpoints in `config.js` use plain `http://` (unencrypted).

## Implementation Recommendations
- Query `db.sqlite` directly in-process via ADO.NET/SQLite without spawning `node.exe`.
- Replace `devcon.exe` with `pnputil.exe` / SetupAPI (`UpdateDriverForPlugAndPlayDevices` / `DiInstallDriver`).
- Replace `ddriver.ps1` with `pnputil /export-driver` (Win 8+) / SetupAPI driver export.
