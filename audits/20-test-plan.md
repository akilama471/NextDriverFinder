# 20 – Test Plan

## Purpose
Define unit and integration test coverage for `NextDriverFinder`.

## Test Categories (`NextDriverFinder.Tests`)
1. **Hardware ID Normalization & Parsing**: Verify `PCI\VEN_...`, `USB\VID_...`, `ACPI\VEN_...`, `HID\...`, and `webcamSkipRe` matching `DriverSelector` behavior.
2. **INF Parser**: Parse `[Version]`, `[Manufacturer]`, `[Models.NTamd64]`, `CatalogFile`, `DriverVer` from sample INF fixtures.
3. **OS & Architecture Detection**: Verify `OsEnvironmentInfo` parsing of version, build number, x86/x64, admin status.
4. **Driver Matching**: Verify 2-pass matching (strict HWID, failover MainID, CompatibleID, version comparison, dependency resolution) against a mock SQLite fixture database.
5. **Security Validation**: Verify SHA-256 hashing, path-traversal rejection in archive extraction, and WinVerifyTrust result classification on signed/unsigned test files.
6. **Software Allowlist & Consent**: Verify argument allowlist validation rejects unapproved or injected arguments.
7. **Installation Result Parsing**: Verify `pnputil` exit codes (`0`, `3010`, `259`, failure codes) and reboot-required detection without executing destructive installs on the host.
