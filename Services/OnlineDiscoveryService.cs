using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public interface IOnlineDriverProvider
    {
        string ProviderName { get; }
        Task<List<OnlineDriverResult>> SearchAsync(DeviceInfo device, OsEnvironmentInfo osInfo, CancellationToken cancellationToken);
    }

    public class MicrosoftUpdateCatalogProvider : IOnlineDriverProvider
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        public string ProviderName => "Microsoft Update Catalog";

        public async Task<List<OnlineDriverResult>> SearchAsync(DeviceInfo device, OsEnvironmentInfo osInfo, CancellationToken cancellationToken)
        {
            var results = new List<OnlineDriverResult>();
            string queryId = device.PrimaryHardwareId;
            if (string.IsNullOrWhiteSpace(queryId)) return results;

            string encoded = Uri.EscapeDataString(queryId);
            string url = $"https://www.catalog.update.microsoft.com/Search.aspx?q={encoded}";

            try
            {
                using (var req = new HttpRequestMessage(HttpMethod.Get, url))
                {
                    req.Headers.UserAgent.ParseAdd("NextDriverFinder/1.0");
                    var resp = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        LoggingService.Instance.Warn("Online", $"Microsoft Update Catalog returned {(int)resp.StatusCode} for {queryId}");
                        return results;
                    }

                    string html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var rowMatches = Regex.Matches(html, @"<a[^>]+id=""[^""]*_link""[^>]*>\s*(.*?)\s*</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                    int count = 0;
                    foreach (Match m in rowMatches)
                    {
                        if (count++ >= 10) break;
                        string title = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, "<.*?>", string.Empty)).Trim();
                        if (string.IsNullOrWhiteSpace(title)) continue;

                        results.Add(new OnlineDriverResult
                        {
                            Source = ProviderName,
                            PackageName = title,
                            Provider = "Microsoft Update Catalog",
                            Version = "-",
                            SupportedOs = osInfo.FriendlyName,
                            Architecture = osInfo.OsArchitecture,
                            DownloadUrl = url,
                            SignatureInfo = "WHQL / Microsoft Signed (Catalog)",
                            HardwareId = queryId,
                            IsDirectDownload = false
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.Instance.Warn("Online", $"Microsoft Update Catalog search failed: {ex.Message}");
            }

            if (results.Count == 0)
            {
                results.Add(new OnlineDriverResult
                {
                    Source = ProviderName,
                    PackageName = $"Search Microsoft Update Catalog for {queryId}",
                    Provider = "Microsoft",
                    Version = "-",
                    SupportedOs = osInfo.FriendlyName,
                    Architecture = osInfo.OsArchitecture,
                    DownloadUrl = url,
                    SignatureInfo = "Official Microsoft Portal",
                    HardwareId = queryId,
                    IsDirectDownload = false
                });
            }

            return results;
        }
    }

    public class ManufacturerPortalProvider : IOnlineDriverProvider
    {
        public string ProviderName => "Official Manufacturer Support";

        public Task<List<OnlineDriverResult>> SearchAsync(DeviceInfo device, OsEnvironmentInfo osInfo, CancellationToken cancellationToken)
        {
            var results = new List<OnlineDriverResult>();
            string hwid = device.PrimaryHardwareId ?? string.Empty;
            string mfg = (device.Manufacturer ?? string.Empty).ToUpperInvariant();

            if (mfg.Contains("INTEL") || hwid.Contains("VEN_8086"))
            {
                results.Add(CreatePortalResult("Intel Download Center", $"https://www.intel.com/content/www/us/en/search.html?ws=text#q={Uri.EscapeDataString(device.Name)}", "Intel", hwid, osInfo));
            }
            if (mfg.Contains("NVIDIA") || hwid.Contains("VEN_10DE"))
            {
                results.Add(CreatePortalResult("NVIDIA Official Drivers", "https://www.nvidia.com/Download/index.aspx", "NVIDIA", hwid, osInfo));
            }
            if (mfg.Contains("AMD") || mfg.Contains("ATI") || hwid.Contains("VEN_1002") || hwid.Contains("VEN_1022"))
            {
                results.Add(CreatePortalResult("AMD Drivers & Support", "https://www.amd.com/en/support", "AMD", hwid, osInfo));
            }
            if (mfg.Contains("REALTEK") || hwid.Contains("VEN_10EC"))
            {
                results.Add(CreatePortalResult("Realtek Downloads", "https://www.realtek.com/en/downloads", "Realtek", hwid, osInfo));
            }

            if (results.Count == 0)
            {
                results.Add(CreatePortalResult($"Manufacturer Portal ({device.Manufacturer})", $"https://www.catalog.update.microsoft.com/Search.aspx?q={Uri.EscapeDataString(hwid)}", device.Manufacturer, hwid, osInfo));
            }

            return Task.FromResult(results);
        }

        private static OnlineDriverResult CreatePortalResult(string name, string url, string provider, string hwid, OsEnvironmentInfo osInfo)
        {
            return new OnlineDriverResult
            {
                Source = "Manufacturer Portal",
                PackageName = name,
                Provider = provider,
                Version = "Latest Official",
                SupportedOs = osInfo.FriendlyName,
                Architecture = osInfo.OsArchitecture,
                DownloadUrl = url,
                SignatureInfo = "Official Vendor Website",
                HardwareId = hwid,
                IsDirectDownload = false
            };
        }
    }

    public class DriverPackWebCatalogProvider : IOnlineDriverProvider
    {
        public string ProviderName => "DriverPack Web Catalog";

        public Task<List<OnlineDriverResult>> SearchAsync(DeviceInfo device, OsEnvironmentInfo osInfo, CancellationToken cancellationToken)
        {
            var results = new List<OnlineDriverResult>();
            string hwid = device.PrimaryHardwareId;
            if (string.IsNullOrWhiteSpace(hwid)) return Task.FromResult(results);

            string url = $"https://drp.su/en/hwids/{Uri.EscapeDataString(hwid)}";
            results.Add(new OnlineDriverResult
            {
                Source = ProviderName,
                PackageName = $"DriverPack Catalog Lookup: {hwid}",
                Provider = "DriverPack (drp.su)",
                Version = "Web Catalog",
                SupportedOs = osInfo.FriendlyName,
                Architecture = osInfo.OsArchitecture,
                DownloadUrl = url,
                SignatureInfo = "Manual Browser Lookup (Validate on Import)",
                HardwareId = hwid,
                IsDirectDownload = false
            });

            return Task.FromResult(results);
        }
    }

    public class OnlineDiscoveryService
    {
        private readonly List<IOnlineDriverProvider> _providers = new List<IOnlineDriverProvider>
        {
            new MicrosoftUpdateCatalogProvider(),
            new DriverPackWebCatalogProvider(),
            new ManufacturerPortalProvider()
        };

        public async Task<List<OnlineDriverResult>> DiscoverAsync(DeviceInfo device, OsEnvironmentInfo osInfo, CancellationToken cancellationToken = default(CancellationToken))
        {
            var all = new List<OnlineDriverResult>();
            foreach (var provider in _providers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var res = await provider.SearchAsync(device, osInfo, cancellationToken).ConfigureAwait(false);
                all.AddRange(res);
            }
            LoggingService.Instance.Info("Online", $"Online discovery for '{device.Name}' returned {all.Count} results.");
            return all;
        }
    }
}
