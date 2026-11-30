namespace NextDriverFinder.Models
{
    public class SoftwarePackage
    {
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
        public SecurityValidationResult SecurityResult { get; set; }
        public bool IsSelected { get; set; }

        public string FileSizeDisplay => FileSizeBytes > 0
            ? (FileSizeBytes >= 1024 * 1024 ? $"{FileSizeBytes / (1024.0 * 1024.0):F1} MB" : $"{FileSizeBytes / 1024.0:F0} KB")
            : "-";

        public string SignatureDisplay => SecurityResult != null ? SecurityResult.StatusDisplay : "Not Checked";
    }
}
