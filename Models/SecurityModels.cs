using System.Collections.Generic;

namespace NextDriverFinder.Models
{
    public enum TrustStatus
    {
        TrustedMicrosoft,
        TrustedOem,
        InvalidSignature,
        Unsigned,
        RevokedCertificate,
        ExpiredCertificate,
        UntrustedCertificateChain,
        MissingCatalog,
        CatalogMismatch,
        Unknown
    }

    public class SecurityValidationResult
    {
        public TrustStatus Status { get; set; }
        public bool IsEligibleForInstall { get; set; }
        public string Publisher { get; set; }
        public string Issuer { get; set; }
        public string Thumbprint { get; set; }
        public string Sha256 { get; set; }
        public bool CatalogVerified { get; set; }
        public int VerifiedMemberFiles { get; set; }
        public string Summary { get; set; }
        public List<string> Warnings { get; set; } = new List<string>();

        public string StatusDisplay
        {
            get
            {
                switch (Status)
                {
                    case TrustStatus.TrustedMicrosoft: return "Trusted (Microsoft)";
                    case TrustStatus.TrustedOem: return "Trusted (OEM Signed)";
                    case TrustStatus.InvalidSignature: return "Invalid Signature (Blocked)";
                    case TrustStatus.Unsigned: return "Unsigned (Blocked)";
                    case TrustStatus.RevokedCertificate: return "Revoked Certificate (Blocked)";
                    case TrustStatus.ExpiredCertificate: return "Expired Certificate (Blocked)";
                    case TrustStatus.UntrustedCertificateChain: return "Untrusted Chain (Blocked)";
                    case TrustStatus.MissingCatalog: return "Missing Catalog (Blocked)";
                    case TrustStatus.CatalogMismatch: return "Catalog Mismatch (Blocked)";
                    default: return "Unknown (Review Required)";
                }
            }
        }
    }
}
