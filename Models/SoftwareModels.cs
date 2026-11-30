using System;
using System.Collections.Generic;
using System.Linq;

namespace NextDriverFinder.Models
{
    public class SoftwarePackage
    {
        public static readonly string[] AvailableOsOptions = new[]
        {
            "Any OS", "Windows 7", "Windows 8/8.1", "Windows 10", "Windows 11"
        };

        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Publisher { get; set; }
        public string Category { get; set; }
        public string Architecture { get; set; }
        public string FileName { get; set; }
        public string PackagePath { get; set; }
        public long FileSizeBytes { get; set; }
        public string ProposedArgs { get; set; }
        public bool IsSilentMode { get; set; }
        public bool IsInstalled { get; set; }
        public string Dependencies { get; set; }
        public List<string> SupportedOs { get; set; } = new List<string> { "Any OS" };
        public SecurityValidationResult SecurityResult { get; set; }
        public bool IsSelected { get; set; }

        public string SupportedOsDisplay => SupportedOs != null && SupportedOs.Count > 0
            ? string.Join(", ", SupportedOs)
            : "Any OS";

        public bool IsCompatibleWithOs(OsEnvironmentInfo osInfo)
        {
            if (osInfo == null || SupportedOs == null || SupportedOs.Count == 0)
                return true;
            if (SupportedOs.Any(o => string.Equals(o, "Any OS", StringComparison.OrdinalIgnoreCase)))
                return true;

            string clientOs = GetClientOsLabel(osInfo);
            return SupportedOs.Any(o => string.Equals(o, clientOs, StringComparison.OrdinalIgnoreCase));
        }

        public static string GetClientOsLabel(OsEnvironmentInfo osInfo)
        {
            if (osInfo == null) return "Any OS";
            if (osInfo.MajorVersion == 10 && osInfo.BuildNumber >= 22000) return "Windows 11";
            if (osInfo.MajorVersion == 10) return "Windows 10";
            if (osInfo.MajorVersion == 6 && (osInfo.MinorVersion == 2 || osInfo.MinorVersion == 3)) return "Windows 8/8.1";
            if (osInfo.MajorVersion == 6 && osInfo.MinorVersion == 1) return "Windows 7";
            return "Any OS";
        }

        public string FileSizeDisplay => FileSizeBytes > 0
            ? (FileSizeBytes >= 1024 * 1024 ? $"{FileSizeBytes / (1024.0 * 1024.0):F1} MB" : $"{FileSizeBytes / 1024.0:F0} KB")
            : "-";

        public string SignatureDisplay => SecurityResult != null ? SecurityResult.StatusDisplay : "Not Checked";
    }
}
