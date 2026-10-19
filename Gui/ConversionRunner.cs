using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("TsToMp4Gui.Tests")]
namespace TsToMp4Gui;

internal sealed record FileStep(string Path, bool Mp4, bool Cm, string ExistingMp4 = "");

internal sealed record JobConfig(string[] Files, string Output, string Ffmpeg, string Ffprobe,
    string Encoder, string Quality, string Scale, bool Deinterlace, double AudioOffset, bool MoveSource,
    string RunId, string RunDirectory, string StopFile, FileStep[]? Steps = null, string CmOutput = "", string LogoProfile = "", string DetectionMode = "1s", string CutPolicy = "strict", bool GuardCuts = true, double ExpectedMinutes = 0, double ToleranceMinutes = 2);

internal sealed record RunnerLine(string Text, bool IsError);

internal sealed class ConversionRunner : IDisposable
{
    private Process? _process;
    private JobConfig? _config;
    private readonly CancellationTokenSource _cancel = new();
    private readonly object _logLock = new();
    private StreamWriter? _log;
    public ConcurrentQueue<RunnerLine> Lines { get; } = new();
    public string RunDirectory { get; private set; } = "";
    public bool Cancelled { get; private set; }
    public string StopFile => _config?.StopFile ?? Path.Combine(RunDirectory, "stop-after-file");
    public static string FindPowerShell()
    {
        // PATHをシェルとして解釈せず、実在する実行ファイルを探す。
        var candidates = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "pwsh.exe") };
        candidates.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p.Trim('"'), "pwsh.exe")));
        return candidates.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("PowerShell 7が必要です。pwsh.exeをインストールしてください。");
    }
    public static string FindTool(string name)
    {
        var local = Path.Combine(AppContext.BaseDirectory, name + ".exe");
        if (File.Exists(local)) return local;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p.Trim('"'), name + ".exe"))
            .FirstOrDefault(File.Exists) ?? name;
    }
    public async Task<int> RunAsync(JobConfig config, string? workerPath = null)
    {
        _config = config;
        RunDirectory = config.RunDirectory;
        Directory.CreateDirectory(RunDirectory);
        var configPath = Path.Combine(RunDirectory, "job.json");
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        workerPath ??= await ExtractWorkerAsync(RunDirectory);
        if (!File.Exists(workerPath)) throw new FileNotFoundException("変換スクリプトが見つかりません。", workerPath);
        // PowerShell自身の診断も、スクリプト実行前からUTF-8に統一する。
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var bootstrap = "[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false); " +
            "$OutputEncoding = [Console]::OutputEncoding; & " + Quote(workerPath) + " -ConfigPath " + Quote(configPath) + "; exit $LASTEXITCODE";
        var start = new ProcessStartInfo(FindPowerShell()) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(workerPath)!
        };
        foreach (var arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-OutputFormat", "Text", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(bootstrap)) })
            start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        _process = process;
        _log = new StreamWriter(Path.Combine(RunDirectory, "session.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
        try {
            if (Cancelled) return -1;
            if (!process.Start()) throw new InvalidOperationException("変換ワーカーを起動できませんでした。");
            var stdout = PumpAsync(process.StandardOutput, false);
            var stderr = PumpAsync(process.StandardError, true);
            if (Cancelled) StopNow();
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            return process.ExitCode;
        } finally { _process = null; lock (_logLock) { _log?.Dispose(); _log = null; } }
    }
    private static async Task<string> ExtractWorkerAsync(string runDirectory)
    {
        var directory = Path.Combine(runDirectory, "worker");
        Directory.CreateDirectory(directory);
        foreach (var name in new[] { "GuiWorker.ps1", "tstomp4.ps1" })
        {
            using var input = typeof(ConversionRunner).Assembly.GetManifestResourceStream("TsToMp4Gui.Worker." + name)
                ?? throw new InvalidOperationException("内蔵変換スクリプトがありません: " + name);
            await using var output = new FileStream(Path.Combine(directory, name), FileMode.Create, FileAccess.Write, FileShare.None);
            await input.CopyToAsync(output);
        }
        return Path.Combine(directory, "GuiWorker.ps1");
    }
    private async Task PumpAsync(StreamReader reader, bool isError)
    {
        while (await reader.ReadLineAsync() is { } line) {
            lock (_logLock) _log?.WriteLine((isError ? "[ERROR] " : "") + line);
            if(!isError && line.StartsWith("@@TSGUI@@",StringComparison.Ordinal)) {
                using var doc=JsonDocument.Parse(line[9..]);
                if(doc.RootElement.GetProperty("type").GetString()=="cm_request") {
                    await HandleCmRequestAsync(doc.RootElement.Clone());
                    continue;
                }
            }
            Lines.Enqueue(new RunnerLine(line, isError));
        }
    }
    private void Emit(object value)
    {
        var line="@@TSGUI@@"+JsonSerializer.Serialize(value);
        lock(_logLock)_log?.WriteLine(line);
        Lines.Enqueue(new RunnerLine(line,false));
    }
    private async Task HandleCmRequestAsync(JsonElement request)
    {
        var source=request.GetProperty("path").GetString()!;
        var media=request.GetProperty("media").GetString()!;
        var ack=Path.GetFullPath(request.GetProperty("ack").GetString()!);
        if(!ack.StartsWith(Path.GetFullPath(RunDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("CM応答先が実行フォルダ外です。");
        string status="ok",message="",output="";
        try {
            Emit(new{type="cm_media",path=source,media});
            var engine=new LogoCutEngine(request.GetProperty("ffmpeg").GetString()!,request.GetProperty("ffprobe").GetString()!);
            void Progress(string text,double percent)=>Emit(new{type="cm_progress",path=source,message=text,percent});
            var plan=await engine.DetectAsync(media,_config!.LogoProfile,Progress,_cancel.Token,_config.DetectionMode,_config.CutPolicy);
            plan.ReviewWarnings=LogoTemporalModel.Guard(plan,_config.GuardCuts,_config.ExpectedMinutes,_config.ToleranceMinutes);
            plan.VideoArgs=request.GetProperty("videoArgs").EnumerateArray().Select(v=>v.GetString()!).ToArray();
            var record=Path.Combine(RunDirectory,"cm_"+Guid.NewGuid().ToString("N")+".edit.json");
            await File.WriteAllTextAsync(record,JsonSerializer.Serialize(plan,LogoCutEngine.JsonOptions),_cancel.Token);
            Emit(new{type="cm_proof",path=source,record});
            if(plan.ReviewWarnings.Length>0)throw new ReviewRequiredException("削りすぎチェック: "+string.Join(" / ",plan.ReviewWarnings)+" ロゴ確認・編集から区間を確認してください。全編MP4は保存済みです。");
            var folder=string.IsNullOrWhiteSpace(_config.CmOutput)?Path.Combine(_config.Output,"CM"):_config.CmOutput;
            output=await engine.ExportAsync(plan,folder,plan.VideoArgs,Progress,_cancel.Token);
            Emit(new{type="cm_saved",path=source,output});
            message="MP4・CMカット完了";
        } catch(ReviewRequiredException ex){status="review";message=ex.Message;}
          catch(OperationCanceledException){status="cancelled";message="CM処理を中止しました。";}
          catch(Exception ex){status="error";message=ex.Message;}
        if(!_cancel.IsCancellationRequested) {
            var temp=ack+".tmp";await File.WriteAllTextAsync(temp,JsonSerializer.Serialize(new{status,message,output}));File.Move(temp,ack);
        }
    }
    public void StopAfterFile() { Directory.CreateDirectory(RunDirectory); File.WriteAllText(StopFile, "stop"); }
    public void StopNow()
    {
        Cancelled = true;
        _cancel.Cancel();
        // 他のffmpegや昨日からの処理は停止しない。このGUIが起動したプロセスツリーのみ。
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }
    public void Dispose() { StopNow(); }
}
