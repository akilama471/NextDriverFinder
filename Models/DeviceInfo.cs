using System;
using System.Collections.Generic;

namespace NextDriverFinder.Models
{
    public enum DeviceDriverStatus
    {
        UpToDate,
        MissingDriver,
        OutdatedDriver,
        DriverError,
        Disabled,
        VirtualOrSoftware,
        NoCompatibleDriver
    }

    public class DeviceInfo
    {
        public string DeviceInstanceId { get; set; }
        public string Name { get; set; }
        public string Manufacturer { get; set; }
        public string ClassName { get; set; }
        public Guid ClassGuid { get; set; }
        public string Category { get; set; }
        public List<string> HardwareIds { get; set; } = new List<string>();
        public List<string> CompatibleIds { get; set; } = new List<string>();
        public string PrimaryHardwareId => HardwareIds.Count > 0 ? HardwareIds[0] : DeviceInstanceId;

        public bool IsPresent { get; set; }
        public int ProblemCode { get; set; }
        public string ProblemDescription { get; set; }
        public bool IsDisabled { get; set; }
        public bool IsVirtualOrSoftware { get; set; }

        public string InstalledDriverProvider { get; set; }
        public string InstalledDriverVersion { get; set; }
        public DateTime? InstalledDriverDate { get; set; }
        public string InstalledInfName { get; set; }
        public string SignatureStatusText { get; set; }

        public DeviceDriverStatus Status { get; set; }
        public DriverCandidate RecommendedDriver { get; set; }
        public List<DriverCandidate> CandidateDrivers { get; set; } = new List<DriverCandidate>();
        public string MatchExplanation { get; set; }
        public bool IsSelectedForInstall { get; set; }

        public string AvailableDriverVersion => RecommendedDriver != null ? RecommendedDriver.Version : "-";
        public string StatusDisplay
        {
            get
            {
                switch (Status)
                {
                    case DeviceDriverStatus.MissingDriver: return "Missing Driver";
                    case DeviceDriverStatus.OutdatedDriver: return "Outdated";
                    case DeviceDriverStatus.DriverError: return $"Error (Code {ProblemCode})";
                    case DeviceDriverStatus.Disabled: return "Disabled";
                    case DeviceDriverStatus.VirtualOrSoftware: return "Virtual / Software";
                    case DeviceDriverStatus.NoCompatibleDriver: return "No Offline Match";
                    default: return "Installed";
                }
            }
        }
    }
}
