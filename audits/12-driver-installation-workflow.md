# 12 – Driver Installation Workflow

## Purpose
Document the legacy driver installation workflow and define the safe, Windows-supported native workflow.

## Files Analyzed
- `D:\DriverPack\bin\drp.js` (Devcon & Unzip prototypes)

## Technical Findings (Confirmed)
- Legacy workflow:
  1. Extract `<pack>.7z` `<directory>` to `%temp%\drp\unzip\drp\<pack>\<directory>` using `driverpack-7za.exe`.
  2. Run `devcon.exe` / `devcon64.exe update "<inf>" "<hwid>"`.
  3. Check exit code for success or reboot required.

## Identified Risks
- `devcon.exe` / `devcon64.exe` are unsigned legacy WDK sample binaries.
- Legacy HTA could auto-install drivers without granular security verification.

## Implementation Recommendations
- Extract only the target driver folder safely (with path-traversal protection) into a controlled temp directory.
- Run **Security Validation Engine** (`WinVerifyTrust` Authenticode + `.cat` catalog verification + INF parsing + OS/arch compatibility check) BEFORE installation.
- Require explicit user confirmation (individual or bulk summary).
- Install using `pnputil.exe /add-driver "<inf>" /install` (with SetupAPI `UpdateDriverForPlugAndPlayDevices` / `DiInstallDriver` fallback/support), capturing stdout/stderr and exit codes (`0`, `3010` reboot required, `259` no more items, etc.).
- Never disable Driver Signature Enforcement, Secure Boot, or HVCI, and never auto-reboot.
