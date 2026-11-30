# 03 – HTA Application Analysis

## Purpose
Reverse engineer the HTA entry point (`run.hta` and `DriverPackSolution.html`) and its runtime dependencies.

## Files Analyzed
- `D:\DriverPack\bin\run.hta`
- `D:\DriverPack\bin\DriverPackSolution.html`
- `D:\DriverPack\bin\config.js`
- `D:\DriverPack\bin\Tools\modules\bugreport.hta`
- `D:\DriverPack\bin\Tools\patch.reg`

## Technical Findings (Confirmed)
1. **Entry Point**: `run.hta` sets `<meta http-equiv="X-UA-Compatible" content="IE=9">`, captures `dpa.commandLine`, resizes the window to `screen.availWidth x screen.availHeight`, and redirects to `.\DriverPackSolution.html#<encodedCommandLine>`.
2. **Main Shell (`DriverPackSolution.html`)**:
   - Uses `<meta http-equiv="X-UA-Compatible" content="IE=Edge" />` and `<HTA:APPLICATION ID="dpa" border="none" caption="no" ... />`.
   - Instantiates `new ActiveXObject("WScript.Shell")` and sets `SEE_MASK_NOZONECHECKS=1` in process environment to suppress NTFS/Zone.Identifier security prompts.
   - Loads `config.js`, defines `window.languagesList` (49 languages), and loads `drp.js`.
3. **ActiveX / COM Dependencies**:
   - `WScript.Shell` (module 128 in `config.js` & `drp.js`) for `Run`, `Exec`, `Environment`, `RegRead`/`RegWrite`.
   - `Shell.Application` (module 16 in `config.js`) for elevated/shell operations.
   - `Scripting.FileSystemObject` (`_system.fso`) for file/directory checks.
   - `WbemScripting.SWbemLocator` / WMI (`objWMIService`) for `Win32_PnPEntity`, `Win32_Process`, `AntiVirusProduct`, and `StdRegProv` (`wmiRegistry`).
4. **Registry Modifications (`patch.reg`)**:
   - Adds `drp.su\update` to IE `ZoneMap\Domains`, disables `GlobalUserOffline`, and sets `MaxScriptStatements=0xffffffff`.

## Identified Risks
- `SEE_MASK_NOZONECHECKS=1` disables Windows attachment/zone execution warnings.
- `patch.reg` weakens IE security zone settings.
- HTA/MSHTML is deprecated on modern Windows and subject to script timeout/memory issues.

## Implementation Recommendations
- Do not use HTA, MSHTML, `WScript.Shell`, or `patch.reg` in `NextDriverFinder`.
- Replace all COM/ActiveX calls with native .NET / P/Invoke APIs.
