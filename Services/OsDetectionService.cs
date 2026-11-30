using System;
using System.Management;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class OsDetectionService
    {
        public OsEnvironmentInfo Detect()
        {
            var info = new OsEnvironmentInfo
            {
                Is64BitOperatingSystem = Environment.Is64BitOperatingSystem,
                Is64BitProcess = Environment.Is64BitProcess,
                IsAdministrator = IsCurrentUserAdmin(),
                DotNetFrameworkVersion = GetDotNetVersion()
            };

            // Accurate OS version via RtlGetVersion (bypasses manifest-less 6.2 cap)
            var osVer = new NativeMethods.OSVERSIONINFOEXW
            {
                dwOSVersionInfoSize = Marshal.SizeOf(typeof(NativeMethods.OSVERSIONINFOEXW))
            };
            if (NativeMethods.RtlGetVersion(ref osVer) == 0)
            {
                info.MajorVersion = osVer.dwMajorVersion;
                info.MinorVersion = osVer.dwMinorVersion;
                info.BuildNumber = osVer.dwBuildNumber;
            }
            else
            {
                var v = Environment.OSVersion.Version;
                info.MajorVersion = v.Major;
                info.MinorVersion = v.Minor;
                info.BuildNumber = v.Build;
            }

            ReadRegistryOsDetails(info);
            info.FriendlyName = BuildFriendlyOsName(info);
            info.IsSupportedOs = CheckOsSupport(info, out var notes);
            info.CompatibilityNotes = notes;
            info.SecureBootStatus = CheckSecureBoot(info);
            info.HvciStatus = CheckHvci(info);

            ReadHardwareSummary(info);
            EnsureTls12();

            LoggingService.Instance.Info("OS", $"Detected {info.FriendlyName} ({info.OsArchitecture}), Build {info.BuildNumber}, Admin={info.IsAdministrator}, SecureBoot={info.SecureBootStatus}, HVCI={info.HvciStatus}");
            return info;
        }

        private static void EnsureTls12()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11;
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Warn("OS", $"Could not enable TLS 1.2: {ex.Message}");
            }
        }

        private static bool IsCurrentUserAdmin()
        {
            using (var identity = WindowsIdentity.GetCurrent())
            {
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static void ReadRegistryOsDetails(OsEnvironmentInfo info)
        {
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (key == null) return;
                    info.Edition = key.GetValue("ProductName") as string ?? string.Empty;
                    info.DisplayVersion = (key.GetValue("DisplayVersion") as string)
                                          ?? (key.GetValue("ReleaseId") as string)
                                          ?? string.Empty;
                }
            }
            catch { }
        }

        private static string BuildFriendlyOsName(OsEnvironmentInfo info)
        {
            if (info.MajorVersion == 10 && info.BuildNumber >= 22000)
                return $"Windows 11 {(string.IsNullOrEmpty(info.DisplayVersion) ? "" : info.DisplayVersion + " ")}(Build {info.BuildNumber})";
            if (info.MajorVersion == 10)
                return $"Windows 10 {(string.IsNullOrEmpty(info.DisplayVersion) ? "" : info.DisplayVersion + " ")}(Build {info.BuildNumber})";
            if (info.MajorVersion == 6 && info.MinorVersion == 3)
                return $"Windows 8.1 (Build {info.BuildNumber})";
            if (info.MajorVersion == 6 && info.MinorVersion == 2)
                return $"Windows 8 (Build {info.BuildNumber})";
            if (info.MajorVersion == 6 && info.MinorVersion == 1)
                return $"Windows 7 SP1 (Build {info.BuildNumber})";
            return !string.IsNullOrEmpty(info.Edition) ? info.Edition : $"Windows {info.MajorVersion}.{info.MinorVersion}.{info.BuildNumber}";
        }

        private static bool CheckOsSupport(OsEnvironmentInfo info, out string notes)
        {
            if (info.MajorVersion == 10 && info.BuildNumber >= 22000 && !info.Is64BitOperatingSystem)
            {
                notes = "Windows 11 x86 is not a supported target.";
                return false;
            }
            if ((info.MajorVersion == 6 && info.MinorVersion >= 1) || info.MajorVersion == 10)
            {
                notes = info.MajorVersion == 6 && info.MinorVersion == 1
                    ? "Windows 7 SP1 supported (TLS 1.2 requires KB3140245; driver backup uses DriverStore copy)."
                    : "Fully supported Windows version.";
                return true;
            }
            notes = $"Unsupported Windows version ({info.MajorVersion}.{info.MinorVersion}). Minimum is Windows 7 SP1.";
            return false;
        }

        private static FeatureSupportStatus CheckSecureBoot(OsEnvironmentInfo info)
        {
            if (info.MajorVersion < 6 || (info.MajorVersion == 6 && info.MinorVersion < 2))
                return FeatureSupportStatus.NotSupported;

            try
            {
                // Registry fallback first (does not require SE_SYSTEM_ENVIRONMENT_NAME)
                using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                {
                    if (key != null)
                    {
                        var val = key.GetValue("UEFISecureBootEnabled");
                        if (val is int intVal)
                            return intVal == 1 ? FeatureSupportStatus.Enabled : FeatureSupportStatus.Disabled;
                    }
                }

                byte[] buf = new byte[1];
                uint res = NativeMethods.GetFirmwareEnvironmentVariable(
                    "SecureBoot", "{8be4df61-93ca-11d2-aa0d-00e098032b8c}", buf, 1);
                if (res > 0)
                    return buf[0] == 1 ? FeatureSupportStatus.Enabled : FeatureSupportStatus.Disabled;
            }
            catch { }

            return FeatureSupportStatus.NotSupported;
        }

        private static FeatureSupportStatus CheckHvci(OsEnvironmentInfo info)
        {
            if (info.MajorVersion < 10)
                return FeatureSupportStatus.NotSupported;

            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity"))
                {
                    if (key != null)
                    {
                        var val = key.GetValue("Enabled");
                        if (val is int intVal)
                            return intVal == 1 ? FeatureSupportStatus.Enabled : FeatureSupportStatus.Disabled;
                    }
                }
            }
            catch { }

            return FeatureSupportStatus.Disabled;
        }

        private static void ReadHardwareSummary(OsEnvironmentInfo info)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        info.ComputerManufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Unknown";
                        info.ComputerModel = obj["Model"]?.ToString()?.Trim() ?? "Unknown";
                        if (ulong.TryParse(obj["TotalPhysicalMemory"]?.ToString(), out ulong bytes))
                            info.TotalRamGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                        break;
                    }
                }

                using (var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        info.CpuName = obj["Name"]?.ToString()?.Trim() ?? "Unknown CPU";
                        if (int.TryParse(obj["NumberOfCores"]?.ToString(), out int cores))
                            info.CpuCores += cores;
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Warn("OS", $"WMI system summary failed: {ex.Message}");
            }
        }

        private static string GetDotNetVersion()
        {
            try
            {
                using (var ndpKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full\"))
                {
                    if (ndpKey?.GetValue("Release") is int releaseKey)
                    {
                        if (releaseKey >= 533320) return "4.8.1+";
                        if (releaseKey >= 528040) return "4.8";
                        if (releaseKey >= 461808) return "4.7.2";
                        if (releaseKey >= 461308) return "4.7.1";
                        if (releaseKey >= 460798) return "4.7";
                        if (releaseKey >= 394802) return "4.6.2";
                        return $"4.x (Release {releaseKey})";
                    }
                }
            }
            catch { }
            return Environment.Version.ToString();
        }
    }
}
