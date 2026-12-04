using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;
using TrustStatus = NextDriverFinder.Models.TrustStatus;

namespace NextDriverFinder.Services
{
    public class SecurityValidationService
    {
        private static readonly Guid DriverActionVerifyGuid = new Guid("F750E6C3-38EE-11D1-85E5-00C04FC295EE");

        public SecurityValidationResult ValidateExecutable(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return new SecurityValidationResult
                {
                    Status = TrustStatus.Unknown,
                    IsEligibleForInstall = false,
                    Summary = "File not found."
                };
            }

            var result = VerifyAuthenticodeFile(filePath, checkRevocationOnline: true);
            result.Sha256 = ComputeSha256(filePath);
            return result;
        }

        public SecurityValidationResult ValidateExecutableQuick(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return new SecurityValidationResult
                {
                    Status = TrustStatus.Unknown,
                    IsEligibleForInstall = false,
                    Summary = "File not found."
                };
            }

            return VerifyAuthenticodeFile(filePath, checkRevocationOnline: false);
        }

        public SecurityValidationResult ValidateDriverPackage(string extractedDriverDir, string infFileName, InfMetadata infMeta, OsEnvironmentInfo osInfo)
        {
            var result = new SecurityValidationResult();

            string infPath = Path.Combine(extractedDriverDir, infFileName);
            if (!File.Exists(infPath))
            {
                result.Status = TrustStatus.Unknown;
                result.IsEligibleForInstall = false;
                result.Summary = $"INF file missing: {infFileName}";
                return result;
            }

            result.Sha256 = ComputeSha256(infPath);

            // Architecture check
            if (infMeta != null)
            {
                if (osInfo.Is64BitOperatingSystem && !infMeta.SupportsX64 && infMeta.SupportsX86)
                {
                    result.Status = TrustStatus.Unknown;
                    result.IsEligibleForInstall = false;
                    result.Warnings.Add("INF targets x86 only on an x64 operating system.");
                    result.Summary = "Architecture mismatch (x86 INF on x64 OS).";
                    return result;
                }
            }

            string catFileName = infMeta?.CatalogFile;
            if (string.IsNullOrWhiteSpace(catFileName))
            {
                // Fallback: look for any .cat file in extractedDriverDir
                var catFiles = Directory.GetFiles(extractedDriverDir, "*.cat", SearchOption.TopDirectoryOnly);
                if (catFiles.Length == 0)
                {
                    result.Status = TrustStatus.MissingCatalog;
                    result.IsEligibleForInstall = false;
                    result.Summary = "No .cat catalog file found in driver package.";
                    return result;
                }
                catFileName = Path.GetFileName(catFiles[0]);
            }

            string catPath = Path.Combine(extractedDriverDir, catFileName);
            if (!File.Exists(catPath))
            {
                result.Status = TrustStatus.MissingCatalog;
                result.IsEligibleForInstall = false;
                result.Summary = $"Referenced catalog '{catFileName}' not found.";
                return result;
            }

            // 1. Verify the .cat file's Authenticode signature
            var catTrust = VerifyAuthenticodeFile(catPath, checkRevocationOnline: true);
            result.Status = catTrust.Status;
            result.Publisher = catTrust.Publisher;
            result.Issuer = catTrust.Issuer;
            result.Thumbprint = catTrust.Thumbprint;

            if (!catTrust.IsEligibleForInstall)
            {
                result.IsEligibleForInstall = false;
                result.Summary = $"Catalog signature failed: {catTrust.Summary}";
                return result;
            }

            // 2. Verify that the INF and all .sys/.dll binaries in the package directory belong to the signed catalog
            var packageFiles = Directory.EnumerateFiles(extractedDriverDir, "*.*", SearchOption.TopDirectoryOnly)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".inf" || ext == ".sys" || ext == ".dll";
                })
                .ToList();

            int verifiedCount = 0;
            foreach (var memberFile in packageFiles)
            {
                if (!VerifyFileAgainstCatalog(memberFile, catPath))
                {
                    result.Status = TrustStatus.CatalogMismatch;
                    result.IsEligibleForInstall = false;
                    result.CatalogVerified = false;
                    result.Summary = $"File '{Path.GetFileName(memberFile)}' failed catalog membership/hash verification.";
                    LoggingService.Instance.Security("Security", result.Summary);
                    return result;
                }
                verifiedCount++;
            }

            result.CatalogVerified = true;
            result.VerifiedMemberFiles = verifiedCount;
            result.IsEligibleForInstall = true;
            result.Summary = $"Verified catalog ({catFileName}) and {verifiedCount} package file(s). Publisher: {result.Publisher}";
            return result;
        }

        private SecurityValidationResult VerifyAuthenticodeFile(string filePath, bool checkRevocationOnline = true)
        {
            var result = new SecurityValidationResult();

            var fileInfo = new NativeMethods.WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf(typeof(NativeMethods.WINTRUST_FILE_INFO)),
                pcwszFilePath = filePath,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };

            IntPtr pFileInfo = Marshal.AllocHGlobal(Marshal.SizeOf(fileInfo));
            IntPtr pTrustData = IntPtr.Zero;
            try
            {
                Marshal.StructureToPtr(fileInfo, pFileInfo, false);

                var trustData = new NativeMethods.WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf(typeof(NativeMethods.WINTRUST_DATA)),
                    dwUIChoice = NativeMethods.WTD_UI_NONE,
                    fdwRevocationChecks = checkRevocationOnline ? NativeMethods.WTD_REVOKE_WHOLECHAIN : 0,
                    dwUnionChoice = NativeMethods.WTD_CHOICE_FILE,
                    pInfoStruct = pFileInfo,
                    dwStateAction = NativeMethods.WTD_STATEACTION_VERIFY,
                    dwProvFlags = NativeMethods.WTD_SAFER_FLAG | (checkRevocationOnline ? 0u : 0x00001000u) // WTD_CACHE_ONLY_URL_RETRIEVAL
                };

                pTrustData = Marshal.AllocHGlobal(Marshal.SizeOf(trustData));
                Marshal.StructureToPtr(trustData, pTrustData, false);

                int hr = NativeMethods.WinVerifyTrust(IntPtr.Zero, NativeMethods.WINTRUST_ACTION_GENERIC_VERIFY_V2, pTrustData);

                // Close state
                trustData.dwStateAction = NativeMethods.WTD_STATEACTION_CLOSE;
                Marshal.StructureToPtr(trustData, pTrustData, false);
                NativeMethods.WinVerifyTrust(IntPtr.Zero, NativeMethods.WINTRUST_ACTION_GENERIC_VERIFY_V2, pTrustData);

                ExtractCertificateInfo(filePath, result);
                MapWinVerifyTrustResult(hr, result);
            }
            catch (Exception ex)
            {
                result.Status = TrustStatus.Unknown;
                result.IsEligibleForInstall = false;
                result.Summary = $"Verification exception: {ex.Message}";
            }
            finally
            {
                if (pTrustData != IntPtr.Zero) Marshal.FreeHGlobal(pTrustData);
                Marshal.FreeHGlobal(pFileInfo);
            }

            return result;
        }

        private static bool VerifyFileAgainstCatalog(string memberFilePath, string catalogFilePath)
        {
            IntPtr hCatAdmin = IntPtr.Zero;
            try
            {
                Guid subsystem = DriverActionVerifyGuid;
                if (!NativeMethods.CryptCATAdminAcquireContext(out hCatAdmin, ref subsystem, 0))
                    return false;

                using (var fs = File.OpenRead(memberFilePath))
                {
                    uint hashLen = 0;
                    NativeMethods.CryptCATAdminCalcHashFromFileHandle(fs.SafeFileHandle.DangerousGetHandle(), ref hashLen, null, 0);
                    if (hashLen == 0) return false;

                    byte[] hash = new byte[hashLen];
                    if (!NativeMethods.CryptCATAdminCalcHashFromFileHandle(fs.SafeFileHandle.DangerousGetHandle(), ref hashLen, hash, 0))
                        return false;

                    string targetCatName = Path.GetFileName(catalogFilePath);
                    IntPtr hPrevCat = IntPtr.Zero;
                    IntPtr hCatInfo = NativeMethods.CryptCATAdminEnumCatalogFromHash(hCatAdmin, hash, hashLen, 0, ref hPrevCat);

                    // First check installed system catalogs if already registered
                    while (hCatInfo != IntPtr.Zero)
                    {
                        var catInfo = new NativeMethods.CATALOG_INFO { cbStruct = (uint)Marshal.SizeOf(typeof(NativeMethods.CATALOG_INFO)) };
                        if (NativeMethods.CryptCATCatalogInfoFromContext(hCatInfo, ref catInfo, 0))
                        {
                            if (string.Equals(Path.GetFileName(catInfo.wszCatalogFile), targetCatName, StringComparison.OrdinalIgnoreCase))
                            {
                                NativeMethods.CryptCATAdminReleaseCatalogContext(hCatAdmin, hCatInfo, 0);
                                return true;
                            }
                        }
                        hPrevCat = hCatInfo;
                        hCatInfo = NativeMethods.CryptCATAdminEnumCatalogFromHash(hCatAdmin, hash, hashLen, 0, ref hPrevCat);
                    }

                    // Fallback for offline/uninstalled catalog: verify via WINTRUST_CHOICE_CATALOG with hash tag
                    string memberTag = BitConverter.ToString(hash).Replace("-", "");
                    IntPtr pHash = Marshal.AllocHGlobal((int)hashLen);
                    IntPtr pCatInfo = IntPtr.Zero;
                    IntPtr pTrustData = IntPtr.Zero;
                    try
                    {
                        Marshal.Copy(hash, 0, pHash, (int)hashLen);
                        var wtCatInfo = new NativeMethods.WINTRUST_CATALOG_INFO
                        {
                            cbStruct = (uint)Marshal.SizeOf(typeof(NativeMethods.WINTRUST_CATALOG_INFO)),
                            pcwszCatalogFilePath = catalogFilePath,
                            pcwszMemberTag = memberTag,
                            pcwszMemberFilePath = memberFilePath,
                            pbCalculatedFileHash = pHash,
                            cbCalculatedFileHash = hashLen
                        };

                        pCatInfo = Marshal.AllocHGlobal(Marshal.SizeOf(wtCatInfo));
                        Marshal.StructureToPtr(wtCatInfo, pCatInfo, false);

                        var trustData = new NativeMethods.WINTRUST_DATA
                        {
                            cbStruct = (uint)Marshal.SizeOf(typeof(NativeMethods.WINTRUST_DATA)),
                            dwUIChoice = NativeMethods.WTD_UI_NONE,
                            fdwRevocationChecks = 0,
                            dwUnionChoice = NativeMethods.WTD_CHOICE_CATALOG,
                            pInfoStruct = pCatInfo,
                            dwStateAction = NativeMethods.WTD_STATEACTION_VERIFY
                        };

                        pTrustData = Marshal.AllocHGlobal(Marshal.SizeOf(trustData));
                        Marshal.StructureToPtr(trustData, pTrustData, false);

                        int hr = NativeMethods.WinVerifyTrust(IntPtr.Zero, DriverActionVerifyGuid, pTrustData);

                        trustData.dwStateAction = NativeMethods.WTD_STATEACTION_CLOSE;
                        Marshal.StructureToPtr(trustData, pTrustData, false);
                        NativeMethods.WinVerifyTrust(IntPtr.Zero, DriverActionVerifyGuid, pTrustData);

                        return hr == 0;
                    }
                    finally
                    {
                        if (pTrustData != IntPtr.Zero) Marshal.FreeHGlobal(pTrustData);
                        if (pCatInfo != IntPtr.Zero) Marshal.FreeHGlobal(pCatInfo);
                        Marshal.FreeHGlobal(pHash);
                    }
                }
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hCatAdmin != IntPtr.Zero)
                    NativeMethods.CryptCATAdminReleaseContext(hCatAdmin, 0);
            }
        }

        private static void ExtractCertificateInfo(string filePath, SecurityValidationResult result)
        {
            try
            {
                var cert = X509Certificate.CreateFromSignedFile(filePath);
                var cert2 = new X509Certificate2(cert);
                result.Publisher = cert2.GetNameInfo(X509NameType.SimpleName, false);
                result.Issuer = cert2.GetNameInfo(X509NameType.SimpleName, true);
                result.Thumbprint = cert2.Thumbprint;
            }
            catch { }
        }

        private static void MapWinVerifyTrustResult(int hr, SecurityValidationResult result)
        {
            const int TRUST_E_NOSIGNATURE = unchecked((int)0x800B0100);
            const int TRUST_E_EXPLICIT_DISTRUST = unchecked((int)0x800B0111);
            const int TRUST_E_SUBJECT_NOT_TRUSTED = unchecked((int)0x800B0004);
            const int CERT_E_EXPIRED = unchecked((int)0x800B0101);
            const int CERT_E_REVOKED = unchecked((int)0x800B010C);
            const int CERT_E_UNTRUSTEDROOT = unchecked((int)0x800B0109);
            const int CERT_E_CHAINING = unchecked((int)0x800B010A);

            if (hr == 0)
            {
                bool isMs = !string.IsNullOrEmpty(result.Publisher) &&
                            result.Publisher.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
                result.Status = isMs ? TrustStatus.TrustedMicrosoft : TrustStatus.TrustedOem;
                result.IsEligibleForInstall = true;
                result.Summary = $"Valid signature ({result.Publisher ?? "Trusted Signer"}).";
            }
            else if (hr == TRUST_E_NOSIGNATURE)
            {
                result.Status = TrustStatus.Unsigned;
                result.IsEligibleForInstall = false;
                result.Summary = "File is not digitally signed.";
            }
            else if (hr == CERT_E_REVOKED || hr == TRUST_E_EXPLICIT_DISTRUST)
            {
                result.Status = TrustStatus.RevokedCertificate;
                result.IsEligibleForInstall = false;
                result.Summary = "Certificate is revoked or explicitly distrusted.";
            }
            else if (hr == CERT_E_EXPIRED)
            {
                result.Status = TrustStatus.ExpiredCertificate;
                result.IsEligibleForInstall = false;
                result.Summary = "Certificate has expired.";
            }
            else if (hr == CERT_E_UNTRUSTEDROOT || hr == CERT_E_CHAINING || hr == TRUST_E_SUBJECT_NOT_TRUSTED)
            {
                result.Status = TrustStatus.UntrustedCertificateChain;
                result.IsEligibleForInstall = false;
                result.Summary = "Certificate chain is not trusted.";
            }
            else
            {
                result.Status = TrustStatus.InvalidSignature;
                result.IsEligibleForInstall = false;
                result.Summary = $"Signature validation failed (0x{hr:X8}).";
            }
        }

        public static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }
    }
}
