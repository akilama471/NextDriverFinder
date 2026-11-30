# 11 – Driver Matching Algorithm

## Purpose
Document the exact driver matching algorithm discovered in `D:\DriverPack\catalog\cli.js` (module 166: `DriverSelector`) and define enhancements for the C# engine.

## Files Analyzed
- `D:\DriverPack\catalog\cli.js` (lines 1-627 of module 166)

## Technical Findings (Confirmed)
The original `DriverSelector.select()` algorithm works in two passes:
1. **Normalization**: Each device's `hardwareId` list is normalized (`normalize()` + `parse()` -> `normalizedId` and `mainId`).
2. **Pass 1 (Strict Match)**: Queries `Usable` joined with `Devices`, `Sections`, `Drivers` where:
   - `Devices.deviceId IN (normalizedId + mainId)`
   - `Usable.system IN (systems)` (e.g. `10.0x64`)
   - `Usable.rank > 0`
   - `Sections.build <= build`
   - `Drivers.allow` / `Drivers.disallow` match machine markers
   - Ordered by `Sections.build DESC`, `Usable.rank DESC`, `Devices.deviceId DESC`, `Drivers.date DESC`.
3. **Pass 2 (Failover Match)**: For devices with no Pass 1 match, queries `Devices.mainId IN (mainId)` with `Usable.failoverRank > 0`, ordered by `failoverRank DESC`, `Devices.deviceId ASC`, `Drivers.date DESC`, marking `device.failover = true`.
4. **Dependency Resolution**: Resolves any `Drivers.dependencies` `{ pack, directory }` recursively; drops driver candidates whose dependencies cannot be satisfied.

## Implementation Recommendations
- Replicate this two-pass indexed query in C# (`DriverMatchingService`) while adding:
  - Support for `CompatibleID` fallback after `HardwareID` exact/mainId matches.
  - Explicit version comparison (`Version` / `DriverDate`) against the currently installed driver to classify `Missing`, `Outdated`, `UpToDate`, `Problem`, or `Incompatible`.
  - Human-readable match explanation and confidence score for every candidate.
