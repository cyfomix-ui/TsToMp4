using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using TsToMp4Gui;

internal static class Program
{
    private static string Root = "";
    [STAThread]
    static int Main(string[] args)
    {
        try { Root = Path.GetFullPath(args[0]);
            if(args.Length>1&&args[1]=="--live-real"){SynchronizationContext.SetSynchronizationContext(null);PolicyTests.LiveRealAsync(Root).GetAwaiter().GetResult();return 0;}
            if(args.Length>1&&args[1]=="--cached-real"){SynchronizationContext.SetSynchronizationContext(null);PolicyTests.CachedRealAsync(Root).GetAwaiter().GetResult();return 0;}
            if(args.Length>1&&args[1]=="--policy-only"){SynchronizationContext.SetSynchronizationContext(null);PolicyTests.SyntheticAsync(Root).GetAwaiter().GetResult();return 0;}
 if(args.Length>1&&args[1]=="--taskbar-only"){TaskbarTests.Run();return 0;}
 Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException); Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); if(args.Length>1&&args[1]=="--color-only"){SynchronizationContext.SetSynchronizationContext(null);var colorDir=Path.Combine(Root,"_Worker","color_validation",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(colorDir);CmTests.VerifyColorProtection(colorDir,new LogoCutEngine(ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe"))).GetAwaiter().GetResult();return 0;} if(args.Length>1 && args[1]=="--layout-docs"){DocumentationScreenshots.Run(Root);return 0;} VerifyStartup(); Render(); if(args.Length>2 && args[1]=="--review-render"){CmTests.RenderReview(Root,args[2]);return 0;} if(args.Length>1 && args[1]=="--cm-only"){SynchronizationContext.SetSynchronizationContext(null);CmTests.RunAsync(Root).GetAwaiter().GetResult();return 0;} if(args.Length > 1 && args[1] == "--render-only") return 0; if(args.Length > 1 && args[1] == "--ui-only") { UiConversion(); return 0; } SynchronizationContext.SetSynchronizationContext(null); RunAsync().GetAwaiter().GetResult(); UiConversion(); SynchronizationContext.SetSynchronizationContext(null); CmTests.RunAsync(Root).GetAwaiter().GetResult(); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    static void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: " + name); }
    static void Render()
    {
        using var form = new MainForm();
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.Show(); Application.DoEvents();
        form.DrawToBitmap(bitmap, new Rectangle(0, 0, form.Width, form.Height));
        Directory.CreateDirectory(Path.Combine(Root, "_Worker", "gui_validation"));
        bitmap.Save(Path.Combine(Root, "_Worker", "gui_validation", "gui_v0.0.11.png"));
        Check(form.Text == AppBranding.Title && AppBranding.Version == "0.0.11", "GUI title matches EXE version V0.0.11");
        VerifyDarkUi(form);
        VerifyFeedback(form);
        CmTests.VerifyChecks(form);
        VerifyDurationColumnsAndMarquee(form);
        VerifyListMetadata();
        Check(form.Icon is not null, "main form has custom icon");
        using var splash = new SplashForm();
        splash.Show(); Application.DoEvents();
        using var splashBitmap = new Bitmap(splash.Width, splash.Height);
        splash.DrawToBitmap(splashBitmap, new Rectangle(0, 0, splash.Width, splash.Height));
        splashBitmap.Save(Path.Combine(Root, "_Worker", "gui_validation", "splash_v0.0.11.png"));
        Check(splash.Text == AppBranding.Title, "splash version matches EXE");
        var controls = Descendants(form).ToArray();
        Check(controls.Any(c => c.Text == "今すぐ停止") && controls.Any(c => c.Text == "次で停止"), "GUI provides both stop modes");
    }
    static void VerifyDarkUi(MainForm form)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Field(string name) => typeof(MainForm).GetField(name, flags)!.GetValue(form)!;
        Check(form.ClientSize.Height <= (int)(700 * form.DeviceDpi / 96f), "compact window is about two thirds of former height");
        Check(form.BackColor == DarkTheme.Background, "dark mode is the default");
        var combos = new[] { (DarkComboBox)Field("_encoder"), (DarkComboBox)Field("_quality"), (DarkComboBox)Field("_scale") };
        foreach (var combo in combos) {
            var drawn = 0;
            DrawItemEventHandler count = (_, e) => { if (combo.DroppedDown && e.Index >= 0) drawn++; };
            combo.DrawItem += count;
            combo.Focus(); combo.DroppedDown = true; Application.DoEvents();
            Check(drawn > 0, "expanded dropdown uses our contrast-safe renderer: " + combo.Items.Count + " options");
            combo.SelectedIndex = combo.Items.Count - 1; Application.DoEvents(); combo.DroppedDown = false;
            Check(combo.SelectedIndex == combo.Items.Count - 1, "dropdown selection remains readable and selectable");
            combo.DrawItem -= count;
        }
        using var gallery = new Bitmap(600, 192);
        using(var g = Graphics.FromImage(gallery)) {
            var states = new[] { (false,true,"通常の候補: 高画質（容量大きめ）"), (true,true,"選択中: 標準（バランス）"), (false,false,"無効状態: 小容量（画質控えめ）"), (true,false,"無効・選択中: 自動（GPUを優先）") };
            for(var i = 0; i < states.Length; i++) {
                var state = states[i]; var colors = DarkComboBox.Colors(state.Item1,state.Item2);
                combos[0].DrawOption(g, new Rectangle(0, i * 48, 600, 48), state.Item3, state.Item1,state.Item2);
                Check(Contrast(colors.Foreground,colors.Background) >= 4.5, "dropdown text contrast at least 4.5:1 for state " + i);
            }
        }
        gallery.Save(Path.Combine(Root,"_Worker","gui_validation","dropdown_states_v0.0.11.png"));
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{true});
        var input = (TextBox)Field("_input");
        Check(input.Enabled && input.ReadOnly && input.ForeColor == DarkTheme.Text, "running input paths retain readable text while locked");
        Check(combos.All(c=>!c.Enabled), "encoders and quality cannot change during conversion");
        var number = (DarkNumericUpDown)Field("_offset"); var original = number.Value; number.UpButton();
        Check(number.Value == original && number.Enabled, "locked numeric setting remains readable and cannot spin");
        using var disabled = new Bitmap(form.Width,form.Height); form.DrawToBitmap(disabled,new Rectangle(0,0,form.Width,form.Height));
        disabled.Save(Path.Combine(Root,"_Worker","gui_validation","gui_locked_v0.0.11.png"));
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{false});
        var grid = (DataGridView)Field("_files");
        Check(Contrast(grid.DefaultCellStyle.SelectionForeColor,grid.DefaultCellStyle.SelectionBackColor)>=4.5,"selected file row has readable text");
        foreach(var combo in combos) combo.SelectedIndex=0;
    }
    static double Contrast(Color foreground,Color background)
    {
        double L(Color c) {
            double F(byte v) { var s=v/255d; return s<=.04045 ? s/12.92 : Math.Pow((s+.055)/1.055,2.4); }
            return .2126*F(c.R)+.7152*F(c.G)+.0722*F(c.B);
        }
        var a=L(foreground); var b=L(background); return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);
    }
    static void VerifyFeedback(MainForm form)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Field(string name) => typeof(MainForm).GetField(name,flags)!.GetValue(form)!;
        var split = (SplitContainer)Field("_split"); var before = split.Panel2.Height;
        split.SplitterDistance = Math.Max(split.Panel1MinSize,split.SplitterDistance-15);
        Check(split.Panel2.Height > before, "splitter resizes file list and log independently");
        var grid = (DataGridView)Field("_files"); var rows = (Dictionary<string,DataGridViewRow>)Field("_rows");
        grid.Rows.Clear(); rows.Clear();
        foreach(var name in new[]{"テスト1.ts","テスト2.ts"}) { var row=grid.Rows[grid.Rows.Add(true,false,name,"1 MB","待機","—","—")]; rows[name]=row; row.Tag=name; }
        typeof(MainForm).GetField("_plannedCount",flags)!.SetValue(form,2);
        void Event(string json) { using var doc=JsonDocument.Parse(json); form.HandleEvent(doc.RootElement); }
        Event("{\"type\":\"file\",\"path\":\"テスト1.ts\"}");
        Event("{\"type\":\"duration\",\"seconds\":100,\"video\":\"test\",\"audio\":\"test\"}");
        Event("{\"type\":\"progress\",\"seconds\":50,\"speed\":\"2x\"}");
        Check(((ProgressBar)Field("_fileProgress")).Value==50 && ((ProgressBar)Field("_totalProgress")).Value==0,"conversion bar and whole-file bar report independent progress");
        Event("{\"type\":\"result\",\"path\":\"テスト1.ts\",\"status\":\"ok\",\"message\":\"完了\",\"inputBytes\":100,\"outputBytes\":50,\"inputSeconds\":100,\"outputSeconds\":60}");
        Check(((ProgressBar)Field("_totalProgress")).Value==50,"file progress counts completed files");
        Event("{\"type\":\"fatal\",\"message\":\"テストエラー: 変換できません\"}");
        var log=(RichTextBox)Field("_log"); var index=log.Text.IndexOf("テストエラー",StringComparison.Ordinal); log.Select(index,1);
        Check(log.SelectionColor==Color.FromArgb(255,159,159),"error log is red");
        Check(((Label)Field("_current")).ForeColor==Color.FromArgb(255,159,159),"error status is red");
        using var b=new Bitmap(form.Width,form.Height); form.DrawToBitmap(b,new Rectangle(0,0,form.Width,form.Height));
        b.Save(Path.Combine(Root,"_Worker","gui_validation","feedback_v0.0.11.png"));
    }
    static void VerifyDurationColumnsAndMarquee(MainForm form)
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var grid=(DataGridView)typeof(MainForm).GetField("_files",flags)!.GetValue(form)!;
        var heading=(Label)typeof(MainForm).GetField("_heading",flags)!.GetValue(form)!;
        Check(heading.Text=="TS to MP4変換（CM Cut)"&&heading.Font.Size>=20&&heading.ForeColor==Color.FromArgb(135,240,170),"header uses requested larger bright green title");
        Check(grid.Columns["sourceDuration"].DisplayIndex==grid.Columns["size"].DisplayIndex+1&&grid.Columns["outputDuration"].DisplayIndex==grid.Columns["ratio"].DisplayIndex+1,"source and output playback columns appear beside their sizes");
        Check(grid.Rows[0].Cells["sourceDuration"].Value?.ToString()=="00:01:40"&&grid.Rows[0].Cells["outputDuration"].Value?.ToString()=="00:01:00","completion displays original and final playback durations independently");
        Check(grid.Columns["name"].Width<grid.ClientSize.Width*.65,"filename column leaves space for both playback times");
        var original=grid.Rows[0].Cells["name"].Value;var longName=string.Concat(Enumerable.Repeat("長いファイル名の表示を確認します_",12))+"末尾.mp4";
        grid.Rows[0].Cells["name"].Value=longName;grid.CurrentCell=grid.Rows[0].Cells["name"];grid.Rows[0].Selected=true;
        var before=new Bitmap(grid.Width,grid.Height);grid.DrawToBitmap(before,new Rectangle(Point.Empty,before.Size));
        var offset=typeof(MainForm).GetField("_nameOffset",flags)!;var deadline=DateTime.UtcNow.AddSeconds(3);
        while(Convert.ToDouble(offset.GetValue(form))<=0&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(20);}
        Check(Convert.ToDouble(offset.GetValue(form))>0,"real timer scrolls a selected long filename to the left");
        using var after=new Bitmap(grid.Width,grid.Height);grid.DrawToBitmap(after,new Rectangle(Point.Empty,after.Size));
        var duration=grid.GetCellDisplayRectangle(grid.Columns["outputDuration"].Index,0,false);
        var unchanged=true;for(var y=duration.Top+2;y<duration.Bottom-2;y+=3)for(var x=duration.Left+2;x<duration.Right-2;x+=3)if(before.GetPixel(x,y)!=after.GetPixel(x,y))unchanged=false;
        Check(unchanged&&grid.Rows[0].Cells["name"].Value?.ToString()==longName,"filename scrolling leaves output time and original filename value intact");before.Dispose();
        grid.CurrentCell=grid.Rows[1].Cells["name"];grid.Rows[1].Selected=true;
        Check(Convert.ToDouble(offset.GetValue(form))==0,"changing selected row resets filename scrolling");
        grid.Rows[0].Cells["name"].Value=original;
        using var picture=new Bitmap(form.Width,form.Height);form.DrawToBitmap(picture,new Rectangle(Point.Empty,picture.Size));picture.Save(Path.Combine(Root,"_Worker","gui_validation","duration_columns_v0.0.11.png"));
    }
    static void VerifyListMetadata()
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var folder=Path.Combine(Root,"_Worker","gui_validation","metadata-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var cmFolder=Path.Combine(folder,"CM");Directory.CreateDirectory(cmFolder);
        var source=Path.Combine(folder,"正常.mp4");var cut=Path.Combine(cmFolder,"cut.mp4");
        // A fresh checkout must not depend on a previous run's CM fixtures.
        var previousContext=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(null);
        try {
            foreach(var media in new[]{(source,"2"),(cut,"1")})
                Check(Exec(ConversionRunner.FindTool("ffmpeg"),"-v","error","-f","lavfi","-i","testsrc2=size=320x180:rate=10","-t",media.Item2,"-c:v","libx264","-preset","ultrafast",media.Item1).GetAwaiter().GetResult()==0,"create independent metadata fixture");
        } finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
        File.WriteAllText(Path.Combine(folder,"破損.mp4"),"not a video");
        File.WriteAllText(Path.Combine(cmFolder,"saved.edit.json"),JsonSerializer.Serialize(new CutPlan{Source=Path.Combine(folder,"正常.mp4"),Output=cut,Duration=16,Segments=new(){new(2,6),new(9,14)}}));
        using var form=new MainForm();((TextBox)typeof(MainForm).GetField("_input",flags)!.GetValue(form)!).Text=folder;
        ((TextBox)typeof(MainForm).GetField("_cmOutput",flags)!.GetValue(form)!).Text=cmFolder;
        var refresh=typeof(MainForm).GetMethod("RefreshFiles",flags)!;refresh.Invoke(form,new object[]{false});
        var grid=(DataGridView)typeof(MainForm).GetField("_files",flags)!.GetValue(form)!;var stale=grid.Rows[0];refresh.Invoke(form,new object[]{false});
        form.Show();var deadline=DateTime.UtcNow.AddSeconds(10);
        while((grid.Rows.Cast<DataGridViewRow>().Any(row=>row.Cells["sourceDuration"].Value?.ToString()=="取得中")||grid.Rows.Cast<DataGridViewRow>().Single(row=>row.Cells["name"].Value?.ToString()=="正常.mp4").Cells["outputDuration"].Value?.ToString()=="—")&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(20);}
        var good=grid.Rows.Cast<DataGridViewRow>().Single(row=>row.Cells["name"].Value?.ToString()=="正常.mp4");var bad=grid.Rows.Cast<DataGridViewRow>().Single(row=>row.Cells["name"].Value?.ToString()=="破損.mp4");
        Check(System.Text.RegularExpressions.Regex.IsMatch(good.Cells["sourceDuration"].Value?.ToString()??"",@"^\d{2,}:\d{2}:\d{2}$")&&bad.Cells["sourceDuration"].Value?.ToString()=="取得不可","list loads real playback time asynchronously and tolerates corrupt input");
        Check(stale.DataGridView is null&&good.Cells["outputDuration"].Value?.ToString() is not (null or "—")&&good.Cells["outputDuration"].Value?.ToString()!=good.Cells["sourceDuration"].Value?.ToString(),"list refresh restores actual cut length from existing edit record and discards stale probes");
        form.Close();
    }
    static void VerifyStartup()
    {
        using var context = new StartupContext();
        using var timer = new System.Windows.Forms.Timer { Interval = 30 };
        var clock = Stopwatch.StartNew();
        var sawSplash = false; var sawMain = false; var timedOut = false;
        timer.Tick += (_, _) => {
            if (context.MainForm is SplashForm splash && splash.Visible) sawSplash = true;
            if (context.MainForm is MainForm main && main.Visible) { sawMain = true; main.Close(); }
            if (clock.Elapsed.TotalSeconds > 15) { timedOut = true; context.ExitThread(); }
        };
        timer.Start(); Application.Run(context); timer.Stop();
        Check(!timedOut && sawSplash && sawMain, "startup shows splash then automatically opens main form");
        Check(clock.Elapsed.TotalMilliseconds >= 1350, "splash remains visible for about 1.4 seconds");
    }
    static IEnumerable<Control> Descendants(Control parent) { foreach (Control c in parent.Controls) { yield return c; foreach(var child in Descendants(c)) yield return child; } }
    static async Task<int> Exec(string exe, params string[] args)
    {
        using var p = new Process { StartInfo = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        foreach(var a in args) p.StartInfo.ArgumentList.Add(a);
        p.Start(); var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(); await output; var err = await error; if (p.ExitCode != 0) Console.Error.WriteLine(err);
        return p.ExitCode;
    }
    static JobConfig Job(string caseName, string[] files, string encoder="x264", bool move=false)
    {
        var id=Guid.NewGuid().ToString("N");
        var dir=Path.Combine(Root,"_Worker","gui_validation",caseName,id);
        Directory.CreateDirectory(dir);
        return new(files,Path.Combine(dir,"output"),ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe"),encoder,"balanced","keep",true,0,move,id,Path.Combine(dir,"run"),Path.Combine(dir,"run","stop-after-file"));
    }
    static async Task<(int Code,List<JsonElement> Events)> Run(JobConfig job, string? stopMode = null)
    {
        using var runner=new ConversionRunner(); var events=new List<JsonElement>();
        var work=runner.RunAsync(job);
        var stopped=false; var deadline=DateTime.UtcNow.AddSeconds(90);
        while(!work.IsCompleted) {
            Drain(); if(DateTime.UtcNow>deadline) {runner.StopNow();throw new Exception("worker timed out");}
            await Task.Delay(30);
        }
        var code=await work; Drain();
        if(stopMode is not null) Check(stopped,"stop command delivered during encoding: "+stopMode);
        return(code,events);
        void Drain() {
            while(runner.Lines.TryDequeue(out var entry)) {
                var line = entry.Text;
                if(!line.StartsWith("@@TSGUI@@"))continue;
                using var d=JsonDocument.Parse(line[9..]); var e=d.RootElement.Clone(); events.Add(e);
                if(!stopped && stopMode is not null && e.GetProperty("type").GetString()=="progress") {
                    if(stopMode=="now") runner.StopNow(); else runner.StopAfterFile(); stopped=true;
                }
            }
        }
    }

    static void UiConversion()
    {
        var input = Directory.GetDirectories(Path.Combine(Root, "_Worker", "gui_validation"), "media *").Last();
        using var form = new MainForm();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Field(string name) => typeof(MainForm).GetField(name, flags)!.GetValue(form)!;
        ((TextBox)Field("_input")).Text = input;
        ((TextBox)Field("_output")).Text = Path.Combine(input, "ui-output-" + Guid.NewGuid().ToString("N"));
        ((ComboBox)Field("_encoder")).SelectedIndex = 4;
        ((CheckBox)Field("_moveSource")).Checked=false;
        ((ComboBox)Field("_detection")).SelectedIndex=3;
        ((ComboBox)Field("_policy")).SelectedIndex=1;
        ((CheckBox)Field("_guardCuts")).Checked=true;
        ((NumericUpDown)Field("_expectedMinutes")).Value=24;
        ((NumericUpDown)Field("_toleranceMinutes")).Value=2;
        form.Show(); Application.DoEvents();
        // SaveSettings is a real UI behavior; back up/restore user preferences around integration test.
        var settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TsToMp4", "settings.json");
        var previous = File.Exists(settingsPath) ? File.ReadAllBytes(settingsPath) : null;
        try {
            typeof(MainForm).GetMethod("RefreshFiles",flags)!.Invoke(form,new object[]{true});
            var task = (Task)typeof(MainForm).GetMethod("StartConversionAsync", flags)!.Invoke(form, null)!;
            var deadline = DateTime.UtcNow.AddSeconds(90); var pictured = false;
            while(!task.IsCompleted) {
                Application.DoEvents(); Thread.Sleep(20);
                if(!pictured && ((ProgressBar)Field("_fileProgress")).Value > 0) {
                    using var b = new Bitmap(form.Width, form.Height); form.DrawToBitmap(b, new Rectangle(0, 0, form.Width, form.Height));
                    b.Save(Path.Combine(Root,"_Worker","gui_validation","gui_running_v0.0.11.png")); pictured = true;
                }
                if(DateTime.UtcNow > deadline) throw new Exception("UI conversion timeout");
            }
            task.GetAwaiter().GetResult(); Application.DoEvents();
            using(var saved=JsonDocument.Parse(File.ReadAllText(settingsPath)))Check(saved.RootElement.GetProperty("DetectionMode").GetString()=="3s","selected detection accuracy is saved for future launches");
            using(var restored=new MainForm()){
                Check(((ComboBox)typeof(MainForm).GetField("_detection",flags)!.GetValue(restored)!).SelectedIndex==3,"detection accuracy restores on next launch");
                Check(((ComboBox)typeof(MainForm).GetField("_policy",flags)!.GetValue(restored)!).SelectedIndex==1&&((NumericUpDown)typeof(MainForm).GetField("_expectedMinutes",flags)!.GetValue(restored)!).Value==24&&((CheckBox)typeof(MainForm).GetField("_guardCuts",flags)!.GetValue(restored)!).Checked,"policy, expected duration and guard restore on next launch");
            }
            var rows=(Dictionary<string,DataGridViewRow>)Field("_rows");
            Check(rows.Values.Where(row=>row.Cells["status"].Value?.ToString()=="完了").All(row=>row.Cells["sourceDuration"].Value?.ToString()=="00:00:12"&&row.Cells["outputDuration"].Value?.ToString()=="00:00:12"),"actual conversion results show measured source and output playback durations");
            Check(pictured,"actual GUI receives and renders live worker progress");
            Check(((Label)Field("_current")).Text.Contains("一部失敗") && ((ProgressBar)Field("_totalProgress")).Value == 100,"actual GUI completes batch and reports corrupt input: "+((Label)Field("_current")).Text+" / "+((ProgressBar)Field("_totalProgress")).Value+" / "+((RichTextBox)Field("_log")).Text);
            using var bitmap = new Bitmap(form.Width, form.Height); form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height)); bitmap.Save(Path.Combine(Root,"_Worker","gui_validation","gui_completed_v0.0.11.png"));
        } finally { if(previous is not null) File.WriteAllBytes(settingsPath,previous); else if(File.Exists(settingsPath))File.Delete(settingsPath); }
    }

    static async Task RunAsync()
    {
        var testRoot=Path.Combine(Root,"_Worker","gui_validation","media "+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(testRoot);
        var first=Path.Combine(testRoot,"01_日本語 ' & テスト.ts"); var second=Path.Combine(testRoot,"02_次の動画.ts");
        Check(await Exec(ConversionRunner.FindTool("ffmpeg"),"-v","error","-f","lavfi","-i","testsrc2=size=640x360:rate=30","-f","lavfi","-i","sine=frequency=1000:sample_rate=48000","-t","12","-c:v","mpeg2video","-b:v","2M","-c:a","mp2","-f","mpegts",first)==0,"create synthetic TS with video/audio and Japanese quoted path");
        File.Copy(first,second);
        var normal=Job("normal",new[]{first,second}); var result=await Run(normal);
        Check(result.Code==0 && result.Events.Count(e=>e.GetProperty("type").GetString()=="result" && e.GetProperty("status").GetString()=="ok")==2,"two real conversions finish successfully");
        Check(result.Events.Any(e=>e.GetProperty("type").GetString()=="progress" && e.GetProperty("seconds").GetDouble()>0),"worker emits measured FFmpeg progress");
        Check(File.Exists(first)&&File.Exists(second),"default preserves original TS files");
        var output=Path.Combine(normal.Output,Path.GetFileNameWithoutExtension(first)+".mp4");
        Check(await Exec(ConversionRunner.FindTool("ffprobe"),"-v","error","-show_entries","stream=codec_name,width,height","-of","json",output)==0,"generated MP4 is readable by ffprobe");
        var before=File.ReadAllBytes(output); result=await Run(normal);
        Check(result.Code==0 && result.Events.Count(e=>e.GetProperty("type").GetString()=="result" && e.GetProperty("status").GetString()=="ok")==2 && before.SequenceEqual(File.ReadAllBytes(output)) && File.Exists(Path.Combine(normal.Output,Path.GetFileNameWithoutExtension(first)+"+1.mp4")),"existing MP4 files are preserved and new numbered MP4 files are saved");
        var after=Job("stop_after",new[]{first,second}); result=await Run(after,"after");
        Check(result.Code==0 && File.Exists(Path.Combine(after.Output,Path.GetFileNameWithoutExtension(first)+".mp4")) && !File.Exists(Path.Combine(after.Output,Path.GetFileNameWithoutExtension(second)+".mp4")),"stop after current file saves it and leaves next file untouched");
        var now=Job("stop_now",new[]{first,second},"x265"); result=await Run(now,"now");
        Check(result.Code!=0 && !Directory.EnumerateFiles(now.Output,"*.mp4").Any(),"immediate stop does not publish incomplete MP4");
        Check(File.Exists(first)&&File.Exists(second),"stopping leaves originals intact");
        var bad=Path.Combine(testRoot,"00_壊れた.ts"); File.WriteAllText(bad,"not a transport stream");
        var errors=Job("error_continue",new[]{bad,first}); result=await Run(errors);
        Check(result.Code==2 && result.Events.Any(e=>e.GetProperty("type").GetString()=="result" && e.GetProperty("status").GetString()=="error") && result.Events.Any(e=>e.GetProperty("type").GetString()=="result" && e.GetProperty("status").GetString()=="ok"),"bad input is reported and subsequent valid file still converts");
        var moveDir=Path.Combine(testRoot,"move"); Directory.CreateDirectory(moveDir); var moving=Path.Combine(moveDir,"move.ts"); File.Copy(first,moving);
        var move=Job("move_source",new[]{moving},move:true); result=await Run(move);
        Check(result.Code==0 && !File.Exists(moving) && File.Exists(Path.Combine(moveDir,"TS","move.ts")),"source archiving occurs only when explicitly enabled after success");
        var nvenc=Job("auto_gpu",new[]{first},"auto"); result=await Run(nvenc);
        Check(result.Code==0 && result.Events.Any(e=>e.GetProperty("type").GetString()=="encoder"),"automatic GPU selection and real conversion succeed");
    }
}
