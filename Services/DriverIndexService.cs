using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class DriverIndexService
    {
        public string ResolveSoftwareFolder(string repositoryRoot)
        {
            if (string.IsNullOrWhiteSpace(repositoryRoot)) return string.Empty;
            foreach (var candidate in new[] { "programs", "software", "softwear" })
            {
                string path = Path.Combine(repositoryRoot, candidate);
                if (Directory.Exists(path)) return path;
            }
            return Path.Combine(repositoryRoot, "programs");
        }

        public Task<RepositoryHealthInfo> InspectRepositoryAsync(string repositoryRoot, CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                var health = new RepositoryHealthInfo { RepositoryRoot = repositoryRoot };
                if (string.IsNullOrWhiteSpace(repositoryRoot) || !Directory.Exists(repositoryRoot))
                {
                    health.Exists = false;
                    health.StatusSummary = "Repository directory not found.";
                    return health;
                }

                health.Exists = true;
                health.DatabasePath = Path.Combine(repositoryRoot, "index", "db.sqlite");
                health.DriversFolderPath = Path.Combine(repositoryRoot, "drivers");
                health.SoftwareFolderPath = ResolveSoftwareFolder(repositoryRoot);

                if (Directory.Exists(health.DriversFolderPath))
                {
                    health.DriverPackArchiveCount = Directory.EnumerateFiles(health.DriversFolderPath, "*.7z", SearchOption.TopDirectoryOnly).Count();
                }

                if (Directory.Exists(health.SoftwareFolderPath))
                {
                    health.SoftwarePackageCount = Directory.EnumerateFiles(health.SoftwareFolderPath, "*.exe", SearchOption.TopDirectoryOnly).Count();
                }

                if (File.Exists(health.DatabasePath))
                {
                    health.DatabaseExists = true;
                    health.DatabaseSizeBytes = new FileInfo(health.DatabasePath).Length;

                    try
                    {
                        using (var conn = OpenReadOnlyConnection(health.DatabasePath))
                        {
                            using (var cmd = new SQLiteCommand("SELECT COUNT(*) FROM Devices; SELECT COUNT(*) FROM Drivers;", conn))
                            using (var reader = cmd.ExecuteReader())
                            {
                                if (reader.Read()) health.IndexedDevicesCount = reader.GetInt64(0);
                                if (reader.NextResult() && reader.Read()) health.IndexedDriversCount = reader.GetInt64(0);
                            }
                        }
                        health.StatusSummary = $"Healthy ({health.DriverPackArchiveCount} packs, {health.IndexedDriversCount:N0} drivers indexed)";
                    }
                    catch (Exception ex)
                    {
                        LoggingService.Instance.Error("Repository", "Failed to read index/db.sqlite", ex);
                        health.StatusSummary = $"Database error: {ex.Message}";
                    }
                }
                else
                {
                    health.StatusSummary = "Missing index/db.sqlite";
                }

                return health;
            }, cancellationToken);
        }

        public List<DriverCandidate> QueryCandidates(
            string dbPath,
            string driversFolder,
            IReadOnlyList<string> hardwareOrCompatibleIds,
            string systemKey,
            int buildFilter,
            bool strictDeviceId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var results = new List<DriverCandidate>();
            if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath) || hardwareOrCompatibleIds == null || hardwareOrCompatibleIds.Count == 0)
                return results;

            var distinctIds = hardwareOrCompatibleIds
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (distinctIds.Count == 0) return results;

            using (var conn = OpenReadOnlyConnection(dbPath))
            {
                string idColumn = strictDeviceId ? "d.deviceId" : "d.mainId";
                string rankColumn = strictDeviceId ? "u.rank" : "u.failoverRank";

                var paramNames = new List<string>();
                using (var cmd = conn.CreateCommand())
                {
                    for (int i = 0; i < distinctIds.Count; i++)
                    {
                        string pName = $"@id{i}";
                        paramNames.Add(pName);
                        cmd.Parameters.AddWithValue(pName, distinctIds[i]);
                    }

                    cmd.Parameters.AddWithValue("@sys", systemKey);
                    cmd.Parameters.AddWithValue("@build", buildFilter);

                    cmd.CommandText = $@"
SELECT
    d.deviceId AS MatchedDeviceId,
    dr.id AS DriverId,
    dr.version,
    CAST(dr.date AS TEXT) AS DriverDateText,
    dr.pack,
    dr.directory,
    dr.inf,
    dr.allow,
    dr.disallow,
    dr.resources,
    dr.dependencies,
    s.name AS SectionName,
    s.build AS SectionBuild,
    s.sign AS SectionSign,
    u.system AS SystemKey,
    {rankColumn} AS MatchRank
FROM Devices d
INNER JOIN Usable u ON u.deviceId = d.id
INNER JOIN Sections s ON s.id = u.sectionId
INNER JOIN Drivers dr ON dr.id = s.driverId
WHERE {idColumn} IN ({string.Join(",", paramNames)})
  AND u.system = @sys
  AND {rankColumn} > 0
  AND s.build <= @build
ORDER BY s.build DESC, {rankColumn} DESC, dr.date DESC
LIMIT 50;";

                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            byte[] driverIdBytes = reader["DriverId"] as byte[];
                            string pack = reader["pack"]?.ToString() ?? string.Empty;
                            string archivePath = !string.IsNullOrEmpty(driversFolder)
                                ? Path.Combine(driversFolder, pack + ".7z")
                                : string.Empty;

                            DateTime? drvDate = null;
                            string rawDate = reader["DriverDateText"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(rawDate))
                            {
                                if (DateTimeOffset.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset dto))
                                    drvDate = dto.UtcDateTime;
                                else if (DateTime.TryParse(rawDate, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out DateTime parsedDt))
                                    drvDate = parsedDt;
                            }

                            var candidate = new DriverCandidate
                            {
                                MatchedDeviceId = reader["MatchedDeviceId"]?.ToString(),
                                DriverIdHex = driverIdBytes != null ? BitConverter.ToString(driverIdBytes).Replace("-", "") : string.Empty,
                                Version = reader["version"]?.ToString(),
                                Date = drvDate,
                                Pack = pack,
                                Directory = reader["directory"]?.ToString(),
                                InfFileName = reader["inf"]?.ToString(),
                                SectionName = reader["SectionName"]?.ToString(),
                                Build = reader["SectionBuild"] != DBNull.Value ? Convert.ToInt32(reader["SectionBuild"]) : 0,
                                SignLevel = reader["SectionSign"] != DBNull.Value ? Convert.ToInt32(reader["SectionSign"]) : 0,
                                SystemKey = reader["SystemKey"]?.ToString(),
                                Rank = reader["MatchRank"] != DBNull.Value ? Convert.ToDouble(reader["MatchRank"]) : 0,
                                IsFailover = !strictDeviceId,
                                ArchivePath = archivePath,
                                AllowMarkers = ParseJsonArray(reader["allow"]?.ToString()),
                                DisallowMarkers = ParseJsonArray(reader["disallow"]?.ToString()),
                                Resources = ParseJsonArray(reader["resources"]?.ToString()),
                                Dependencies = ParseDependencies(reader["dependencies"]?.ToString())
                            };

                            results.Add(candidate);
                        }
                    }
                }
            }

            // Deduplicate by (Pack, Directory, InfFileName)
            return results
                .GroupBy(c => $"{c.Pack}|{c.Directory}|{c.InfFileName}", StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
        }

        private static List<string> ParseJsonArray(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<string>();
            try
            {
                return JsonConvert.DeserializeObject<List<string>>(json) ?? new List<string>();
            }
            catch
            {
                return new List<string>();
            }
        }

        private static List<DriverDependencyRef> ParseDependencies(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<DriverDependencyRef>();
            try
            {
                return JsonConvert.DeserializeObject<List<DriverDependencyRef>>(json) ?? new List<DriverDependencyRef>();
            }
            catch
            {
                return new List<DriverDependencyRef>();
            }
        }

        public DriverCandidate QueryDependencyCandidate(
            string dbPath,
            string driversFolder,
            IReadOnlyList<string> ids,
            string systemKey,
            int buildFilter,
            string pack,
            string directory,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(pack) || string.IsNullOrWhiteSpace(directory))
                return null;

            var candidates = QueryCandidates(dbPath, driversFolder, ids, systemKey, buildFilter, strictDeviceId: true, cancellationToken);
            var match = candidates.FirstOrDefault(c =>
                string.Equals(c.Pack, pack, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.Directory, directory, StringComparison.OrdinalIgnoreCase));

            if (match == null)
            {
                candidates = QueryCandidates(dbPath, driversFolder, ids, systemKey, buildFilter, strictDeviceId: false, cancellationToken);
                match = candidates.FirstOrDefault(c =>
                    string.Equals(c.Pack, pack, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(c.Directory, directory, StringComparison.OrdinalIgnoreCase));
            }
            return match;
        }

        private static SQLiteConnection OpenReadOnlyConnection(string dbPath)
        {
            var builder = new SQLiteConnectionStringBuilder
            {
                DataSource = dbPath,
                ReadOnly = true,
                FailIfMissing = true
            };
            var conn = new SQLiteConnection(builder.ConnectionString);
            conn.Open();
            return conn;
        }
    }
}
