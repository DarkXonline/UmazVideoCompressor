using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace UmazVideoCompressor;

internal sealed record MediaInfo(double DurationSec, bool HasAudio, int Width, int Height, long SizeBytes);

internal static class MediaProbe
{
    public static async Task<MediaInfo> ProbeAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Input video file not found.", filePath);

        var ffprobe = FfmpegLocator.Find("ffprobe.exe")
            ?? throw new FileNotFoundException("ffprobe.exe could not be found.");

        var psi = new ProcessStartInfo
        {
            FileName = ffprobe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add("format=duration:stream=codec_type,width,height");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add(filePath);

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);

        await proc.WaitForExitAsync(ct);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(stderr)
                    ? "Could not inspect this file with ffprobe."
                    : $"Could not inspect video: {stderr.Trim()}");
        }

        using var doc = JsonDocument.Parse(stdout);
        var root = doc.RootElement;

        double duration = 0;
        if (root.TryGetProperty("format", out var formatEl) &&
            formatEl.TryGetProperty("duration", out var durEl))
        {
            var durStr = durEl.ValueKind == JsonValueKind.String ? durEl.GetString() : durEl.ToString();
            double.TryParse(durStr, NumberStyles.Float, CultureInfo.InvariantCulture, out duration);
        }

        if (duration <= 0)
            throw new InvalidOperationException("Could not determine video duration (or the file is not a valid video).");

        bool hasVideo = false;
        bool hasAudio = false;
        int width = 0;
        int height = 0;

        if (root.TryGetProperty("streams", out var streamsEl) && streamsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var stream in streamsEl.EnumerateArray())
            {
                var codecType = stream.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() : null;
                if (codecType == "video" && !hasVideo)
                {
                    hasVideo = true;
                    width = stream.TryGetProperty("width", out var wEl) && wEl.TryGetInt32(out var w) ? w : 0;
                    height = stream.TryGetProperty("height", out var hEl) && hEl.TryGetInt32(out var h) ? h : 0;
                }
                else if (codecType == "audio")
                {
                    hasAudio = true;
                }
            }
        }

        if (!hasVideo || width <= 0 || height <= 0)
            throw new InvalidOperationException("No video stream was found in this file.");

        var sizeBytes = new FileInfo(filePath).Length;
        return new MediaInfo(duration, hasAudio, width, height, sizeBytes);
    }
}
