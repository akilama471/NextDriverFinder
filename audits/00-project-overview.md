# 00 – Project Overview

## Purpose
This document summarizes the scope, environment, and objectives of re-engineering the DriverPack Solution 17.10.14-26082 offline HTA distribution (`D:\DriverPack`) into a native, security-focused C# WPF desktop application (`NextDriverFinder`) targeting `.NET Framework 4.6.2`.

## Files Analyzed
- `c:\Users\Akila\source\repos\NextDriverFinder\NextDriverFinder.slnx`
- `c:\Users\Akila\source\repos\NextDriverFinder\NextDriverFinder.csproj`
- `D:\DriverPack\Autorun.inf`
- `D:\DriverPack\bin\config.js`
- `D:\DriverPack\bin\run.hta`
- `D:\DriverPack\bin\DriverPackSolution.html`
- `D:\DriverPack\index\db.sqlite`

## Technical Findings (Confirmed)
- **Existing Solution**: `NextDriverFinder.slnx` containing `NextDriverFinder.csproj`, a WPF `WinExe` targeting `v4.6.2` (`AnyCPU`).
- **Source Distribution**: DriverPack Solution `17.10.14` (build `26082`, `config.js` buildDate `2019-06-10`, `sha: bda4402`), offline edition (`window.verType = "Offline"`).
- **Database**: `D:\DriverPack\index\db.sqlite` (~714 MB, 748,748,800 bytes) containing 379,879 `Devices`, 47,718 `Drivers`, 80,698 `Sections`, 5,855,564 `Usable` mappings, and 1,581 `Vendors`.
- **Driver Repository**: 66 `.7z` archives under `D:\DriverPack\drivers\`.
- **Software Repository**: 45 files under `D:\DriverPack\programs\` (44 `.exe`/`.cmd` + 1 `.ini`), plus 5 executables under `D:\DriverPack\bin\programs\`.

## Identified Risks
- Legacy HTA runtime depends on IE/MSHTML, `ActiveXObject("WScript.Shell")`, `ActiveXObject("Shell.Application")`, and `patch.reg` modifying IE ZoneMap and `MaxScriptStatements`.
- Driver installation in the legacy app uses unsigned `devcon.exe` / `devcon64.exe` (2002/2005) rather than modern `pnputil.exe` or SetupAPI.
- `bin\js\soft.js` includes partner/bundle software with silent install switches and geo-targeting logic that must never be executed without explicit user consent.

## Implementation Recommendations
- Preserve `NextDriverFinder.slnx` and `NextDriverFinder.csproj` targeting `.NET Framework 4.6.2`.
- Replace HTA, Node.js (`catalog\node.exe`), and `devcon.exe` with native C# services: SetupAPI/CM32 hardware detection, SQLite repository adapter (`System.Data.SQLite` or `Microsoft.Data.Sqlite` compatible with .NET 4.6.2), Authenticode/WinVerifyTrust security engine, `pnputil`/SetupAPI installer, and MVVM WPF UI.
