# 07 – Driver Index Analysis

## Purpose
Document how `index/db.sqlite` maps hardware IDs to driver packs, INF files, OS versions, and rankings.

## Files Analyzed
- `D:\DriverPack\index\db.sqlite`
- `D:\DriverPack\catalog\cli.js` (module 166: `DriverSelector`)

## Technical Findings (Confirmed)
- **Path Resolution**: Each `Drivers` row specifies `pack` (archive base name without `.7z`, e.g., `DP_Camera_26082`), `directory` (internal path inside `.7z`, e.g., `Intel/FORCED/Camera/10x64/Dio5644`), and `inf` (`Dio5644.inf`).
- **OS & Architecture Encoding**: `Usable.system` encodes `<Major>.<Minor>x<Arch>`, e.g.:
  - Windows 7: `6.1x86`, `6.1x64`
  - Windows 8: `6.2x86`, `6.2x64`
  - Windows 8.1: `6.3x86`, `6.3x64`
  - Windows 10/11: `10.0x86`, `10.0x64` (plus `6.4x86`, `6.4x64` pre-release)
- **Build Filtering**: `DriverSelector.getBuild` returns `build` when `ver === '10.0' && build >= 14310`, else `0`. Queries filter `Sections.build <= build` ordered by `Sections.build DESC`.
- **Markers (`allow` / `disallow`)**: `Drivers.allow` and `Drivers.disallow` are JSON arrays (e.g., laptop vendor/type markers) checked against machine markers.
- **Dependencies**: `Drivers.dependencies` can reference prerequisite `{ pack, directory }` entries.

## Implementation Recommendations
- Implement a C# `DriverIndexRepository` that queries `Devices -> Usable -> Sections -> Drivers` using parameterized SQLite queries and `BLOB` parameters, preserving exact compatibility with `db.sqlite`.
