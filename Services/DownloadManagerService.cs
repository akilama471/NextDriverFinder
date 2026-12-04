using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NextDriverFinder.Infrastructure;
using NextDriverFinder.Models;

namespace NextDriverFinder.Services
{
    public class DownloadManagerService
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        public async Task DownloadAsync(
            DownloadItem item,
            Action<DownloadItem> progressCallback,
            bool resume = false,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (item == null) throw new ArgumentNullException(nameof(item));

            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                item.Status = DownloadStatus.Failed;
                item.ErrorMessage = "Invalid download URL.";
                return;
            }

            string destDir = Path.GetDirectoryName(item.DestinationPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            string tempPath = item.DestinationPath + ".part";
            long existingBytes = (resume && File.Exists(tempPath)) ? new FileInfo(tempPath).Length : 0;

            try
            {
                item.Status = DownloadStatus.Downloading;
                progressCallback?.Invoke(item);

                using (var req = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    if (existingBytes > 0)
                        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existingBytes, null);

                    using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
                    {
                        resp.EnsureSuccessStatusCode();
                        bool isPartial = resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
                        long contentLen = resp.Content.Headers.ContentLength ?? 0;

                        if (isPartial && existingBytes > 0)
                        {
                            item.BytesReceived = existingBytes;
                            item.TotalBytes = existingBytes + contentLen;
                        }
                        else
                        {
                            existingBytes = 0;
                            item.BytesReceived = 0;
                            item.TotalBytes = contentLen;
                        }

                        var fileMode = (isPartial && existingBytes > 0) ? FileMode.Append : FileMode.Create;
                        using (var netStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var fs = new FileStream(tempPath, fileMode, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            var buffer = new byte[81920];
                            var sw = Stopwatch.StartNew();
                            long bytesInWindow = 0;

                            int read;
                            while ((read = await netStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                            {
                                await fs.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                                item.BytesReceived += read;
                                bytesInWindow += read;

                                if (sw.ElapsedMilliseconds >= 400)
                                {
                                    double mbPerSec = (bytesInWindow / (1024.0 * 1024.0)) / (sw.ElapsedMilliseconds / 1000.0);
                                    item.SpeedText = $"{mbPerSec:F2} MB/s";
                                    sw.Restart();
                                    bytesInWindow = 0;
                                    progressCallback?.Invoke(item);
                                }
                            }
                        }
                    }
                }

                if (File.Exists(item.DestinationPath)) File.Delete(item.DestinationPath);
                File.Move(tempPath, item.DestinationPath);

                item.Status = DownloadStatus.Validating;
                item.ActualSha256 = SecurityValidationService.ComputeSha256(item.DestinationPath);

                if (!string.IsNullOrWhiteSpace(item.ExpectedSha256) &&
                    !string.Equals(item.ActualSha256, item.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    item.Status = DownloadStatus.Quarantined;
                    item.ErrorMessage = "SHA-256 checksum mismatch.";
                    LoggingService.Instance.Security("Download", $"SHA-256 mismatch for '{item.PackageName}'.");
                }
                else
                {
                    item.Status = DownloadStatus.Completed;
                    LoggingService.Instance.Info("Download", $"Completed download '{item.PackageName}' (SHA256={item.ActualSha256}).");
                }
            }
            catch (OperationCanceledException)
            {
                item.Status = DownloadStatus.Cancelled;
                item.ErrorMessage = "Download cancelled.";
                if (!item.PauseRequested)
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }
            }
            catch (Exception ex)
            {
                item.Status = DownloadStatus.Failed;
                item.ErrorMessage = ex.Message;
                LoggingService.Instance.Error("Download", $"Download failed for '{item.PackageName}'", ex);
            }
            finally
            {
                progressCallback?.Invoke(item);
            }
        }
    }
}
