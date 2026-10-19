using System.Text.Json;
using System.Security.Cryptography;
using System.Reflection;
using TsToMp4Gui;
internal static class CmTests
{
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
    private static async Task<int> Exec(params string[] args){await LogoCutEngine.CaptureAsync(ConversionRunner.FindTool("ffmpeg"),args,CancellationToken.None);return 0;}
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr handle,uint message,IntPtr wParam,IntPtr lParam);
    private static void ClickCell(DataGridView grid,int row,string column,bool edge=false)
    {
        var bounds=grid.GetCellDisplayRectangle(grid.Columns[column].Index,row,false);
        var x=edge?bounds.Left+3:bounds.Left+bounds.Width/2;
        var y=bounds.Top+bounds.Height/2;
        Console.WriteLine($"CLICK {row}/{column}: {bounds} visible={grid.Visible} enabled={grid.Enabled} hit={grid.HitTest(x,y).RowIndex}/{grid.HitTest(x,y).ColumnIndex}");
        var position=new IntPtr((y<<16)|(x&0xffff));
        SendMessage(grid.Handle,0x201,new IntPtr(1),position);
        SendMessage(grid.Handle,0x202,IntPtr.Zero,position);
        Application.DoEvents();
    }
    internal static void VerifyChecks(MainForm form)
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var grid=(DataGridView)typeof(MainForm).GetField("_files",flags)!.GetValue(form)!;
        var rows=(Dictionary<string,DataGridViewRow>)typeof(MainForm).GetField("_rows",flags)!.GetValue(form)!;
        foreach(var row in rows.Values){row.Cells["mp4"].Value=true;row.Cells["cm"].Value=false;}
        Check(form.CollectSteps().All(s=>s.Mp4&&!s.Cm),"MP4 defaults on and CM defaults off");
        grid.CurrentCell=grid.Rows[0].Cells["name"];
        ClickCell(grid,1,"mp4");
        Check(!Convert.ToBoolean(grid.Rows[1].Cells["mp4"].Value)&&Convert.ToBoolean(grid.Rows[0].Cells["mp4"].Value),"first mouse click on another row toggles only its MP4 check");
        ClickCell(grid,1,"mp4");
        Check(Convert.ToBoolean(grid.Rows[1].Cells["mp4"].Value),"second mouse click restores MP4 without double toggling");
        ClickCell(grid,0,"cm",true);
        Check(Convert.ToBoolean(grid.Rows[0].Cells["cm"].Value)&&!Convert.ToBoolean(grid.Rows[1].Cells["cm"].Value)&&Convert.ToBoolean(grid.Rows[0].Cells["mp4"].Value),"CM cell edge click toggles only its own check");
        grid.CurrentCell=grid.Rows[0].Cells["cm"];
        SendMessage(grid.Handle,0x100,new IntPtr((int)Keys.Space),IntPtr.Zero);
        SendMessage(grid.Handle,0x101,new IntPtr((int)Keys.Space),IntPtr.Zero);
        Application.DoEvents();
        Check(!Convert.ToBoolean(grid.Rows[0].Cells["cm"].Value),"Space toggles the current checkbox once");
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{true});
        ClickCell(grid,0,"mp4");ClickCell(grid,0,"cm");
        SendMessage(grid.Handle,0x100,new IntPtr((int)Keys.Space),IntPtr.Zero);
        SendMessage(grid.Handle,0x101,new IntPtr((int)Keys.Space),IntPtr.Zero);
        Check(Convert.ToBoolean(grid.Rows[0].Cells["mp4"].Value)&&!Convert.ToBoolean(grid.Rows[0].Cells["cm"].Value),"mouse and keyboard cannot change checks while processing");
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{false});
        typeof(MainForm).GetMethod("ToggleColumn",flags)!.Invoke(form,new object[]{"mp4"});
        Check(form.CollectSteps().Length==0,"MP4 all-off leaves no selected tasks when CM is off");
        typeof(MainForm).GetMethod("ToggleColumn",flags)!.Invoke(form,new object[]{"cm"});
        Check(form.CollectSteps().All(s=>!s.Mp4&&s.Cm),"CM checks are independent of MP4 checks");
        void HeaderFlip(string column){
            var box=grid.GetCellDisplayRectangle(grid.Columns[column].Index,-1,false);
            var point=new IntPtr(((box.Top+box.Height/2)<<16)|(box.Left+box.Width/2));
            SendMessage(grid.Handle,0x200,IntPtr.Zero,point);
            SendMessage(grid.Handle,0x201,new IntPtr(1),point);SendMessage(grid.Handle,0x202,IntPtr.Zero,point);
            SendMessage(grid.Handle,0x203,new IntPtr(1),point);SendMessage(grid.Handle,0x202,IntPtr.Zero,point);Application.DoEvents();
        }
        HeaderFlip("mp4");Check(form.CollectSteps().All(s=>s.Mp4&&s.Cm),"MP4 header double-click turns all MP4 on independently");
        HeaderFlip("cm");Check(form.CollectSteps().All(s=>s.Mp4&&!s.Cm),"CM header double-click turns all CM off independently");
        HeaderFlip("mp4");Check(form.CollectSteps().Length==0,"second MP4 header double-click flips all off");
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{true});HeaderFlip("mp4");
        Check(form.CollectSteps().Length==0,"header double-click is locked during processing");typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{false});
        var target=grid.GetCellDisplayRectangle(grid.Columns["cm"].Index,0,false);
        SendMessage(grid.Handle,0x204,new IntPtr(2),new IntPtr(((target.Top+target.Height/2)<<16)|(target.Left+target.Width/2)));
        Check(grid.SelectedRows.Count==1&&grid.SelectedRows[0].Index==0&&!Convert.ToBoolean(grid.Rows[0].Cells["cm"].Value),"right-click selects target row without toggling its check");
        var context=(ContextMenuStrip)typeof(MainForm).GetField("_fileMenu",flags)!.GetValue(form)!;
        Check(context.Items.Cast<ToolStripItem>().Select(i=>i.Text).SequenceEqual(new[]{"ロゴ確認","編集","編集記録を開く…","出力を開く"}),"file context menu contains logo, edit, record and output actions");
        Check((string?)typeof(MainForm).GetField("_contextPath",flags)!.GetValue(form)==(string?)grid.Rows[0].Tag,"context actions target right-clicked file");
        var start=(Button)typeof(MainForm).GetField("_start",flags)!.GetValue(form)!;
        var move=(CheckBox)typeof(MainForm).GetField("_moveSource",flags)!.GetValue(form)!;
        Check(start.Font.Size>=12&&start.Height>=42&&start.Parent==move.Parent,"larger start button has move checkbox beside it");
        var logButton=(Button)typeof(MainForm).GetField("_openLogs",flags)!.GetValue(form)!;
        var right=logButton.Parent!;Check(right.ClientSize.Width-logButton.Right<=2*form.DeviceDpi/96,"log button is anchored at the right edge");
        var detection=(ComboBox)typeof(MainForm).GetField("_detection",flags)!.GetValue(form)!;
        Check(detection.Items.Count==4&&detection.Items[1]!.ToString()=="1秒検出、下地と同色の場合カットしない","detection dropdown exposes all four requested choices");
        var policy=(ComboBox)typeof(MainForm).GetField("_policy",flags)!.GetValue(form)!;
        var guard=(CheckBox)typeof(MainForm).GetField("_guardCuts",flags)!.GetValue(form)!;
        Check(policy.Items.Count==3&&policy.Items[0]!.ToString()!.Contains("半透明")&&guard.Text=="削りすぎを確認","GUI offers three cut policies and independent overcut guard");
        var source=Directory.EnumerateFiles(Path.Combine(Directory.GetCurrentDirectory(),"_Worker","cm_validation"),"*.mp4",SearchOption.AllDirectories).First();
        var plans=(Dictionary<string,CutPlan>)typeof(MainForm).GetField("_plans",flags)!.GetValue(form)!;
        var reviews=(Dictionary<string,CmReviewForm>)typeof(MainForm).GetField("_reviews",flags)!.GetValue(form)!;
        for(var row=0;row<2;row++){
            var key=(string)grid.Rows[row].Tag!;plans[key]=new CutPlan{Source=source,Duration=1,Segments=new(){new(0,1)},Location="確認用"};
            grid.CurrentCell=grid.Rows[row].Cells["name"];grid.Rows[row].Selected=true;
            typeof(MainForm).GetField("_contextPath",flags)!.SetValue(form,key);
            context.Items[row].PerformClick();Application.DoEvents();
            Check(reviews.TryGetValue(key,out var editor)&&editor.SourceKey==key,"context "+context.Items[row].Text+" opens exactly its target file");
            reviews[key].Close();
        }
        typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{true});
        context.Items[1].PerformClick();Application.DoEvents();
        Check(reviews[(string)grid.Rows[1].Tag!].Visible,"file review remains available while batch processing is active");
        reviews[(string)grid.Rows[1].Tag!].Close();typeof(MainForm).GetMethod("SetBusy",flags)!.Invoke(form,new object[]{false});

        Check(grid.Parent==((SplitContainer)typeof(MainForm).GetField("_split",flags)!.GetValue(form)!).Panel1,"list has no toolbar above its column headers");
        Check(grid.Columns["status"].Width<=100*form.DeviceDpi/96 && grid.Columns["percent"].Width<=80*form.DeviceDpi/96,"status and progress columns are compact");
    }
    internal static async Task VerifyColorProtection(string folder,LogoCutEngine engine)
    {
        var raw=Path.Combine(folder,"colors.rgb");var video=Path.Combine(folder,"colors.mp4");
        await using(var stream=File.Create(raw))for(var i=0;i<160;i++){
            var frame=new byte[480*270*3];
            for(var y=0;y<270;y++)for(var x=0;x<480;x++){
                var at=(y*480+x)*3;var level=(byte)(90+25*Math.Sin(x/19d+i*.7)+25*Math.Cos(y/17d-i*.4));
                frame[at]=level;frame[at+1]=level;frame[at+2]=level;
                if(y<62&&x>345&&i>=60&&i<90){frame[at]=i<80?(byte)235:(byte)10;frame[at+1]=i<80?(byte)235:(byte)80;frame[at+2]=i<80?(byte)235:(byte)220;}
                if((i>=20&&i<60||i>=90&&i<140)&&y>=15&&y<38&&x>=390&&x<448){var logo=(byte)(y>=20&&y<33&&x>=397&&x<441?y>=22&&y<31&&x>=405&&x<433?235:60:235);frame[at]=frame[at+1]=frame[at+2]=logo;}
            }
            await stream.WriteAsync(frame);
        }
        await Exec("-v","error","-f","rawvideo","-pixel_format","rgb24","-video_size","480x270","-framerate","10","-i",raw,"-c:v","libx264","-preset","ultrafast","-crf","12",video);File.Delete(raw);
        var normal=await engine.DetectAsync(video,"",(_,_)=>{},CancellationToken.None,"1s");
        var protectedPlan=await engine.DetectAsync(video,"",(_,_)=>{},CancellationToken.None,"1s-background");
        bool Contains(CutPlan p,double t)=>p.Segments.Any(s=>s.Start<=t&&s.End>=t);
        Check(!Contains(normal,7)&&Contains(protectedPlan,7),"same-colour logo-free backing is retained only in protection mode");
        Check(!Contains(protectedPlan,8.5),"clearly different-colour logo-free backing remains a cut target");
        Check(protectedPlan.BackgroundRetained.Any(v=>v)&&protectedPlan.DetectionMode=="1s-background","proof record exposes same-colour retained samples and mode");
        var saved=await engine.ExportAsync(protectedPlan,Path.Combine(folder,"color-cut"),Array.Empty<string>(),(_,_)=>{},CancellationToken.None);
        Check(File.Exists(saved),"same-colour protected intervals can be exported");
    }
    internal static void RenderReview(string root,string path)
    {
        var plan=LogoCutEngine.LoadPlan(path);
        using var form=new CmReviewForm(plan.Source,plan,new LogoCutEngine(ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe")),Path.GetDirectoryName(path)!,()=>true,_=>{});
        var preview=(PictureBox)typeof(CmReviewForm).GetField("_preview",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(form)!;
        using var timer=new System.Windows.Forms.Timer{Interval=50};var deadline=DateTime.UtcNow.AddSeconds(15);var captured=false;
        timer.Tick+=(_,_)=>{
            if(preview.Image is null&&DateTime.UtcNow<deadline)return;
            timer.Stop();
            if(preview.Image is not null){using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));bitmap.Save(Path.Combine(root,"_Worker","gui_validation","cm_review_v0.0.09.png"));captured=true;}
            form.BeginInvoke(new Action(form.Close));
        };
        timer.Start();Application.Run(form);
        Check(captured,"review decodes a real frame, renders proof and closes without lifecycle errors");
    }
    internal static async Task RunAsync(string root)
    {
        var folder=Path.Combine(root,"_Worker","cm_validation",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        var raw=Path.Combine(folder,"frames.gray");var source=Path.Combine(folder,"日本語 ロゴ.ts");
        await using(var stream=File.Create(raw))for(var i=0;i<160;i++){
            var frame=new byte[480*270];for(var y=0;y<270;y++)for(var x=0;x<480;x++)frame[y*480+x]=(byte)(90+25*Math.Sin(x/19d+i*.7)+25*Math.Cos(y/17d-i*.4));
            if(i>=20&&i<60||i>=90&&i<140)for(var y=15;y<38;y++)for(var x=390;x<448;x++)frame[y*480+x]=(byte)(y>=20&&y<33&&x>=397&&x<441?y>=22&&y<31&&x>=405&&x<433?235:60:235);
            await stream.WriteAsync(frame);
        }
        await Exec("-v","error","-f","rawvideo","-pixel_format","gray","-video_size","480x270","-framerate","10","-i",raw,"-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-t","16","-c:v","mpeg2video","-b:v","2M","-c:a","mp2","-f","mpegts",source);
        File.Delete(raw);var uncheckedSource=Path.Combine(folder,"unchecked.ts");File.Copy(source,uncheckedSource);var hash=SHA256.HashData(File.ReadAllBytes(source));
        var runDir=Path.Combine(folder,"run");var output=Path.Combine(folder,"mp4");var cmOutput=Path.Combine(folder,"cm");
        var job=new JobConfig(new[]{source,uncheckedSource},output,ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe"),"x264","balanced","keep",false,0,false,"cm-test",runDir,Path.Combine(runDir,"stop-after-file"),new[]{new FileStep(source,true,true),new FileStep(uncheckedSource,false,false)},cmOutput);
        List<JsonElement> Events(ConversionRunner r)=>r.Lines.Where(l=>l.Text.StartsWith("@@TSGUI@@")).Select(l=>JsonDocument.Parse(l.Text[9..]).RootElement.Clone()).ToList();
        using(var runner=new ConversionRunner()){
            var code=await runner.RunAsync(job);var events=Events(runner);
            Check(code==0,"TS -> MP4 -> logo detection -> CM cut pipeline succeeds: "+string.Join(" | ",events.Where(e=>e.GetProperty("type").GetString()=="result").Select(e=>e.ToString())));
            var final=events.Last(e=>e.GetProperty("type").GetString()=="result");
            Check(Math.Abs(final.GetProperty("inputSeconds").GetDouble()-16)<.5&&Math.Abs(final.GetProperty("outputSeconds").GetDouble()-9)<.5,"CM pipeline reports original playback and actual shortened output playback");
            Check(events.Any(e=>e.GetProperty("type").GetString()=="cm_proof"),"detected proof is delivered before automatic export finishes");
            Check(!Directory.EnumerateFiles(output,"unchecked*").Any()&&!Directory.EnumerateFiles(cmOutput,"unchecked*").Any(),"unchecked input is neither converted nor CM-cut");
        }
        var full=Path.Combine(output,"日本語 ロゴ.mp4");var cut=Directory.GetFiles(cmOutput,"*.mp4").Single();
        var engine=new LogoCutEngine(job.Ffmpeg,job.Ffprobe);var plan=LogoCutEngine.LoadPlan(Path.ChangeExtension(cut,"edit.json"));
        Check(plan.Segments.Count==2&&Math.Abs(plan.Segments[0].Start-2)<.25&&Math.Abs(plan.Segments[1].End-14)<.25,"real TS/MP4 logo boundaries match known programme ranges");
        Check(Math.Abs(await engine.DurationAsync(cut,CancellationToken.None)-9)<.4,"export duration contains only retained programme intervals");
        Check(SHA256.HashData(File.ReadAllBytes(source)).SequenceEqual(hash)&&SHA256.HashData(File.ReadAllBytes(uncheckedSource)).SequenceEqual(hash),"original and unchecked TS remain byte-identical");
        using(var image=LogoCutEngine.ProofBitmap(plan)){image.Save(Path.Combine(folder,"proof.png"));Check(image.Width>0,"detected logo image is viewable");}
        var fallbackDir=Path.Combine(folder,"cm-fallback");Directory.CreateDirectory(fallbackDir);
        var fallbackSource=Path.Combine(fallbackDir,"fallback.ts");File.Copy(source,fallbackSource);
        var fallback=job with{Files=new[]{fallbackSource},Steps=new[]{new FileStep(fallbackSource,false,true)},Output=Path.Combine(fallbackDir,"MP4"),CmOutput=Path.Combine(fallbackDir,"CM"),MoveSource=true,RunDirectory=Path.Combine(fallbackDir,"run"),StopFile=Path.Combine(fallbackDir,"run","stop")};
        using(var runner=new ConversionRunner())Check(await runner.RunAsync(fallback)==0,"CM-only without existing MP4 automatically converts TS before cutting");
        Check(File.Exists(Path.Combine(fallback.Output,"fallback.mp4"))&&Directory.GetFiles(fallback.CmOutput,"*.mp4").Length==1&&!File.Exists(fallbackSource)&&File.Exists(Path.Combine(fallbackDir,"TS","fallback.ts")),"successful CM-only fallback saves outputs and moves source into sibling TS folder");
        var reuseDir=Path.Combine(folder,"cm-reuse");Directory.CreateDirectory(Path.Combine(reuseDir,"MP4"));
        var reuseSource=Path.Combine(reuseDir,"reuse.ts");File.Copy(source,reuseSource);File.Copy(full,Path.Combine(reuseDir,"MP4","reuse+1.mp4"));
        var reuse=job with{Files=new[]{reuseSource},Steps=new[]{new FileStep(reuseSource,false,true)},Output=Path.Combine(reuseDir,"different-output"),CmOutput=Path.Combine(reuseDir,"CM"),MoveSource=true,RunDirectory=Path.Combine(reuseDir,"run"),StopFile=Path.Combine(reuseDir,"run","stop")};
        using(var runner=new ConversionRunner())Check(await runner.RunAsync(reuse)==0,"CM-only finds numbered MP4 in the source folder's MP4 subfolder");
        Check(!Directory.GetFiles(reuse.Output,"*.mp4").Any()&&File.Exists(Path.Combine(reuseDir,"TS","reuse.ts")),"CM-only reuses MP4 without encoding and moves successful source TS");
        Check(LogoCutEngine.DetectionInterval("1s")==1&&LogoCutEngine.DetectionInterval("1s-background")==1&&LogoCutEngine.DetectionInterval("2s")==2&&LogoCutEngine.DetectionInterval("3s")==3,"all four detection modes map to requested sample intervals");
        foreach(var mode in new[]{"2s","3s"}){var coarse=await engine.DetectAsync(full,"",(_,_)=>{},CancellationToken.None,mode);Check(coarse.SampleInterval==LogoCutEngine.DetectionInterval(mode)&&coarse.Segments.Count>0,"real video detection uses "+mode);}
        var fullHash=SHA256.HashData(File.ReadAllBytes(full));
        var cmOnly=job with{Files=new[]{source},RunId="cm-only",RunDirectory=Path.Combine(folder,"run2"),StopFile=Path.Combine(folder,"run2","stop"),Steps=new[]{new FileStep(source,false,true,full)}};
        using(var runner=new ConversionRunner())Check(await runner.RunAsync(cmOnly)==0,"CM-only uses existing MP4 without conversion");
        Check(SHA256.HashData(File.ReadAllBytes(full)).SequenceEqual(fullHash)&&Directory.GetFiles(output,"*.mp4").Length==1,"CM-only preserves full MP4 and performs no extra conversion");
        plan.Segments=new(){new(2.5,4),new(9,11)};
        var manual=await engine.ExportAsync(plan,cmOutput,Array.Empty<string>(),(_,_)=>{},CancellationToken.None);
        Check(manual.Contains("+2.mp4")&&LogoCutEngine.LoadPlan(Path.ChangeExtension(manual,"edit.json")).Segments[0].Start==2.5,"manual boundary correction saves with +number and retains edit record");
        var profile=new LogoProfile{Roi=plan.Roi,Width=plan.ProofWidth,Height=plan.ProofHeight,Gray=plan.ProofGray};var profilePath=Path.Combine(folder,"station.logo.json");File.WriteAllText(profilePath,JsonSerializer.Serialize(profile));
        var referenced=await engine.DetectAsync(full,profilePath,(_,_)=>{},CancellationToken.None);Check(referenced.Segments.Count==2,"saved station logo can be configured later and reused");
        var cancel=new CancellationTokenSource();try{await engine.ExportAsync(plan,Path.Combine(folder,"cancel"),Array.Empty<string>(),(_,_)=>cancel.Cancel(),cancel.Token);throw new Exception("cancellation failed");}catch(OperationCanceledException){}
        Check(!Directory.GetFiles(Path.Combine(folder,"cancel"),"*.mp4").Any(),"cancelled CM export removes incomplete reserved output");
        try{LogoCutEngine.ValidateVideoArgs(new[]{"-y","C:\\private.mp4"});throw new Exception("unsafe encoding setting was accepted");}catch(InvalidOperationException){}
        Check(true,"edit records cannot add FFmpeg output paths or overwrite switches");
        var left=Path.Combine(folder,"left.mp4");await Exec("-v","error","-i",full,"-an","-vf","hflip","-c:v","libx264","-preset","ultrafast",left);
        var leftPlan=await engine.DetectAsync(left,"",(_,_)=>{},CancellationToken.None);Check(leftPlan.Location=="左上"&&leftPlan.Segments.Count==2,"left-corner logos are detected independently");
        var silent=await engine.ExportAsync(leftPlan,Path.Combine(folder,"silent"),Array.Empty<string>(),(_,_)=>{},CancellationToken.None);Check(File.Exists(silent),"videos without audio can be CM-cut");
        var stopJob=job with{Files=new[]{source},Steps=new[]{new FileStep(source,true,true)},Output=Path.Combine(folder,"stop-full"),CmOutput=Path.Combine(folder,"stop-cm"),MoveSource=true,RunDirectory=Path.Combine(folder,"stop-run"),StopFile=Path.Combine(folder,"stop-run","stop"),RunId="cm-stop"};
        using(var runner=new ConversionRunner()){
            var running=runner.RunAsync(stopJob);var stopped=false;var deadline=DateTime.UtcNow.AddSeconds(30);
            while(!running.IsCompleted){while(runner.Lines.TryDequeue(out var line)){if(line.Text.Contains("cm_progress",StringComparison.Ordinal)){runner.StopNow();stopped=true;}}if(DateTime.UtcNow>deadline){runner.StopNow();throw new Exception("CM stop timed out");}await Task.Delay(10);}
            await running;Check(stopped&&File.Exists(source)&&(!Directory.Exists(stopJob.CmOutput)||!Directory.GetFiles(stopJob.CmOutput,"*.mp4").Any()),"stop during CM analysis cancels only this job, publishes no CM video and does not move source TS");
        }
        var afterJob=job with{Steps=new[]{new FileStep(source,true,true),new FileStep(uncheckedSource,true,true)},Output=Path.Combine(folder,"after-full"),CmOutput=Path.Combine(folder,"after-cm"),RunDirectory=Path.Combine(folder,"after-run"),StopFile=Path.Combine(folder,"after-run","stop"),RunId="cm-after"};
        using(var runner=new ConversionRunner()){
            var running=runner.RunAsync(afterJob);var stopped=false;var deadline=DateTime.UtcNow.AddSeconds(30);
            while(!running.IsCompleted){while(runner.Lines.TryDequeue(out var line)){if(!stopped&&line.Text.Contains("cm_progress",StringComparison.Ordinal)){runner.StopAfterFile();stopped=true;}}if(DateTime.UtcNow>deadline){runner.StopNow();throw new Exception("CM stop-after timed out");}await Task.Delay(10);}
            Check(await running==0&&stopped&&Directory.GetFiles(afterJob.CmOutput,"*.mp4").Length==1&&!Directory.EnumerateFiles(afterJob.Output,"unchecked*").Any(),"stop-after waits for the current CM export and leaves the next checked file untouched");
        }
        var badProfile=new LogoProfile{Roi=profile.Roi,Width=profile.Width,Height=profile.Height,Gray=new byte[profile.Gray.Length]};var badPath=Path.Combine(folder,"bad.logo.json");File.WriteAllText(badPath,JsonSerializer.Serialize(badProfile));
        var uncertain=job with{Files=new[]{source},Steps=new[]{new FileStep(source,true,true)},Output=Path.Combine(folder,"review-full"),CmOutput=Path.Combine(folder,"review-cm"),LogoProfile=badPath,MoveSource=true,RunDirectory=Path.Combine(folder,"review-run"),StopFile=Path.Combine(folder,"review-run","stop"),RunId="review"};
        using(var runner=new ConversionRunner()){var code=await runner.RunAsync(uncertain);Check(code==2&&Events(runner).Any(e=>e.GetProperty("type").GetString()=="result"&&e.GetProperty("status").GetString()=="review")&&File.Exists(source)&&(!Directory.Exists(uncertain.CmOutput)||!Directory.GetFiles(uncertain.CmOutput,"*.mp4").Any()),"uncertain logo produces review status without a CM video or source move");}
        var reviewPlan=LogoCutEngine.LoadPlan(Path.ChangeExtension(cut,"edit.json"));
        await File.WriteAllTextAsync(Path.Combine(folder,"test-result.json"),JsonSerializer.Serialize(new{Passed=true,Plan=reviewPlan}));
        await VerifyColorProtection(folder,engine);
        Console.WriteLine("CM_TEST_FOLDER="+folder);
    }
}
