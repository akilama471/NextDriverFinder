using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;
using NextDriverFinder.Services;

namespace NextDriverFinder.Tests
{
    [TestClass]
    public class CoreAndSecurityTests
    {
        private string _tempDir;

        [TestInitialize]
        public void Setup()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "NdfTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        [TestMethod]
        public void HardwareIdParser_NormalizesPciAndAcpiCorrectly()
        {
            var pci = HardwareIdParser.Parse(@"pci\ven_8086&dev_a370&subsys_12345678&rev_10");
            Assert.AreEqual(@"PCI\VEN_8086&DEV_A370&SUBSYS_12345678&REV_10", pci.NormalizedId);
            Assert.AreEqual(@"PCI\VEN_8086&DEV_A370", pci.MainId);

            var acpi = HardwareIdParser.Parse(@"ACPI\VEN_INT&DEV_3470");
            Assert.AreEqual(@"ACPI\INT3470", acpi.NormalizedId);
            Assert.AreEqual(@"ACPI\INT3470", acpi.MainId);

            var star = HardwareIdParser.Parse(@"*PNP0C02");
            Assert.AreEqual(@"ACPI\PNP0C02", star.NormalizedId);
        }

        [TestMethod]
        public void InfParser_ExtractsVersionCatalogAndModels()
        {
            string infPath = Path.Combine(_tempDir, "testdrv.inf");
            File.WriteAllText(infPath, @"
[Version]
Signature=""$WINDOWS NT$""
Class=Net
ClassGUID={4d36e972-e325-11ce-bfc1-08002be10318}
Provider=%Mfg%
DriverVer=05/12/2023,10.0.1.2
CatalogFile=testdrv.cat

[Manufacturer]
%Mfg%=TestModels,NTamd64,NTx86

[TestModels.NTamd64]
%DevDesc%=InstallSec, PCI\VEN_10EC&DEV_8168
");
            var parser = new InfParserService();
            var meta = parser.Parse(infPath);

            Assert.AreEqual("testdrv.cat", meta.CatalogFile);
            Assert.AreEqual("10.0.1.2", meta.DriverVersion);
            Assert.IsTrue(meta.SupportsX64);
            Assert.IsTrue(meta.SupportsX86);
            CollectionAssert.Contains(meta.HardwareIds, @"PCI\VEN_10EC&DEV_8168");
        }

        [TestMethod]
        public async Task DriverMatching_MatchesExactAndFailoverAgainstMockSqlite()
        {
            string repoRoot = Path.Combine(_tempDir, "Repo");
            string indexDir = Path.Combine(repoRoot, "index");
            string driversDir = Path.Combine(repoRoot, "drivers");
            Directory.CreateDirectory(indexDir);
            Directory.CreateDirectory(driversDir);

            // Create dummy pack archive file so File.Exists(ArchivePath) passes
            File.WriteAllText(Path.Combine(driversDir, "DP_LAN_Test.7z"), "dummy");

            string dbPath = Path.Combine(indexDir, "db.sqlite");
            using (var conn = new SQLiteConnection($"Data Source={dbPath};Version=3;"))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
CREATE TABLE Devices (id BLOB PRIMARY KEY, deviceId TEXT, mainId TEXT, manufacturer TEXT, class TEXT, name TEXT, popularity INTEGER, createdAt DATETIME, updatedAt DATETIME, vendorId TEXT);
CREATE TABLE Drivers (id BLOB PRIMARY KEY, version TEXT, date DATETIME, type TEXT, pack TEXT, directory TEXT, inf TEXT, allow TEXT, disallow TEXT, installationHooks TEXT, dependencies TEXT, resources TEXT, createdAt DATETIME, updatedAt DATETIME);
CREATE TABLE Sections (id BLOB PRIMARY KEY, build INTEGER, sign INTEGER, name TEXT, createdAt DATETIME, updatedAt DATETIME, driverId BLOB);
CREATE TABLE Usable (deviceId BLOB, sectionId BLOB, system TEXT, stat TEXT, failoverStat TEXT, rank REAL, failoverRank REAL);

INSERT INTO Devices VALUES (X'0102', 'PCI\VEN_10EC&DEV_8168&REV_15', 'PCI\VEN_10EC&DEV_8168', 'Realtek', 'net', 'Realtek GbE', 0, '', '', 'realtek');
INSERT INTO Drivers VALUES (X'AA01', '10.68.100.2023', '2022-07-11 00:00:00.000 +00:00', 'default', 'DP_LAN_Test', 'Realtek/10x64', 'rt640x64.inf', '[]', '[]', NULL, NULL, '[]', '', '');
INSERT INTO Sections VALUES (X'BB01', 0, 2, 'Realtek.NTamd64', '', '', X'AA01');
INSERT INTO Usable VALUES (X'0102', X'BB01', '10.0x64', NULL, NULL, 3.0, 3.0);
";
                    cmd.ExecuteNonQuery();
                }
            }

            var devices = new List<DeviceInfo>
            {
                new DeviceInfo
                {
                    Name = "Realtek PCIe GbE Family Controller",
                    HardwareIds = new List<string> { @"PCI\VEN_10EC&DEV_8168&SUBSYS_9999" },
                    Status = DeviceDriverStatus.MissingDriver
                }
            };

            var osInfo = new OsEnvironmentInfo { MajorVersion = 10, MinorVersion = 0, BuildNumber = 19045, Is64BitOperatingSystem = true };
            var matcher = new DriverMatchingService(new DriverIndexService());
            await matcher.MatchDevicesAsync(devices, osInfo, repoRoot);

            Assert.IsNotNull(devices[0].RecommendedDriver);
            Assert.AreEqual("DP_LAN_Test", devices[0].RecommendedDriver.Pack);
            Assert.AreEqual(MatchQuality.FailoverMainId, devices[0].RecommendedDriver.MatchQuality);
        }

        [TestMethod]
        public void SoftwareManager_AllowlistRejectsArbitraryArguments()
        {
            var svc = new SoftwareManagerService(new DriverIndexService(), new SecurityValidationService());
            var allowlist = new[] { "/S", "/VERYSILENT", "/NORESTART" };

            Assert.IsTrue(svc.AreArgumentsAllowed("/VERYSILENT /NORESTART", allowlist));
            Assert.IsFalse(svc.AreArgumentsAllowed("--partner 129773 /quiet", allowlist));
            Assert.IsFalse(svc.AreArgumentsAllowed("/S && calc.exe", allowlist));
        }

        [TestMethod]
        public void SecurityValidation_BlocksMissingCatalogAndComputesSha256()
        {
            string infPath = Path.Combine(_tempDir, "unsigned.inf");
            File.WriteAllText(infPath, "[Version]\nProvider=Test\n");

            string sha = SecurityValidationService.ComputeSha256(infPath);
            Assert.AreEqual(64, sha.Length);

            var sec = new SecurityValidationService();
            var res = sec.ValidateDriverPackage(_tempDir, "unsigned.inf", new InfMetadata { SupportsX64 = true }, new OsEnvironmentInfo { Is64BitOperatingSystem = true });
            Assert.IsFalse(res.IsEligibleForInstall);
            Assert.AreEqual(TrustStatus.MissingCatalog, res.Status);
        }

        [TestMethod]
        public async Task ArchiveService_BlocksPathTraversalZipEntry()
        {
            string zipPath = Path.Combine(_tempDir, "evil.zip");
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../../escaped.txt");
                using (var sw = new StreamWriter(entry.Open(), Encoding.UTF8))
                    sw.Write("evil");
            }

            var svc = new ArchiveService();
            string extractDir = Path.Combine(_tempDir, "out");
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => svc.ExtractSafeAsync(zipPath, extractDir));
        }

        [TestMethod]
        public void OsDetection_DetectsCurrentWindowsEnvironment()
        {
            var svc = new OsDetectionService();
            var info = svc.Detect();
            Assert.IsTrue(info.MajorVersion >= 6);
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.FriendlyName));
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.DriverPackSystemKey));
        }

        [TestMethod]
        public async Task RealDriverPack_HardwareScanAndMatch_SucceedsWithoutException()
        {
            if (!Directory.Exists(@"D:\DriverPack\index"))
                Assert.Inconclusive("D:\\DriverPack not present.");

            var osInfo = new OsDetectionService().Detect();
            var devices = await new HardwareDetectionService().ScanHardwareAsync();
            Assert.IsTrue(devices.Count > 0, "Expected at least 1 hardware device.");

            var matcher = new DriverMatchingService(new DriverIndexService());
            await matcher.MatchDevicesAsync(devices, osInfo, @"D:\DriverPack");
        }

        [TestMethod]
        public async Task SoftwareIndex_AutoCreatesReadsAndEnforcesProgramsDir()
        {
            string repoRoot = Path.Combine(_tempDir, "SwRepo");
            string programsDir = Path.Combine(repoRoot, "programs");
            Directory.CreateDirectory(programsDir);

            string dummyExe = Path.Combine(programsDir, "MyTool.exe");
            string dummyMsi = Path.Combine(programsDir, "MySetup.msi");
            File.WriteAllText(dummyExe, "dummy exe");
            File.WriteAllText(dummyMsi, "dummy msi");

            var svc = new SoftwareIndexService(new DriverIndexService(), new SecurityValidationService());
            var loaded = await svc.LoadOrCreateAsync(repoRoot);

            string dbPath = Path.Combine(repoRoot, "index", "software.sqlite");
            Assert.IsTrue(File.Exists(dbPath), "software.sqlite should be auto-created in index/.");
            Assert.AreEqual(2, loaded.Count);

            // Second load reads from existing software.sqlite
            var loadedAgain = await svc.LoadOrCreateAsync(repoRoot);
            Assert.AreEqual(2, loadedAgain.Count);

            // Empty software.sqlite self-heals when programs/ has files
            using (var conn = new SQLiteConnection($"Data Source={dbPath};Version=3;"))
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("DELETE FROM SoftwarePrograms;", conn))
                    cmd.ExecuteNonQuery();
            }
            var healed = await svc.LoadOrCreateAsync(repoRoot);
            Assert.AreEqual(2, healed.Count);

            // Adding a file outside programs/ must be rejected
            string outsideExe = Path.Combine(_tempDir, "Outside.exe");
            File.WriteAllText(outsideExe, "outside");
            Assert.ThrowsException<InvalidOperationException>(() =>
                svc.AddOrUpdateProgram(repoRoot, new SoftwarePackage { Name = "Outside", FileName = "Outside.exe", PackagePath = outsideExe }));

            // Multi-OS compatibility and record editing
            var pkgToEdit = healed[0];
            pkgToEdit.Name = "UpdatedTool";
            pkgToEdit.SupportedOs = new List<string> { "Windows 10", "Windows 11" };
            svc.AddOrUpdateProgram(repoRoot, pkgToEdit);

            var afterEdit = await svc.LoadOrCreateAsync(repoRoot);
            var edited = afterEdit.Find(p => p.PackagePath == pkgToEdit.PackagePath);
            Assert.IsNotNull(edited);
            Assert.AreEqual("UpdatedTool", edited.Name);
            Assert.IsTrue(edited.IsCompatibleWithOs(new OsEnvironmentInfo { MajorVersion = 10, BuildNumber = 19045 }));
            Assert.IsTrue(edited.IsCompatibleWithOs(new OsEnvironmentInfo { MajorVersion = 10, BuildNumber = 22621 }));
            Assert.IsFalse(edited.IsCompatibleWithOs(new OsEnvironmentInfo { MajorVersion = 6, MinorVersion = 1, BuildNumber = 7601 }));
        }

        [TestMethod]
        public async Task RealDriverPack_SoftwareLoadOrCreate_DoesNotThrow()
        {
            if (!Directory.Exists(@"D:\DriverPack\programs"))
                Assert.Inconclusive("D:\\DriverPack\\programs not present.");

            var svc = new SoftwareIndexService(new DriverIndexService(), new SecurityValidationService());
            var list = await svc.LoadOrCreateAsync(@"D:\DriverPack");
            Assert.IsTrue(list.Count > 0, $"Expected > 0 programs, got {list.Count}");
        }
    }
}
