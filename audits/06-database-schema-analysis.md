# 06 – Database Schema Analysis

## Purpose
Document the exact SQLite schema and row counts of `D:\DriverPack\index\db.sqlite`.

## Files Analyzed
- `D:\DriverPack\index\db.sqlite` (748,748,800 bytes, inspected read-only via `sqlite3.exe` and Python `sqlite3`)

## Technical Findings (Confirmed)
### Populated Core Tables
1. **`Vendors`** (1,581 rows):
   - `id` (VARCHAR PK, e.g. `'intel'`), `name`, `codes` (JSON array), `popularity`, `classes` (JSON array).
2. **`Devices`** (379,879 rows):
   - `id` (BLOB PK), `deviceId` (VARCHAR, indexed `devices_device_id`), `mainId` (VARCHAR, indexed `devices_main_id`), `manufacturer`, `class`, `name`, `popularity`, `vendorId` (FK -> `Vendors.id`).
3. **`Drivers`** (47,718 rows):
   - `id` (BLOB PK), `version`, `date` (DATETIME), `type` (`'default'`), `pack` (e.g. `'DP_Camera_26082'`), `directory` (e.g. `'Intel/FORCED/Camera/10x64/Dio5644'`), `inf` (e.g. `'Dio5644.inf'`), `allow` (JSON array), `disallow` (JSON array), `installationHooks`, `dependencies` (JSON), `resources` (JSON array of referenced files). Unique index on `(pack, directory, inf)`.
4. **`Sections`** (80,698 rows):
   - `id` (BLOB PK), `build` (INTEGER default 0), `sign` (INTEGER, e.g. `2`), `name` (INF model section e.g. `'Intel.NTamd64'`), `driverId` (BLOB FK -> `Drivers.id`). Indexed on `(id, build)`.
5. **`Usable`** (5,855,564 rows):
   - Composite PK `(deviceId BLOB, sectionId BLOB, system VARCHAR)`.
   - `system` values: `'5.0x86'`, `'5.0x64'`, `'5.1x86'`, `'5.1x64'`, `'5.2x86'`, `'5.2x64'`, `'6.0x86'`, `'6.0x64'`, `'6.1x86'`, `'6.1x64'`, `'6.2x86'`, `'6.2x64'`, `'6.3x86'`, `'6.3x64'`, `'6.4x86'`, `'6.4x64'`, `'10.0x86'`, `'10.0x64'`, `'1.0x86'`, `'1.0x64'`, `'7.0x64'`.
   - `rank` (DOUBLE), `failoverRank` (DOUBLE), `stat` (JSONB), `failoverStat` (JSONB).
   - Indexes: `usable_device_id_system_section_id_rank`, `usable_device_id_system_section_id_failover_rank`.

### Empty Tables (0 rows in offline `db.sqlite`)
`AppPurchases`, `Cleaner`, `CleanerMin`, `DeviceGroups`, `Dlls`, `Lexemes`, `Miscs`, `NotebookVendors`, `Notebooks`, `Packages`, `SearchItems`, `SeoNodes`, `SitemapItems`, `sqlite_sequence`.

## Identified Risks
- `Usable` has 5.85M rows; unindexed or full-table scans will cause severe latency and high memory usage.
- `id` columns on `Devices`, `Drivers`, `Sections`, and `Usable` are `BLOB` (binary hashes/UUIDs), requiring exact `byte[]` parameter binding in C# SQLite queries.

## Implementation Recommendations
- Use `db.sqlite` directly in read-only mode for offline queries, always filtering by indexed `Devices.deviceId` / `Devices.mainId` and `Usable.system` + `Usable.rank > 0`.
- For repository updates (adding downloaded drivers), either maintain a companion local SQLite index (`local_repo.sqlite`) or transactionally update a writable copy with backup/rollback.
