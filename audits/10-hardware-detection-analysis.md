# 10 – Hardware Detection Analysis

## Purpose
Document how the legacy HTA application detects hardware and how the native C# engine should implement hardware detection.

## Files Analyzed
- `D:\DriverPack\bin\drp.js` (WMI & Registry calls)
- `D:\DriverPack\catalog\cli.js` (`DriverSelector`)

## Technical Findings (Confirmed)
- **Legacy Detection**: `drp.js` queries `SELECT * FROM Win32_PnPEntity` via WMI (`objWMIService.ExecQuery`), reads `HardwareID`, `CompatibleID`, `DeviceID`, `Name`, `Manufacturer`, `ConfigManagerErrorCode`, `Status`, and cross-references `HKLM\SYSTEM\CurrentControlSet\Control\Class\{...}` via WMI `StdRegProv` for `InfPath`, `DriverVersion`, and `DriverDate`.
- **Hardware ID Normalization (`DriverSelector`)**:
  - Upper-cases ID, replaces leading `*` with `ACPI\`, replaces `ACPI\VEN_XXXX&DEV_YYYY` with `ACPI\XXXXYYYY`.
  - Extracts `normalizedId` and `mainId` using `re1` (`/^(.*(?:VEN|VID).*(?:DEV|PID).*?)(?=&|\\|$).*?(?=\\|$)/`) and `re2` (`/^((?:ACPI\\(?:IO|FUJITSU)|.*?(?!\\(?:IO|FUJITSU)\\))\\.*?)\\.*/`).
  - Applies `webcamSkipRe` (`&MI_\d+(?:&|\\|$)/i`) to skip duplicate parent composite webcam entries when MI_xx child interfaces exist.

## Identified Risks
- WMI `Win32_PnPEntity` can be slow on older Windows 7 machines and lacks direct access to all SetupAPI/CM32 properties (e.g., `DEVPKEY_Device_InstallState`, problem codes, driver signer).

## Implementation Recommendations
- Use native Windows `SetupAPI` (`SetupDiGetClassDevs`, `SetupDiEnumDeviceInfo`, `SetupDiGetDeviceRegistryProperty`, `SetupDiGetDeviceProperty`) and `cfgmgr32.dll` (`CM_Get_DevNode_Status`) as the primary hardware detection engine, supplemented by WMI (`Win32_ComputerSystem`, `Win32_OperatingSystem`, `Win32_Processor`) for system summary.
