# 13 – Software Installation Workflow

## Purpose
Define the native software installation workflow replacing `drp.js` + `soft.js`.

## Files Analyzed
- `D:\DriverPack\bin\js\soft.js`
- `D:\DriverPack\bin\drp.js`
- `D:\DriverPack\programs\`

## Technical Findings (Confirmed)
- Legacy app resolves `..\programs\<fileName>` (or `bin\programs\`), reads `Keys` / `OfflineKeys` from `soft.js`, and runs via `WshShell.Run` / `cmd.exe` with `SEE_MASK_NOZONECHECKS=1`.
- Installed state is checked via `Registry_32` / `Registry_64` keys.

## Identified Risks
- Blindly passing `Keys` from `soft.js` can pass unwanted partner/telemetry flags or bundle installers.
- Unsigned or tampered installers pose a high security risk.

## Implementation Recommendations
- Inspect PE file version info (`FileVersionInfo`) and Authenticode signature (`WinVerifyTrust` / `X509Certificate2`) for every executable in `programs\`.
- Validate command-line arguments against a configurable allowlist (`/S`, `/SILENT`, `/VERYSILENT`, `/NORESTART`, `/SUPPRESSMSGBOXES`, `/quiet`, `/qn`, `-s`, etc.).
- Require explicit user confirmation showing Name, Publisher, Version, Path, Signature Status, and Exact Arguments before launching any installer.
