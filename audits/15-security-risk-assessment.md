# 15 – Security Risk Assessment

## Purpose
Identify security risks in the original DriverPack distribution and define mitigations for `NextDriverFinder`.

## Technical Findings (Confirmed)
1. **Unencrypted HTTP Endpoints**: `config.js` uses `http://` for `updateEndpoint`, `downloadEndpoint`, `apiEndpoint`, `authEndpoint`. Mitigation: Enforce HTTPS and TLS certificate validation; never disable `ServerCertificateValidationCallback`.
2. **Zone Check Bypass**: `DriverPackSolution.html` sets `SEE_MASK_NOZONECHECKS=1`. Mitigation: Never suppress Windows zone checks.
3. **Unsigned Legacy Tools**: `devcon.exe`, `devcon64.exe`, `driverpack-7za.exe`, `aria2c.exe` in `bin\Tools\` are `NotSigned`. Mitigation: Do not rely on `devcon.exe`; use signed Windows Inbox `pnputil.exe` / SetupAPI.
4. **Partner/Bundle Software**: `bin\programs\` and `soft.js` include partner downloaders and pre-checked software. Mitigation: Never auto-select or auto-install software; require explicit confirmation and display Authenticode status.
5. **Driver Package Tampering**: A valid `.cat` signature alone does not prove `.inf`/`.sys` files are unmodified unless catalog membership/hashes are verified. Mitigation: Implement `WinVerifyTrust` + `CryptCATAdminEnumCatalogFromHash` / catalog file verification before installation.
6. **Archive Path Traversal**: Extracting `.7z` or `.zip` archives without path sanitization risks arbitrary file write. Mitigation: Enforce canonical path prefix checks on every extracted entry.
