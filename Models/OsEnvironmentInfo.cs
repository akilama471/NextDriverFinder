using System;

namespace NextDriverFinder.Models
{
    public enum FeatureSupportStatus
    {
        Enabled,
        Disabled,
        NotSupported,
        Unknown
    }

    public class OsEnvironmentInfo
    {
        public string FriendlyName { get; set; }
        public string Edition { get; set; }
        public int MajorVersion { get; set; }
        public int MinorVersion { get; set; }
        public int BuildNumber { get; set; }
        public string DisplayVersion { get; set; }
        public bool Is64BitOperatingSystem { get; set; }
        public bool Is64BitProcess { get; set; }
        public string OsArchitecture => Is64BitOperatingSystem ? "x64" : "x86";
        public string ProcessArchitecture => Is64BitProcess ? "x64" : "x86";
        public string DotNetFrameworkVersion { get; set; }
        public bool IsAdministrator { get; set; }
        public FeatureSupportStatus SecureBootStatus { get; set; }
        public FeatureSupportStatus HvciStatus { get; set; }
        public string ComputerManufacturer { get; set; }
        public string ComputerModel { get; set; }
        public string CpuName { get; set; }
        public int CpuCores { get; set; }
        public double TotalRamGb { get; set; }
        public bool IsSupportedOs { get; set; }
        public string CompatibilityNotes { get; set; }

        /// <summary>
        /// DriverPack Usable.system key, e.g. "10.0x64", "6.1x64".
        /// Windows 11 reports Major=10, Minor=0, Build>=22000 and maps to 10.0x64.
        /// </summary>
        public string DriverPackSystemKey => $"{MajorVersion}.{MinorVersion}{(Is64BitOperatingSystem ? "x64" : "x86")}";

        /// <summary>
        /// DriverPack Sections.build filter value (DriverSelector.getBuild).
        /// </summary>
        public int DriverPackBuildFilter => (MajorVersion == 10 && BuildNumber >= 14310) ? BuildNumber : 0;
    }
}
