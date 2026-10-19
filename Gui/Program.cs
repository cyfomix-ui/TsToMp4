namespace TsToMp4Gui;
internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // 配布されたEXEだけで内蔵ワーカーの実動作を確認するためのバッチ入口。
        if (args.Length == 2 && args[0] == "--run-job")
        {
            try
            {
                var job = System.Text.Json.JsonSerializer.Deserialize<JobConfig>(File.ReadAllText(args[1]))
                    ?? throw new InvalidOperationException("Invalid job configuration.");
                using var runner = new ConversionRunner();
                var code = runner.RunAsync(job).GetAwaiter().GetResult();
                File.WriteAllText(Path.Combine(job.RunDirectory, "result.json"),
                    System.Text.Json.JsonSerializer.Serialize(new { ExitCode = code, Lines = runner.Lines.ToArray() }));
                return code;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "TsToMp4", MessageBoxButtons.OK, MessageBoxIcon.Error);
        using var context = new StartupContext();
        Application.Run(context);
        return 0;
    }
}
