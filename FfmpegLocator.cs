using System.IO.Compression;

namespace UmazVideoCompressor;

internal static class FfmpegLocator
{
    private static readonly string[] DownloadUrls =
    {
        "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-gpl.zip"
    };

    public static string FfmpegDir => Path.Combine(AppContext.BaseDirectory, "ffmpeg");

    public static bool IsAvailable() =>
        Find("ffmpeg.exe") is not null && Find("ffprobe.exe") is not null;

    public static string? Find(string exe)
    {
        var inSubdir = Path.Combine(FfmpegDir, exe);
        if (File.Exists(inSubdir))
            return inSubdir;

        var inBase = Path.Combine(AppContext.BaseDirectory, exe);
        if (File.Exists(inBase))
            return inBase;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim().Trim('"'), exe);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch
                {
                    // Ignore malformed PATH entries
                }
            }
        }

        return null;
    }

    public static async Task DownloadAsync(IProgress<double> progress, CancellationToken ct)
    {
        var tempZip = Path.Combine(Path.GetTempPath(), $"ffmpeg_dl_{Guid.NewGuid():N}.zip");
        try
        {
            Exception? lastError = null;
            using var http = new HttpClient();
            http.Timeout = TimeSpan.FromMinutes(15);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("UmazVideoCompressor/1.0");

            var downloaded = false;
            foreach (var url in DownloadUrls)
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();

                    var totalBytes = response.Content.Headers.ContentLength;
                    await using var netStream = await response.Content.ReadAsStreamAsync(ct);
                    await using var fileStream = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                    var buffer = new byte[81920];
                    long readTotal = 0;
                    int bytesRead;
                    while ((bytesRead = await netStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct);
                        readTotal += bytesRead;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            progress.Report(Math.Clamp((double)readTotal / totalBytes.Value * 0.9, 0.0, 0.9));
                        }
                    }

                    downloaded = true;
                    break;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    if (File.Exists(tempZip))
                    {
                        try { File.Delete(tempZip); } catch { }
                    }
                }
            }

            if (!downloaded)
            {
                throw new InvalidOperationException(
                    $"Failed to download FFmpeg: {lastError?.Message ?? "Unknown error"}", lastError);
            }

            progress.Report(0.92);
            Directory.CreateDirectory(FfmpegDir);

            using var archive = ZipFile.OpenRead(tempZip);
            var extractedFfmpeg = false;
            var extractedFfprobe = false;

            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var normalized = entry.FullName.Replace('\\', '/');
                if (normalized.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase))
                {
                    entry.ExtractToFile(Path.Combine(FfmpegDir, "ffmpeg.exe"), overwrite: true);
                    extractedFfmpeg = true;
                }
                else if (normalized.EndsWith("/bin/ffprobe.exe", StringComparison.OrdinalIgnoreCase))
                {
                    entry.ExtractToFile(Path.Combine(FfmpegDir, "ffprobe.exe"), overwrite: true);
                    extractedFfprobe = true;
                }
            }

            if (!extractedFfmpeg || !extractedFfprobe)
            {
                throw new InvalidOperationException("Downloaded archive did not contain ffmpeg.exe and ffprobe.exe.");
            }

            progress.Report(1.0);
        }
        finally
        {
            if (File.Exists(tempZip))
            {
                try { File.Delete(tempZip); } catch { }
            }
        }
    }
}
