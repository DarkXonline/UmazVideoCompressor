using System.Diagnostics;
using System.Globalization;

namespace UmazVideoCompressor;

internal enum EncoderKind
{
    Cpu,
    Nvidia,
    Amd
}

internal enum Codec
{
    H264,
    H265
}

internal sealed record CompressOptions(
    string Input,
    string Output,
    double TargetBytes,
    EncoderKind Encoder,
    Codec Codec,
    bool AutoDownscale);

internal sealed record CompressResult(
    long FinalSizeBytes,
    int Attempts,
    string? Warning);

internal sealed class EncoderUnavailableException : Exception
{
    public EncoderKind Encoder { get; }

    public EncoderUnavailableException(EncoderKind encoder, string message) : base(message)
    {
        Encoder = encoder;
    }
}

internal static class Compressor
{
    private const int MinVideoKbps = 50;
    private const int MaxExtraRetries = 2;

    public static async Task<CompressResult> RunAsync(
        CompressOptions options,
        MediaInfo info,
        IProgress<double> progress,
        IProgress<string> status,
        CancellationToken ct)
    {
        options = options with
        {
            Input = Path.GetFullPath(options.Input),
            Output = Path.GetFullPath(options.Output)
        };

        var ffmpeg = FfmpegLocator.Find("ffmpeg.exe")
            ?? throw new FileNotFoundException("ffmpeg.exe could not be found.");

        if (options.Encoder != EncoderKind.Cpu)
        {
            status.Report($"Checking {GetEncoderDisplayName(options.Encoder)} availability...");
            await CheckGpuEncoderAsync(ffmpeg, options.Encoder, options.Codec, ct);
        }

        double margin = options.Encoder == EncoderKind.Cpu ? 0.97 : 0.93;
        double totalKbps = options.TargetBytes * 8.0 * margin / info.DurationSec / 1000.0;

        int audioKbps = 0;
        if (info.HasAudio)
        {
            audioKbps = totalKbps < 600 ? 64 : (totalKbps < 1500 ? 96 : 128);
            int capped = (int)Math.Floor(totalKbps * 0.25);
            audioKbps = Math.Max(32, Math.Min(audioKbps, capped));
        }

        int videoKbps = (int)Math.Floor(totalKbps - audioKbps);
        if (videoKbps < MinVideoKbps)
        {
            int minTotalKbps = MinVideoKbps + (info.HasAudio ? 32 : 0);
            double minBytes = minTotalKbps * 1000.0 * info.DurationSec / 8.0 / margin;
            double minMb = minBytes / (1024.0 * 1024.0);
            throw new InvalidOperationException(
                $"Target size is too small for a video this long (minimum ≈ {minMb:F1} MB).");
        }

        int attempts = 0;
        long finalSize = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            attempts++;

            string? scaleFilter = options.AutoDownscale
                ? ComputeScaleFilter(info.Width, info.Height, videoKbps, options.Codec)
                : null;

            await EncodeOnceAsync(
                ffmpeg, options, info, videoKbps, audioKbps, scaleFilter,
                attempts, progress, status, ct);

            finalSize = new FileInfo(options.Output).Length;
            if (finalSize <= options.TargetBytes)
            {
                return new CompressResult(finalSize, attempts, null);
            }

            if (attempts > MaxExtraRetries)
            {
                double finalMb = finalSize / (1024.0 * 1024.0);
                double targetMb = options.TargetBytes / (1024.0 * 1024.0);
                return new CompressResult(
                    finalSize,
                    attempts,
                    $"Output ({finalMb:F2} MB) slightly exceeded the {targetMb:F2} MB target after {attempts} attempts.");
            }

            int nextVideoKbps = (int)Math.Floor(videoKbps * (options.TargetBytes / finalSize) * 0.97);
            videoKbps = Math.Max(MinVideoKbps, Math.Min(videoKbps - 5, nextVideoKbps));
            status.Report("Output was slightly too big, retrying at lower bitrate...");
        }
    }

    private static string GetEncoderDisplayName(EncoderKind encoder) => encoder switch
    {
        EncoderKind.Nvidia => "NVIDIA (NVENC)",
        EncoderKind.Amd => "AMD (AMF)",
        _ => "CPU"
    };

    private static string GetVideoCodecName(EncoderKind encoder, Codec codec) => (encoder, codec) switch
    {
        (EncoderKind.Cpu, Codec.H264) => "libx264",
        (EncoderKind.Cpu, Codec.H265) => "libx265",
        (EncoderKind.Nvidia, Codec.H264) => "h264_nvenc",
        (EncoderKind.Nvidia, Codec.H265) => "hevc_nvenc",
        (EncoderKind.Amd, Codec.H264) => "h264_amf",
        (EncoderKind.Amd, Codec.H265) => "hevc_amf",
        _ => throw new ArgumentOutOfRangeException()
    };

    private static string? ComputeScaleFilter(int width, int height, int videoKbps, Codec codec)
    {
        int shortSide = Math.Min(width, height);
        double factor = codec == Codec.H265 ? 0.6 : 1.0;

        int maxShort = videoKbps switch
        {
            _ when videoKbps < 400 * factor => 360,
            _ when videoKbps < 800 * factor => 480,
            _ when videoKbps < 1500 * factor => 720,
            _ when videoKbps < 3000 * factor => 1080,
            _ => 0
        };

        if (maxShort <= 0 || shortSide <= maxShort)
            return null;

        return width >= height
            ? $"scale=-2:{maxShort}"
            : $"scale={maxShort}:-2";
    }

    private static async Task CheckGpuEncoderAsync(
        string ffmpeg, EncoderKind encoder, Codec codec, CancellationToken ct)
    {
        var codecName = GetVideoCodecName(encoder, codec);
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[]
        {
            "-hide_banner", "-f", "lavfi", "-i", "color=black:s=256x256:d=0.2",
            "-c:v", codecName, "-f", "null", "NUL"
        })
        {
            psi.ArgumentList.Add(arg);
        }

        var (exitCode, stderrTail) = await RunFfmpegProcessAsync(
            psi, durationSec: 0.2, outputToDeleteOnCancel: null, progress: null, ct);

        if (exitCode != 0)
        {
            var tail5 = string.Join(Environment.NewLine, stderrTail.TakeLast(5));
            var label = GetEncoderDisplayName(encoder);
            throw new EncoderUnavailableException(
                encoder,
                $"{label} encoder is not available on this PC. Make sure you have that GPU and an up-to-date driver.\n\n{tail5}");
        }
    }

    private static async Task EncodeOnceAsync(
        string ffmpeg,
        CompressOptions options,
        MediaInfo info,
        int videoKbps,
        int audioKbps,
        string? scaleFilter,
        int attempt,
        IProgress<double> progress,
        IProgress<string> status,
        CancellationToken ct)
    {
        var outDir = Path.GetDirectoryName(options.Output);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        var attemptTag = attempt > 1 ? $" (retry {attempt - 1})" : "";

        if (options.Encoder == EncoderKind.Cpu)
        {
            var jobDir = Path.Combine(Path.GetTempPath(), "UmazVideoCompressor", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(jobDir);
            try
            {
                status.Report($"Compressing pass 1/2{attemptTag}...");
                var pass1Psi = BuildFfmpegStartInfo(
                    ffmpeg, options, videoKbps, audioKbps, scaleFilter, pass: 1, workingDir: jobDir);
                var pass1Progress = new Progress<double>(p => progress.Report(p * 0.5));
                var (code1, err1) = await RunFfmpegProcessAsync(
                    pass1Psi, info.DurationSec, outputToDeleteOnCancel: null, pass1Progress, ct);
                if (code1 != 0)
                    throw new InvalidOperationException($"FFmpeg pass 1 failed:\n{string.Join(Environment.NewLine, err1)}");

                status.Report($"Compressing pass 2/2{attemptTag}...");
                var pass2Psi = BuildFfmpegStartInfo(
                    ffmpeg, options, videoKbps, audioKbps, scaleFilter, pass: 2, workingDir: jobDir);
                var pass2Progress = new Progress<double>(p => progress.Report(0.5 + p * 0.5));
                var (code2, err2) = await RunFfmpegProcessAsync(
                    pass2Psi, info.DurationSec, outputToDeleteOnCancel: options.Output, pass2Progress, ct);
                if (code2 != 0)
                    throw new InvalidOperationException($"FFmpeg pass 2 failed:\n{string.Join(Environment.NewLine, err2)}");
            }
            finally
            {
                try { Directory.Delete(jobDir, recursive: true); } catch { }
            }
        }
        else
        {
            status.Report($"Compressing with {GetEncoderDisplayName(options.Encoder)}{attemptTag}...");
            var psi = BuildFfmpegStartInfo(
                ffmpeg, options, videoKbps, audioKbps, scaleFilter, pass: 0, workingDir: null);
            var (code, err) = await RunFfmpegProcessAsync(
                psi, info.DurationSec, outputToDeleteOnCancel: options.Output, progress, ct);
            if (code != 0)
                throw new InvalidOperationException($"FFmpeg failed:\n{string.Join(Environment.NewLine, err)}");
        }

        progress.Report(1.0);
    }

    private static ProcessStartInfo BuildFfmpegStartInfo(
        string ffmpeg,
        CompressOptions options,
        int videoKbps,
        int audioKbps,
        string? scaleFilter,
        int pass,
        string? workingDir)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        if (!string.IsNullOrEmpty(workingDir))
            psi.WorkingDirectory = workingDir;

        var args = psi.ArgumentList;
        args.Add("-hide_banner");
        args.Add("-y");
        args.Add("-nostats");
        args.Add("-progress");
        args.Add("pipe:1");
        args.Add("-i");
        args.Add(options.Input);

        if (!string.IsNullOrEmpty(scaleFilter))
        {
            args.Add("-vf");
            args.Add(scaleFilter);
        }

        var codecName = GetVideoCodecName(options.Encoder, options.Codec);
        args.Add("-c:v");
        args.Add(codecName);

        switch (options.Encoder)
        {
            case EncoderKind.Cpu when options.Codec == Codec.H264:
                args.Add("-preset"); args.Add("medium");
                args.Add("-b:v"); args.Add($"{videoKbps}k");
                args.Add("-pass"); args.Add(pass.ToString(CultureInfo.InvariantCulture));
                args.Add("-passlogfile"); args.Add("x264pass");
                break;

            case EncoderKind.Cpu when options.Codec == Codec.H265:
                args.Add("-preset"); args.Add("medium");
                args.Add("-b:v"); args.Add($"{videoKbps}k");
                args.Add("-x265-params"); args.Add($"pass={pass}:stats=x265pass.log");
                break;

            case EncoderKind.Nvidia:
                args.Add("-preset"); args.Add("p5");
                args.Add("-tune"); args.Add("hq");
                args.Add("-rc"); args.Add("vbr");
                args.Add("-multipass"); args.Add("fullres");
                args.Add("-b:v"); args.Add($"{videoKbps}k");
                args.Add("-maxrate"); args.Add($"{videoKbps}k");
                args.Add("-bufsize"); args.Add($"{videoKbps * 2}k");
                break;

            case EncoderKind.Amd:
                args.Add("-usage"); args.Add("transcoding");
                args.Add("-quality"); args.Add("quality");
                args.Add("-rc"); args.Add("cbr");
                args.Add("-b:v"); args.Add($"{videoKbps}k");
                args.Add("-maxrate"); args.Add($"{videoKbps}k");
                args.Add("-bufsize"); args.Add($"{videoKbps * 2}k");
                break;
        }

        args.Add("-pix_fmt");
        args.Add("yuv420p");

        if (pass == 1)
        {
            args.Add("-an");
            args.Add("-f");
            args.Add("null");
            args.Add("NUL");
        }
        else
        {
            if (options.Codec == Codec.H265)
            {
                args.Add("-tag:v");
                args.Add("hvc1");
            }

            if (audioKbps > 0)
            {
                args.Add("-c:a");
                args.Add("aac");
                args.Add("-b:a");
                args.Add($"{audioKbps}k");
            }
            else
            {
                args.Add("-an");
            }

            args.Add("-movflags");
            args.Add("+faststart");
            args.Add(options.Output);
        }

        return psi;
    }

    private static async Task<(int ExitCode, List<string> StderrTail)> RunFfmpegProcessAsync(
        ProcessStartInfo psi,
        double durationSec,
        string? outputToDeleteOnCancel,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        using var proc = new Process { StartInfo = psi };
        proc.Start();

        var stderrTail = new Queue<string>(32);

        var stdoutTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await proc.StandardOutput.ReadLineAsync()) is not null)
            {
                if (progress is null || durationSec <= 0)
                    continue;

                string? valueStr = null;
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal))
                    valueStr = line.Substring("out_time_us=".Length);
                else if (line.StartsWith("out_time_ms=", StringComparison.Ordinal))
                    valueStr = line.Substring("out_time_ms=".Length);

                if (valueStr is not null &&
                    !valueStr.Equals("N/A", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(valueStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var us))
                {
                    var p = Math.Clamp(us / (durationSec * 1_000_000.0), 0.0, 1.0);
                    progress.Report(p);
                }
            }
        });

        var stderrTask = Task.Run(async () =>
        {
            string? line;
            while ((line = await proc.StandardError.ReadLineAsync()) is not null)
            {
                lock (stderrTail)
                {
                    if (stderrTail.Count >= 30)
                        stderrTail.Dequeue();
                    stderrTail.Enqueue(line);
                }
            }
        });

        try
        {
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            try { await Task.WhenAll(stdoutTask, stderrTask); } catch { }
            if (!string.IsNullOrEmpty(outputToDeleteOnCancel) && File.Exists(outputToDeleteOnCancel))
            {
                try { File.Delete(outputToDeleteOnCancel); } catch { }
            }
            throw;
        }

        await Task.WhenAll(stdoutTask, stderrTask);
        lock (stderrTail)
        {
            return (proc.ExitCode, stderrTail.ToList());
        }
    }
}
