# 21 – Known Limitations

## Confirmed Limitations
1. **Offline `db.sqlite` Empty Tables**: `Packages`, `Cleaner`, `Notebooks`, `SearchItems`, `SeoNodes` have 0 rows in `D:\DriverPack\index\db.sqlite`. Software metadata comes from `bin\js\soft.js` and PE/Authenticode inspection of `programs\`.
2. **DriverPack Online API**: No official public REST API documentation is included in `D:\DriverPack`; `config.js` endpoints use legacy HTTP and are not queried directly without documented support. Online discovery uses Microsoft Update Catalog and official manufacturer portals.
3. **Windows 7 SP1 TLS 1.2 & Export**: Windows 7 SP1 requires KB3140245 for TLS 1.2 HTTPS support, and lacks `pnputil /export-driver` (handled via DriverStore FileRepository fallback).
4. **Windows 11 x86**: Not supported by Microsoft and not a supported target.
5. **VM Testing**: Destructive driver installation tests should only be run in isolated Windows VMs, not on the developer host.
