using System.Globalization;
using System.Runtime.InteropServices;

namespace UmazVideoCompressor;

internal static class CliRunner
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private const int ATTACH_PARENT_PROCESS = -1;

    public static int Run(string[] args)
    {
        if (!Console.IsOutputRedirected)
        {
            AttachConsole(ATTACH_PARENT_PROCESS);
        }

        if (args.Length < 4)
        {
            Console.Error.WriteLine("Usage: --cli <input> <target> <MB|GB> <cpu|nvidia|amd> [h264|h265] [output]");
            return 1;
        }

        var input = args[0];
        if (!double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var targetVal) || targetVal <= 0)
        {
            Console.Error.WriteLine($"Invalid target size: {args[1]}");
            return 1;
        }

        var unit = args[2].ToUpperInvariant();
        if (unit != "MB" && unit != "GB")
        {
            Console.Error.WriteLine($"Invalid unit '{args[2]}'. Use MB or GB.");
            return 1;
        }

        EncoderKind encoder;
        switch (args[3].ToLowerInvariant())
        {
            case "cpu": encoder = EncoderKind.Cpu; break;
            case "nvidia": encoder = EncoderKind.Nvidia; break;
            case "amd": encoder = EncoderKind.Amd; break;
            default:
                Console.Error.WriteLine($"Invalid encoder '{args[3]}'. Use cpu, nvidia, or amd.");
                return 1;
        }

        var codec = Codec.H264;
        if (args.Length >= 5 && !string.IsNullOrWhiteSpace(args[4]))
        {
            switch (args[4].ToLowerInvariant())
            {
                case "h264": codec = Codec.H264; break;
                case "h265": codec = Codec.H265; break;
                default:
                    Console.Error.WriteLine($"Invalid codec '{args[4]}'. Use h264 or h265.");
                    return 1;
            }
        }

        string output;
        if (args.Length >= 6 && !string.IsNullOrWhiteSpace(args[5]))
        {
            output = args[5];
        }
        else
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".";
            var stem = Path.GetFileNameWithoutExtension(input);
            output = Path.Combine(dir, $"{stem}_compressed.mp4");
        }

        if (!FfmpegLocator.IsAvailable())
        {
            Console.Error.WriteLine("Error: ffmpeg.exe and ffprobe.exe are required in the ffmpeg\\ folder or PATH.");
            return 1;
        }

        double targetBytes = targetVal * (unit == "GB" ? 1024.0 * 1024.0 * 1024.0 : 1024.0 * 1024.0);

        try
        {
            var info = MediaProbe.ProbeAsync(input).GetAwaiter().GetResult();
            var options = new CompressOptions(input, output, targetBytes, encoder, codec, AutoDownscale: true);

            int lastBucket = -1;
            var progress = new SyncProgress<double>(p =>
            {
                int bucket = Math.Clamp((int)(p * 10) * 10, 0, 100);
                if (bucket > lastBucket)
                {
                    lastBucket = bucket;
                    Console.WriteLine($"Progress: {bucket}%");
                }
            });
            var status = new SyncProgress<string>(msg => Console.WriteLine(msg));

            var result = Compressor.RunAsync(options, info, progress, status, CancellationToken.None)
                .GetAwaiter().GetResult();

            if (!string.IsNullOrEmpty(result.Warning))
                Console.WriteLine($"Warning: {result.Warning}");

            Console.WriteLine($"RESULT size={result.FinalSizeBytes} target={(long)targetBytes}");
            return 0;
        }
        catch (EncoderUnavailableException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;
        public SyncProgress(Action<T> handler) => _handler = handler;
        public void Report(T value) => _handler(value);
    }
}
