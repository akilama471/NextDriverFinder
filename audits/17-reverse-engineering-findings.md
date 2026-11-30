# 17 – Reverse Engineering Findings Summary

## Purpose
Consolidate the end-to-end dependency map of the original DriverPack Solution 17.10.14-26082 HTA application.

## Dependency Map (Confirmed)
1. `Autorun.inf` -> `DriverPack.exe` -> `bin\run.hta` -> `bin\DriverPackSolution.html`
2. `DriverPackSolution.html` -> `bin\config.js` + `bin\drp.js` + `bin\settings.json` + `bin\languages\*.js`
3. Hardware Scan: `drp.js` -> WMI `Win32_PnPEntity` + `StdRegProv` -> JSON input file
4. Matching: `drp.js` -> `catalog\node.exe catalog\cli.js -d index\db.sqlite -i input.json` -> `DriverSelector` -> JSON output
5. Extraction: `drp.js` -> `bin\Tools\driverpack-7za.exe` -> `%temp%\drp\unzip\drp\<pack>\<directory>`
6. Driver Install: `drp.js` -> `bin\Tools\devcon.exe` / `devcon64.exe update <inf> <hwid>`
7. Software Catalog: `drp.js` -> `bin\js\soft.js` -> `programs\*.exe` / `bin\programs\*.exe`
8. Backup: `bin\Tools\ddriver\ddriver.bat` -> `ddriver.ps1` -> `dd.exe` UI automation

## Unsupported / Unsafe Details Replaced
- HTA/IE9-IE10 MSHTML host -> Native WPF XAML UI
- `SEE_MASK_NOZONECHECKS=1` & `patch.reg` -> Removed
- `node.exe` + `cli.js` subprocess -> Native C# SQLite `DriverIndexRepository`
- `devcon.exe` -> `pnputil.exe` / SetupAPI
- `ddriver.ps1` GUI automation -> `pnputil /export-driver` + Win7 DriverStore export
