using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class InfParserService
    {
        private static readonly Regex SectionHeaderRegex = new Regex(@"^\s*\[([^\]]+)\]\s*(?:;.*)?$", RegexOptions.Compiled);

        public InfMetadata Parse(string infPath)
        {
            if (string.IsNullOrWhiteSpace(infPath) || !File.Exists(infPath))
                throw new FileNotFoundException("INF file not found.", infPath);

            var meta = new InfMetadata { InfPath = infPath };
            var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            string currentSection = string.Empty;

            foreach (var rawLine in File.ReadAllLines(infPath))
            {
                string line = StripComment(rawLine).Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var secMatch = SectionHeaderRegex.Match(line);
                if (secMatch.Success)
                {
                    currentSection = secMatch.Groups[1].Value.Trim();
                    if (!sections.ContainsKey(currentSection))
                        sections[currentSection] = new List<string>();
                    continue;
                }

                if (!string.IsNullOrEmpty(currentSection))
                    sections[currentSection].Add(line);
            }

            var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (sections.TryGetValue("Strings", out var stringLines))
            {
                foreach (var line in stringLines)
                {
                    var kv = SplitKeyValue(line);
                    if (kv != null)
                        strings[kv.Value.Key] = kv.Value.Value.Trim('"');
                }
            }

            if (sections.TryGetValue("Version", out var versionLines))
            {
                string catDefault = null, catX86 = null, catX64 = null;
                foreach (var line in versionLines)
                {
                    var kv = SplitKeyValue(line);
                    if (kv == null) continue;
                    string key = kv.Value.Key.ToUpperInvariant();
                    string val = ResolveStrings(kv.Value.Value.Trim('"'), strings);

                    if (key == "PROVIDER") meta.Provider = val;
                    else if (key == "CLASS") meta.ClassName = val;
                    else if (key == "CLASSGUID") meta.ClassGuid = val;
                    else if (key == "CATALOGFILE") catDefault = val;
                    else if (key == "CATALOGFILE.NTAMD64") catX64 = val;
                    else if (key == "CATALOGFILE.NTX86" || key == "CATALOGFILE.NT") catX86 = val;
                    else if (key == "DRIVERVER")
                    {
                        var parts = val.Split(',');
                        if (parts.Length >= 1 && DateTime.TryParseExact(parts[0].Trim(), new[] { "MM/dd/yyyy", "M/d/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                            meta.DriverDate = dt;
                        if (parts.Length >= 2)
                            meta.DriverVersion = parts[1].Trim();
                    }
                }
                meta.CatalogFile = (Environment.Is64BitOperatingSystem ? (catX64 ?? catDefault ?? catX86) : (catX86 ?? catDefault ?? catX64));
            }

            if (sections.TryGetValue("Manufacturer", out var mfgLines))
            {
                foreach (var line in mfgLines)
                {
                    var kv = SplitKeyValue(line);
                    if (kv == null) continue;
                    meta.ManufacturerSections.Add(kv.Value.Key);
                    var rhsParts = kv.Value.Value.Split(',').Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)).ToList();
                    if (rhsParts.Count == 0) continue;

                    string baseModel = rhsParts[0];
                    if (rhsParts.Count == 1)
                    {
                        meta.ModelSections.Add(baseModel);
                        meta.SupportsX86 = true;
                    }
                    else
                    {
                        foreach (var target in rhsParts.Skip(1))
                        {
                            meta.ModelSections.Add($"{baseModel}.{target}");
                            if (target.IndexOf("NTamd64", StringComparison.OrdinalIgnoreCase) >= 0)
                                meta.SupportsX64 = true;
                            else if (target.IndexOf("NTx86", StringComparison.OrdinalIgnoreCase) >= 0 || target.Equals("NT", StringComparison.OrdinalIgnoreCase))
                                meta.SupportsX86 = true;
                        }
                    }
                }
            }

            foreach (var modelSec in meta.ModelSections.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!sections.TryGetValue(modelSec, out var modelLines)) continue;
                foreach (var line in modelLines)
                {
                    var kv = SplitKeyValue(line);
                    if (kv == null) continue;
                    var rhs = kv.Value.Value.Split(',');
                    if (rhs.Length >= 2)
                    {
                        string hwid = rhs[1].Trim();
                        if (!string.IsNullOrEmpty(hwid))
                            meta.HardwareIds.Add(hwid);
                    }
                }
            }

            return meta;
        }

        private static string StripComment(string line)
        {
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == '"') inQuotes = !inQuotes;
                else if (line[i] == ';' && !inQuotes) return line.Substring(0, i);
            }
            return line;
        }

        private static KeyValuePair<string, string>? SplitKeyValue(string line)
        {
            int idx = line.IndexOf('=');
            if (idx <= 0) return null;
            return new KeyValuePair<string, string>(
                line.Substring(0, idx).Trim(),
                line.Substring(idx + 1).Trim());
        }

        private static string ResolveStrings(string value, Dictionary<string, string> strings)
        {
            if (string.IsNullOrEmpty(value) || strings.Count == 0) return value;
            return Regex.Replace(value, @"%([^%]+)%", m =>
                strings.TryGetValue(m.Groups[1].Value, out string resolved) ? resolved : m.Value);
        }
    }
}
