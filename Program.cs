namespace UmazVideoCompressor;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--cli")
        {
            return CliRunner.Run(args.Skip(1).ToArray());
        }

        ApplicationConfiguration.Initialize();
        var initialFile = args.FirstOrDefault(File.Exists);
        Application.Run(new MainForm(initialFile));
        return 0;
    }
}
