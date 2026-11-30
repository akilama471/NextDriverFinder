using System;
using System.Collections.Generic;

namespace NextDriverFinder.Models
{
    public enum MatchQuality
    {
        ExactHardwareId,
        FailoverMainId,
        CompatibleId,
        VendorDeviceId
    }

    public class DriverCandidate
    {
        public string DriverIdHex { get; set; }
        public string MatchedDeviceId { get; set; }
        public string Pack { get; set; }
        public string Directory { get; set; }
        public string InfFileName { get; set; }
        public string Version { get; set; }
        public DateTime? Date { get; set; }
        public string SectionName { get; set; }
        public int Build { get; set; }
        public int SignLevel { get; set; }
        public string SystemKey { get; set; }
        public double Rank { get; set; }
        public bool IsFailover { get; set; }
        public MatchQuality MatchQuality { get; set; }
        public int ConfidenceScore { get; set; }
        public string MatchExplanation { get; set; }
        public string Provider { get; set; }
        public List<string> AllowMarkers { get; set; } = new List<string>();
        public List<string> DisallowMarkers { get; set; } = new List<string>();
        public List<string> Resources { get; set; } = new List<string>();
        public List<DriverDependencyRef> Dependencies { get; set; } = new List<DriverDependencyRef>();
        public string ArchivePath { get; set; }
        public string ExtractedInfPath { get; set; }
        public SecurityValidationResult SecurityResult { get; set; }

        public string DisplayTitle => $"{Pack} ({Version})";
        public string DateDisplay => Date.HasValue ? Date.Value.ToString("yyyy-MM-dd") : "-";
    }

    public class DriverDependencyRef
    {
        public string Pack { get; set; }
        public string Directory { get; set; }
    }

    public class InfMetadata
    {
        public string InfPath { get; set; }
        public string Provider { get; set; }
        public string ClassName { get; set; }
        public string ClassGuid { get; set; }
        public string CatalogFile { get; set; }
        public DateTime? DriverDate { get; set; }
        public string DriverVersion { get; set; }
        public List<string> ManufacturerSections { get; set; } = new List<string>();
        public List<string> ModelSections { get; set; } = new List<string>();
        public List<string> HardwareIds { get; set; } = new List<string>();
        public bool SupportsX86 { get; set; }
        public bool SupportsX64 { get; set; }
    }
}
