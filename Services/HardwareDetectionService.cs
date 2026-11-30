using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class HardwareDetectionService
    {
        public Task<List<DeviceInfo>> ScanHardwareAsync(CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() => ScanHardware(cancellationToken), cancellationToken);
        }

        public List<DeviceInfo> ScanHardware(CancellationToken cancellationToken = default(CancellationToken))
        {
            var devices = new List<DeviceInfo>();
            IntPtr devInfoSet = NativeMethods.SetupDiGetClassDevs(
                IntPtr.Zero,
                null,
                IntPtr.Zero,
                NativeMethods.DIGCF_ALLCLASSES | NativeMethods.DIGCF_PRESENT);

            if (devInfoSet == NativeMethods.INVALID_HANDLE_VALUE)
            {
                int err = Marshal.GetLastWin32Error();
                LoggingService.Instance.Error("Hardware", $"SetupDiGetClassDevs failed with Win32 error {err}");
                return devices;
            }

            try
            {
                var devInfoData = new NativeMethods.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf(typeof(NativeMethods.SP_DEVINFO_DATA))
                };

                uint index = 0;
                while (NativeMethods.SetupDiEnumDeviceInfo(devInfoSet, index++, ref devInfoData))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string instanceId = GetDeviceInstanceId(devInfoSet, ref devInfoData);
                    if (string.IsNullOrWhiteSpace(instanceId)) continue;

                    string friendlyName = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_FRIENDLYNAME);
                    string deviceDesc = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_DEVICEDESC);
                    string mfg = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_MFG);
                    string className = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_CLASS);
                    string classGuidStr = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_CLASSGUID);
                    string driverKey = GetStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_DRIVER);
                    var hardwareIds = GetMultiStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_HARDWAREID);
                    var compatibleIds = GetMultiStringProperty(devInfoSet, ref devInfoData, NativeMethods.SPDRP_COMPATIBLEIDS);

                    Guid.TryParse(classGuidStr, out Guid classGuid);

                    uint statusFlags = 0, problemCode = 0;
                    int cmRes = NativeMethods.CM_Get_DevNode_Status(out statusFlags, out problemCode, devInfoData.DevInst, 0);
                    bool hasProblem = cmRes == 0 && (statusFlags & NativeMethods.DN_HAS_PROBLEM) != 0;
                    bool isDisabled = hasProblem && problemCode == NativeMethods.CM_PROB_DISABLED;

                    var device = new DeviceInfo
                    {
                        DeviceInstanceId = instanceId,
                        Name = !string.IsNullOrWhiteSpace(friendlyName) ? friendlyName : (!string.IsNullOrWhiteSpace(deviceDesc) ? deviceDesc : instanceId),
                        Manufacturer = string.IsNullOrWhiteSpace(mfg) ? "Unknown" : mfg,
                        ClassName = string.IsNullOrWhiteSpace(className) ? "Other" : className,
                        ClassGuid = classGuid,
                        Category = MapCategory(className, instanceId),
                        HardwareIds = hardwareIds,
                        CompatibleIds = compatibleIds,
                        IsPresent = true,
                        ProblemCode = hasProblem ? (int)problemCode : 0,
                        ProblemDescription = hasProblem ? GetProblemDescription((int)problemCode) : string.Empty,
                        IsDisabled = isDisabled,
                        IsVirtualOrSoftware = IsVirtualOrSoftwareDevice(instanceId, className)
                    };

                    PopulateInstalledDriverMetadata(device, driverKey);

                    if (device.IsDisabled)
                        device.Status = DeviceDriverStatus.Disabled;
                    else if (device.IsVirtualOrSoftware && string.IsNullOrEmpty(device.InstalledInfName))
                        device.Status = DeviceDriverStatus.VirtualOrSoftware;
                    else if (device.ProblemCode != 0)
                        device.Status = string.IsNullOrEmpty(device.InstalledInfName) ? DeviceDriverStatus.MissingDriver : DeviceDriverStatus.DriverError;
                    else if (string.IsNullOrEmpty(device.InstalledInfName))
                        device.Status = DeviceDriverStatus.MissingDriver;
                    else
                        device.Status = DeviceDriverStatus.UpToDate;

                    devices.Add(device);
                }
            }
            finally
            {
                NativeMethods.SetupDiDestroyDeviceInfoList(devInfoSet);
            }

            LoggingService.Instance.Info("Hardware", $"Hardware scan completed. Detected {devices.Count} present devices.");
            return devices;
        }

        private static void PopulateInstalledDriverMetadata(DeviceInfo device, string driverKey)
        {
            if (string.IsNullOrWhiteSpace(driverKey)) return;
            try
            {
                string regPath = @"SYSTEM\CurrentControlSet\Control\Class\" + driverKey;
                using (var key = Registry.LocalMachine.OpenSubKey(regPath))
                {
                    if (key == null) return;
                    device.InstalledDriverProvider = key.GetValue("ProviderName") as string;
                    device.InstalledDriverVersion = key.GetValue("DriverVersion") as string;
                    device.InstalledInfName = key.GetValue("InfPath") as string;

                    string dateStr = key.GetValue("DriverDate") as string;
                    if (!string.IsNullOrWhiteSpace(dateStr) &&
                        DateTime.TryParseExact(dateStr, new[] { "M-d-yyyy", "MM-dd-yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                    {
                        device.InstalledDriverDate = dt;
                    }

                    if (!string.IsNullOrWhiteSpace(device.InstalledInfName))
                    {
                        bool isInbox = !device.InstalledInfName.StartsWith("oem", StringComparison.OrdinalIgnoreCase);
                        bool isMsProvider = !string.IsNullOrEmpty(device.InstalledDriverProvider) &&
                                            device.InstalledDriverProvider.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
                        device.SignatureStatusText = isInbox || isMsProvider ? "Microsoft Inbox / Signed" : "OEM / Third-Party Signed";
                    }
                    else
                    {
                        device.SignatureStatusText = "No Driver Installed";
                    }
                }
            }
            catch { }
        }

        private static bool IsVirtualOrSoftwareDevice(string instanceId, string className)
        {
            if (instanceId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) ||
                instanceId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) ||
                instanceId.StartsWith(@"STORAGE\VOLUME", StringComparison.OrdinalIgnoreCase) ||
                instanceId.StartsWith(@"UMB\", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return string.Equals(className, "SoftwareDevice", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(className, "Volume", StringComparison.OrdinalIgnoreCase);
        }

        private static string MapCategory(string className, string instanceId)
        {
            if (string.IsNullOrEmpty(className)) return "Other devices";
            string c = className.ToUpperInvariant();
            if (c.Contains("MEDIA") || c.Contains("AUDIO")) return "Audio";
            if (c.Contains("BLUETOOTH")) return "Bluetooth";
            if (c == "DISPLAY") return "Display";
            if (c == "NET") return "Network";
            if (c == "USB") return "USB";
            if (c == "SCSIADAPTER" || c == "HDC" || c == "DISKDRIVE" || c == "NVME") return "Storage";
            if (c == "SYSTEM")
            {
                if (instanceId.IndexOf("VEN_", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "Chipset";
                return "System devices";
            }
            return "Other devices";
        }

        private static string GetProblemDescription(int code)
        {
            switch (code)
            {
                case 1: return "Device not configured correctly (Code 1)";
                case 10: return "Device cannot start (Code 10)";
                case 18: return "Reinstall drivers for this device (Code 18)";
                case 22: return "Device is disabled (Code 22)";
                case 28: return "Drivers for this device are not installed (Code 28)";
                case 31: return "Device is not working properly (Code 31)";
                case 43: return "Windows stopped this device (Code 43)";
                case 52: return "Windows cannot verify the digital signature (Code 52)";
                default: return $"Device reported problem code {code}";
            }
        }

        private static string GetDeviceInstanceId(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData)
        {
            var sb = new StringBuilder(512);
            if (NativeMethods.SetupDiGetDeviceInstanceId(devInfoSet, ref devInfoData, sb, sb.Capacity, out _))
                return sb.ToString();
            return null;
        }

        private static string GetStringProperty(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData, uint prop)
        {
            byte[] buf = new byte[1024];
            if (NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out _, buf, (uint)buf.Length, out uint reqSize))
            {
                int len = (int)Math.Min(reqSize, (uint)buf.Length);
                return Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0');
            }
            return string.Empty;
        }

        private static List<string> GetMultiStringProperty(IntPtr devInfoSet, ref NativeMethods.SP_DEVINFO_DATA devInfoData, uint prop)
        {
            var result = new List<string>();
            byte[] buf = new byte[4096];
            if (NativeMethods.SetupDiGetDeviceRegistryProperty(devInfoSet, ref devInfoData, prop, out _, buf, (uint)buf.Length, out uint reqSize))
            {
                int len = (int)Math.Min(reqSize, (uint)buf.Length);
                string raw = Encoding.Unicode.GetString(buf, 0, len);
                foreach (var part in raw.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!string.IsNullOrWhiteSpace(part))
                        result.Add(part.Trim());
                }
            }
            return result;
        }
    }
}
