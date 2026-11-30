using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NextDriverFinder.Services
{
    public class ParsedHardwareId
    {
        public string RawId { get; set; }
        public string NormalizedId { get; set; }
        public string MainId { get; set; }
    }

    /// <summary>
    /// Implements exact Hardware ID normalization and parsing matching DriverPack's DriverSelector (catalog/cli.js).
    /// </summary>
    public static class HardwareIdParser
    {
        private static readonly Regex Re1 = new Regex(
            @"^(.*(?:VEN|VID).*(?:DEV|PID).*?)(?=&|\\|$).*?(?=\\|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex Re2 = new Regex(
            @"^((?:ACPI\\(?:IO|FUJITSU)|.*?(?!\\(?:IO|FUJITSU)\\))\\.*?)\\.*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static readonly Regex WebcamSkipRegex = new Regex(
            @"&MI_\d+(?:&|\\|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string Normalize(string deviceId)
        {
            if (string.IsNullOrWhiteSpace(deviceId))
                return string.Empty;

            string upper = deviceId.Trim().ToUpperInvariant();
            upper = Regex.Replace(upper, @"^\*\s*", @"ACPI\");
            upper = Regex.Replace(upper, @"^ACPI\\VEN_([0-9A-Z]+)&DEV_([0-9A-Z]+)", @"ACPI\$1$2");
            return upper;
        }

        public static ParsedHardwareId Parse(string deviceId)
        {
            string id = Normalize(deviceId);
            if (string.IsNullOrEmpty(id))
            {
                return new ParsedHardwareId { RawId = deviceId, NormalizedId = string.Empty, MainId = string.Empty };
            }

            string normalizedId;
            string mainId;

            var m = Re1.Match(id);
            if (m.Success)
            {
                normalizedId = m.Groups[0].Value;
                mainId = m.Groups[1].Value;
            }
            else
            {
                normalizedId = mainId = Re2.Replace(id, "$1");
            }

            return new ParsedHardwareId
            {
                RawId = deviceId,
                NormalizedId = normalizedId,
                MainId = mainId
            };
        }

        public static List<ParsedHardwareId> ParseAll(IEnumerable<string> hardwareIds)
        {
            if (hardwareIds == null) return new List<ParsedHardwareId>();
            return hardwareIds
                .Where(h => !string.IsNullOrWhiteSpace(h))
                .Select(Parse)
                .Where(p => !string.IsNullOrEmpty(p.NormalizedId))
                .GroupBy(p => p.NormalizedId, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
        }
    }
}
