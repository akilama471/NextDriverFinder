using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Newtonsoft.Json;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class SoftwareIndexService
    {
        private readonly DriverIndexService _driverIndex;
        private readonly SecurityValidationService _security;

        public SoftwareIndexService(DriverIndexService driverIndex, SecurityValidationService security)
        {
            _driverIndex = driverIndex;
            _security = security;
        }

        public string GetDatabasePath(string repositoryRoot)
        {
            return Path.Combine(repositoryRoot ?? string.Empty, "index", "software.sqlite");
        }

        public string GetProgramsDirectory(string repositoryRoot)
        {
            return _driverIndex.ResolveSoftwareFolder(repositoryRoot);
        }

        public bool IsInsideProgramsDirectory(string repositoryRoot, string filePath)
        {
            if (string.IsNullOrWhiteSpace(repositoryRoot) || string.IsNullOrWhiteSpace(filePath))
                return false;

            string programsDir = GetProgramsDirectory(repositoryRoot);
            if (string.IsNullOrWhiteSpace(programsDir)) return false;

            string canonicalDir = Path.GetFullPath(programsDir);
            if (!canonicalDir.EndsWith(Path.DirectorySeparatorChar.ToString()))
                canonicalDir += Path.DirectorySeparatorChar;

            string canonicalFile = Path.GetFullPath(filePath);
            string ext = Path.GetExtension(canonicalFile).ToLowerInvariant();
            bool validExt = ext == ".exe" || ext == ".msi";

            return validExt && canonicalFile.StartsWith(canonicalDir, StringComparison.OrdinalIgnoreCase);
        }

        public Task<List<SoftwarePackage>> LoadOrCreateAsync(
            string repositoryRoot,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                string dbPath = GetDatabasePath(repositoryRoot);
                if (!File.Exists(dbPath))
                {
                    return RebuildDatabaseInternal(repositoryRoot, cancellationToken);
                }

                try
                {
                    var existing = ReadFromDatabaseInternal(repositoryRoot, dbPath, cancellationToken);
                    if (existing.Count == 0 && HasAnyProgramFiles(repositoryRoot))
                    {
                        LoggingService.Instance.Warn("SoftwareDB", "software.sqlite has 0 entries while programs directory has files; rebuilding.");
                        return RebuildDatabaseInternal(repositoryRoot, cancellationToken);
                    }
                    return existing;
                }
                catch (Exception ex)
                {
                    LoggingService.Instance.Warn("SoftwareDB", $"Failed to read software.sqlite, recreating: {ex.Message}");
                    return RebuildDatabaseInternal(repositoryRoot, cancellationToken);
                }
            }, cancellationToken);
        }

        public Task<List<SoftwarePackage>> RebuildDatabaseAsync(
            string repositoryRoot,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() => RebuildDatabaseInternal(repositoryRoot, cancellationToken), cancellationToken);
        }

        public void AddOrUpdateProgram(string repositoryRoot, SoftwarePackage pkg)
        {
            if (pkg == null) throw new ArgumentNullException(nameof(pkg));
            if (!IsInsideProgramsDirectory(repositoryRoot, pkg.PackagePath))
                throw new InvalidOperationException("Only .exe or .msi files inside the 'programs' directory can be added.");

            if (!File.Exists(pkg.PackagePath))
                throw new FileNotFoundException("Program executable not found.", pkg.PackagePath);

            string dbPath = GetDatabasePath(repositoryRoot);
            EnsureDatabaseSchema(dbPath);

            string sha256 = SecurityValidationService.ComputeSha256(pkg.PackagePath);
            using (var conn = OpenConnection(dbPath))
            using (var cmd = conn.CreateCommand())
            {
                UpsertRow(cmd, pkg, sha256);
            }

            LoggingService.Instance.Info("SoftwareDB", $"Added/updated program '{pkg.Name}' ({pkg.PackagePath}) in software.sqlite.");
        }

        private List<SoftwarePackage> RebuildDatabaseInternal(string repositoryRoot, CancellationToken cancellationToken)
        {
            string dbPath = GetDatabasePath(repositoryRoot);
            string programsDir = GetProgramsDirectory(repositoryRoot);

            if (File.Exists(dbPath))
                File.Delete(dbPath);

            EnsureDatabaseSchema(dbPath);

            var scanned = new List<SoftwarePackage>();
            if (string.IsNullOrWhiteSpace(programsDir) || !Directory.Exists(programsDir))
                return scanned;

            var files = Directory.EnumerateFiles(programsDir, "*.*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".exe" || ext == ".msi";
                })
                .ToList();

            using (var conn = OpenConnection(dbPath))
            using (var tx = conn.BeginTransaction())
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                foreach (var filePath in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var pkg = InspectProgramFile(filePath);
                        string sha = SecurityValidationService.ComputeSha256(filePath);
                        UpsertRow(cmd, pkg, sha);
                        scanned.Add(pkg);
                    }
                    catch (Exception ex)
                    {
                        LoggingService.Instance.Warn("SoftwareDB", $"Skipped '{filePath}' during index: {ex.Message}");
                    }
                }
                tx.Commit();
            }

            LoggingService.Instance.Info("SoftwareDB", $"Created software.sqlite with {scanned.Count} programs from '{programsDir}'.");
            return scanned.OrderBy(p => p.Name).ToList();
        }

        private List<SoftwarePackage> ReadFromDatabaseInternal(string repositoryRoot, string dbPath, CancellationToken cancellationToken)
        {
            EnsureDatabaseSchema(dbPath);
            var list = new List<SoftwarePackage>();
            using (var conn = OpenConnection(dbPath))
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
SELECT Id, Name, Version, Publisher, Category, Architecture, FileName, ExecutablePath, FileSizeBytes, ProposedArgs, IsSilentMode, SupportedOs
FROM SoftwarePrograms
ORDER BY Name;";

                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string exePath = reader["ExecutablePath"]?.ToString() ?? string.Empty;
                        if (!IsInsideProgramsDirectory(repositoryRoot, exePath) || !File.Exists(exePath))
                            continue;

                        var sec = _security.ValidateExecutableQuick(exePath);
                        string name = reader["Name"]?.ToString() ?? Path.GetFileNameWithoutExtension(exePath);
                        string fileStem = Path.GetFileNameWithoutExtension(exePath);

                        list.Add(new SoftwarePackage
                        {
                            Id = reader["Id"]?.ToString() ?? Path.GetFileName(exePath),
                            Name = name,
                            Version = reader["Version"]?.ToString() ?? "-",
                            Publisher = reader["Publisher"]?.ToString() ?? "Unknown",
                            Category = reader["Category"]?.ToString() ?? "Utilities",
                            Architecture = reader["Architecture"]?.ToString() ?? "x86 / Any",
                            FileName = reader["FileName"]?.ToString() ?? Path.GetFileName(exePath),
                            PackagePath = exePath,
                            FileSizeBytes = reader["FileSizeBytes"] != DBNull.Value ? Convert.ToInt64(reader["FileSizeBytes"]) : new FileInfo(exePath).Length,
                            ProposedArgs = reader["ProposedArgs"]?.ToString() ?? string.Empty,
                            IsSilentMode = reader["IsSilentMode"] != DBNull.Value && Convert.ToInt32(reader["IsSilentMode"]) == 1,
                            SupportedOs = ParseSupportedOs(reader["SupportedOs"]?.ToString()),
                            IsInstalled = IsSoftwareInstalled(name, fileStem),
                            SecurityResult = sec,
                            IsSelected = false
                        });
                    }
                }
            }

            LoggingService.Instance.Info("SoftwareDB", $"Loaded {list.Count} programs from '{dbPath}'.");
            return list;
        }

        public SoftwarePackage InspectProgramFile(string filePath)
        {
            var fi = new FileInfo(filePath);
            var verInfo = FileVersionInfo.GetVersionInfo(filePath);
            var sec = _security.ValidateExecutableQuick(filePath);

            string name = !string.IsNullOrWhiteSpace(verInfo.ProductName)
                ? verInfo.ProductName.Trim()
                : Path.GetFileNameWithoutExtension(filePath);

            string publisher = !string.IsNullOrWhiteSpace(sec.Publisher)
                ? sec.Publisher
                : (!string.IsNullOrWhiteSpace(verInfo.CompanyName) ? verInfo.CompanyName.Trim() : "Unknown");

            string proposedArgs = InferSafeDefaultArgs(fi.Name);

            return new SoftwarePackage
            {
                Id = fi.Name,
                Name = name,
                Version = verInfo.ProductVersion ?? verInfo.FileVersion ?? "-",
                Publisher = publisher,
                Category = InferCategory(fi.Name),
                Architecture = fi.Name.IndexOf("64", StringComparison.OrdinalIgnoreCase) >= 0 ? "x64" : "x86 / Any",
                FileName = fi.Name,
                PackagePath = filePath,
                FileSizeBytes = fi.Length,
                ProposedArgs = proposedArgs,
                IsSilentMode = !string.IsNullOrEmpty(proposedArgs),
                SupportedOs = InferSupportedOs(fi.Name),
                IsInstalled = IsSoftwareInstalled(name, Path.GetFileNameWithoutExtension(fi.Name)),
                SecurityResult = sec,
                IsSelected = false
            };
        }

        private static void EnsureDatabaseSchema(string dbPath)
        {
            string dir = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using (var conn = OpenConnection(dbPath))
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS SoftwarePrograms (
    Id TEXT PRIMARY KEY,
    Name TEXT NOT NULL,
    Version TEXT,
    Publisher TEXT,
    Category TEXT,
    Architecture TEXT,
    FileName TEXT NOT NULL,
    ExecutablePath TEXT NOT NULL UNIQUE,
    FileSizeBytes INTEGER DEFAULT 0,
    ProposedArgs TEXT,
    IsSilentMode INTEGER DEFAULT 0,
    SupportedOs TEXT DEFAULT '[""Any OS""]',
    Sha256 TEXT,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);";
                cmd.ExecuteNonQuery();

                try
                {
                    cmd.CommandText = @"ALTER TABLE SoftwarePrograms ADD COLUMN SupportedOs TEXT DEFAULT '[""Any OS""]';";
                    cmd.ExecuteNonQuery();
                }
                catch { /* Column already exists */ }
            }
        }

        private static void UpsertRow(SQLiteCommand cmd, SoftwarePackage pkg, string sha256)
        {
            cmd.Parameters.Clear();
            cmd.CommandText = @"
INSERT INTO SoftwarePrograms
    (Id, Name, Version, Publisher, Category, Architecture, FileName, ExecutablePath, FileSizeBytes, ProposedArgs, IsSilentMode, SupportedOs, Sha256, CreatedAt, UpdatedAt)
VALUES
    (@id, @name, @ver, @pub, @cat, @arch, @fname, @path, @size, @args, @silent, @os, @sha, @now, @now)
ON CONFLICT(ExecutablePath) DO UPDATE SET
    Name = excluded.Name,
    Version = excluded.Version,
    Publisher = excluded.Publisher,
    Category = excluded.Category,
    Architecture = excluded.Architecture,
    FileName = excluded.FileName,
    FileSizeBytes = excluded.FileSizeBytes,
    ProposedArgs = excluded.ProposedArgs,
    IsSilentMode = excluded.IsSilentMode,
    SupportedOs = excluded.SupportedOs,
    Sha256 = excluded.Sha256,
    UpdatedAt = excluded.UpdatedAt;";

            cmd.Parameters.AddWithValue("@id", pkg.Id ?? pkg.FileName);
            cmd.Parameters.AddWithValue("@name", pkg.Name ?? pkg.FileName);
            cmd.Parameters.AddWithValue("@ver", pkg.Version ?? "-");
            cmd.Parameters.AddWithValue("@pub", pkg.Publisher ?? "Unknown");
            cmd.Parameters.AddWithValue("@cat", pkg.Category ?? "Utilities");
            cmd.Parameters.AddWithValue("@arch", pkg.Architecture ?? "x86 / Any");
            cmd.Parameters.AddWithValue("@fname", pkg.FileName ?? Path.GetFileName(pkg.PackagePath));
            cmd.Parameters.AddWithValue("@path", pkg.PackagePath);
            cmd.Parameters.AddWithValue("@size", pkg.FileSizeBytes);
            cmd.Parameters.AddWithValue("@args", pkg.ProposedArgs ?? string.Empty);
            cmd.Parameters.AddWithValue("@silent", pkg.IsSilentMode ? 1 : 0);
            cmd.Parameters.AddWithValue("@os", JsonConvert.SerializeObject(pkg.SupportedOs != null && pkg.SupportedOs.Count > 0 ? pkg.SupportedOs : new List<string> { "Any OS" }));
            cmd.Parameters.AddWithValue("@sha", sha256 ?? string.Empty);
            cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        private static List<string> ParseSupportedOs(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<string> { "Any OS" };
            try
            {
                var list = JsonConvert.DeserializeObject<List<string>>(json);
                return list != null && list.Count > 0 ? list : new List<string> { "Any OS" };
            }
            catch
            {
                return new List<string> { "Any OS" };
            }
        }

        private static List<string> InferSupportedOs(string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (lower.Contains("win7") || lower.Contains("_7."))
                return new List<string> { "Windows 7" };
            return new List<string> { "Any OS" };
        }

        private bool HasAnyProgramFiles(string repositoryRoot)
        {
            string programsDir = GetProgramsDirectory(repositoryRoot);
            if (string.IsNullOrWhiteSpace(programsDir) || !Directory.Exists(programsDir))
                return false;
            return Directory.EnumerateFiles(programsDir, "*.*", SearchOption.AllDirectories)
                .Any(f =>
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    return ext == ".exe" || ext == ".msi";
                });
        }

        private static SQLiteConnection OpenConnection(string dbPath)
        {
            var conn = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            conn.Open();
            return conn;
        }

        private static string InferSafeDefaultArgs(string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (lower.EndsWith(".msi")) return "/qn /norestart";
            if (lower.Contains("k-lite") || lower.Contains("backupper")) return "/VERYSILENT /NORESTART /SUPPRESSMSGBOXES";
            if (lower.Contains("7-zip") || lower.Contains("firefox") || lower.Contains("potplayer") || lower.Contains("teamviewer") || lower.Contains("winrar")) return "/S";
            if (lower.Contains("runtimepack")) return "-s";
            return string.Empty;
        }

        private static string InferCategory(string fileName)
        {
            string lower = fileName.ToLowerInvariant();
            if (lower.Contains("dotnet") || lower.Contains("visualc") || lower.Contains("directx") || lower.Contains("runtime") || lower.Contains("physx"))
                return "System Runtimes";
            if (lower.Contains("7-zip") || lower.Contains("winrar"))
                return "Archivers";
            if (lower.Contains("firefox") || lower.Contains("opera") || lower.Contains("chrone") || lower.Contains("slimjet"))
                return "Browsers";
            if (lower.Contains("potplayer") || lower.Contains("aimp") || lower.Contains("k-lite") || lower.Contains("samcodecs"))
                return "Multimedia";
            return "Utilities";
        }

        private static bool IsSoftwareInstalled(string displayName, string fileStem)
        {
            var roots = new[]
            {
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                Tuple.Create(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
            };

            foreach (var root in roots)
            {
                try
                {
                    using (var key = root.Item1.OpenSubKey(root.Item2))
                    {
                        if (key == null) continue;
                        foreach (var subName in key.GetSubKeyNames())
                        {
                            using (var sub = key.OpenSubKey(subName))
                            {
                                string regName = sub?.GetValue("DisplayName") as string;
                                if (string.IsNullOrWhiteSpace(regName)) continue;
                                if ((!string.IsNullOrWhiteSpace(displayName) && regName.IndexOf(displayName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    (!string.IsNullOrWhiteSpace(fileStem) && fileStem.Length >= 4 && regName.IndexOf(fileStem, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            return false;
        }
    }
}
