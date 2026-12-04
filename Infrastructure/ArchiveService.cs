using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace NextDriverFinder.Infrastructure
{
    public class ArchiveService
    {
        /// <summary>
        /// Safely extracts either a specific subpath (for DriverPack .7z packs) or the full archive
        /// into destinationDirectory, enforcing strict path traversal protection.
        /// </summary>
        public Task<int> ExtractSafeAsync(
            string archivePath,
            string destinationDirectory,
            string filterSubpath = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
                    throw new FileNotFoundException("Archive not found.", archivePath);

                Directory.CreateDirectory(destinationDirectory);
                string canonicalDest = Path.GetFullPath(destinationDirectory);
                if (!canonicalDest.EndsWith(Path.DirectorySeparatorChar.ToString()))
                    canonicalDest += Path.DirectorySeparatorChar;

                string normalizedFilter = string.IsNullOrWhiteSpace(filterSubpath)
                    ? null
                    : filterSubpath.Replace('\\', '/').Trim('/') + "/";

                if (Path.GetExtension(archivePath).Equals(".cab", StringComparison.OrdinalIgnoreCase))
                {
                    return ExtractCabSafe(archivePath, canonicalDest, cancellationToken);
                }

                int extractedCount = 0;

                using (var archive = ArchiveFactory.Open(archivePath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        if (entry.IsDirectory || string.IsNullOrEmpty(entry.Key))
                            continue;

                        string entryKeyNormalized = entry.Key.Replace('\\', '/').TrimStart('/');

                        if (normalizedFilter != null &&
                            !entryKeyNormalized.StartsWith(normalizedFilter, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        // Strip dangerous segments and validate canonical destination
                        string relativePath = entryKeyNormalized.Replace('/', Path.DirectorySeparatorChar);
                        string targetPath = Path.GetFullPath(Path.Combine(canonicalDest, relativePath));

                        if (!targetPath.StartsWith(canonicalDest, StringComparison.OrdinalIgnoreCase))
                        {
                            LoggingService.Instance.Security("Archive", $"Blocked path traversal entry '{entry.Key}' in '{archivePath}'.");
                            throw new InvalidOperationException($"Archive contains unsafe path traversal entry: {entry.Key}");
                        }

                        string targetDir = Path.GetDirectoryName(targetPath);
                        if (!string.IsNullOrEmpty(targetDir))
                            Directory.CreateDirectory(targetDir);

                        using (var entryStream = entry.OpenEntryStream())
                        using (var outStream = File.Create(targetPath))
                        {
                            entryStream.CopyTo(outStream);
                        }

                        extractedCount++;
                    }
                }

                LoggingService.Instance.Info("Archive", $"Extracted {extractedCount} files from '{Path.GetFileName(archivePath)}' (filter='{filterSubpath ?? "*"}').");
                return extractedCount;
            }, cancellationToken);
        }

        private static int ExtractCabSafe(string cabPath, string canonicalDest, CancellationToken cancellationToken)
        {
            string expandExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "expand.exe");
            var res = ProcessRunner.RunAsync(expandExe, $"\"{cabPath}\" -F:* \"{canonicalDest.TrimEnd(Path.DirectorySeparatorChar)}\"", 120000, cancellationToken).GetAwaiter().GetResult();
            if (res.ExitCode != 0)
                throw new InvalidOperationException($"CAB extraction failed (exit {res.ExitCode}): {res.StandardError}");

            int count = 0;
            foreach (var file in Directory.EnumerateFiles(canonicalDest, "*", SearchOption.AllDirectories))
            {
                string full = Path.GetFullPath(file);
                if (!full.StartsWith(canonicalDest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"CAB entry escaped destination directory: {file}");
                count++;
            }
            LoggingService.Instance.Info("Archive", $"Extracted {count} files from CAB '{Path.GetFileName(cabPath)}'.");
            return count;
        }
    }
}
