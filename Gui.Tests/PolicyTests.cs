using System.Text.Json;
using TsToMp4Gui;
internal static class PolicyTests
{
    private static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
    internal static async Task CachedRealAsync(string root)
    {
        var original=LogoCutEngine.LoadPlan(Path.Combine(root,"_Worker","cm_investigation_20261015","original_plan.json"));
        var data=await File.ReadAllBytesAsync(Path.Combine(root,"_Worker","cm_investigation_20261015","rightcorner.rgb"));
        var patches=new List<byte[]>();var edges=new List<sbyte[]>();var weak=new List<sbyte[]>();const int bytes=134*62*3;
        for(var offset=0;offset<data.Length;offset+=bytes){var patch=data.AsSpan(offset,bytes).ToArray();patches.Add(patch);var gray=LogoCutEngine.Gray(patch);edges.Add(LogoCutEngine.Edges(gray,134,62));weak.Add(LogoCutEngine.Edges(gray,134,62,2));}
        var engine=new LogoCutEngine(ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe"));var dir=Path.Combine(root,"_Worker","v008_validation");Directory.CreateDirectory(dir);
        foreach(var policy in new[]{"programme","safe"}){
            var plan=await engine.AnalyzeAsync(original.Source,original.Duration,1,"1s-background",policy,null,new(){{"右上",new(.72,0,.28,.23)}},new(){{"右上",edges}},new(){{"右上",weak}},new(){{"右上",patches}},(s,p)=>Console.WriteLine(policy+": "+s),CancellationToken.None);
            plan.ReviewWarnings=LogoTemporalModel.Guard(plan,true,24,2);
            await File.WriteAllTextAsync(Path.Combine(dir,"real_"+policy+".edit.json"),JsonSerializer.Serialize(plan,LogoCutEngine.JsonOptions));
            var seconds=plan.Segments.Sum(s=>s.End-s.Start);Console.WriteLine($"REAL {policy}: {seconds:F3}s / {plan.Segments.Count} ranges / alpha={plan.LogoOpacity:F3} / fitted={plan.ColorModelFitted} / warnings={string.Join(" | ",plan.ReviewWarnings)}");
            bool Contains(double t)=>plan.Segments.Any(s=>s.Start<=t&&s.End>t);
            Check(Contains(49.5)&&Contains(59.5)&&Contains(670.5),policy+" retains visible TBS logo scenes previously cut at 00:49, 00:59 and 11:10");
            Check(!Contains(310.5)&&!Contains(1080.5),policy+" still excludes inspected commercial scenes at 05:10 and 18:00");
            Check(plan.ColorModelFitted,"real TBS logo uses fitted transparency model instead of fixed mixed colour");
            if(policy=="programme")Check(!Contains(10)&&!Contains(1066.5),"programme rejects weak-only islands inside inspected commercial blocks");
            Check(seconds>original.Segments.Sum(s=>s.End-s.Start)+300,policy+" materially recovers lost programme footage");
        }
    }
    internal static async Task LiveRealAsync(string root)
    {
        var old=LogoCutEngine.LoadPlan(Path.Combine(root,"_Worker","cm_investigation_20261015","original_plan.json"));
        var engine=new LogoCutEngine(ConversionRunner.FindTool("ffmpeg"),ConversionRunner.FindTool("ffprobe"));
        var plan=await engine.DetectAsync(old.Source,"",(s,p)=>Console.WriteLine(s),CancellationToken.None,"1s-background","programme");
        plan.ReviewWarnings=LogoTemporalModel.Guard(plan,true,24,2);
        await File.WriteAllTextAsync(Path.Combine(root,"_Worker","v008_validation","real_live.edit.json"),JsonSerializer.Serialize(plan,LogoCutEngine.JsonOptions));
        var cached=LogoCutEngine.LoadPlan(Path.Combine(root,"_Worker","v008_validation","real_programme.edit.json"));
        Check(plan.Location=="右上"&&plan.Segments.SequenceEqual(cached.Segments),"full real MP4 decode selects TBS and matches cached evidence analysis");
        Check(plan.ReviewWarnings.Length==0,"real programme-priority result passes expected 24±2 minute guard");
        var clip=plan.Copy();clip.Segments=new(){new(47,63),new(665,675)};
        var rendered=await engine.ExportAsync(clip,Path.Combine(root,"_Worker","v008_validation","real_recovered_clip"),Array.Empty<string>(),(_,_)=>{},CancellationToken.None);
        Check(Math.Abs(await engine.DurationAsync(rendered,CancellationToken.None)-26)<.5,"recovered real programme scenes export correctly as a 26-second verification clip");
        Console.WriteLine($"REAL_LIVE_SECONDS={plan.Segments.Sum(s=>s.End-s.Start):F3}");
    }
    internal static async Task SyntheticAsync(string root)
    {
        var dir=Path.Combine(root,"_Worker","policy_validation",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        var raw=Path.Combine(dir,"thin.rgb");var media=Path.Combine(dir,"thin.mp4");
        await using(var file=File.Create(raw))for(var i=0;i<900;i++){
            var seconds=i/10d;var bg=(byte)(30+((i/10)*7)%130);if(seconds>=12&&seconds<19)bg=250;
            var image=Enumerable.Repeat(bg,480*270*3).ToArray();
            if(seconds>=5&&seconds<30||seconds>=55&&seconds<80)
                for(var y=15;y<38;y++)for(var x=390;x<448;x++)if(y<19||y>=34||x<394||x>=444||x>=410&&x<420){var at=(y*480+x)*3;image[at]=image[at+1]=image[at+2]=(byte)Math.Round(bg*.86+255*.14);}
            await file.WriteAsync(image);
        }
        var ffmpeg=ConversionRunner.FindTool("ffmpeg");var ffprobe=ConversionRunner.FindTool("ffprobe");
        await LogoCutEngine.CaptureAsync(ffmpeg,new[]{"-v","error","-f","rawvideo","-pixel_format","rgb24","-video_size","480x270","-framerate","10","-i",raw,"-c:v","libx264","-preset","ultrafast","-crf","10",media},CancellationToken.None);File.Delete(raw);
        var engine=new LogoCutEngine(ffmpeg,ffprobe);
        var strict=await engine.DetectAsync(media,"",(_,_)=>{},CancellationToken.None,"1s-background","strict");
        var programme=await engine.DetectAsync(media,"",(_,_)=>{},CancellationToken.None,"1s-background","programme");
        var safe=await engine.DetectAsync(media,"",(_,_)=>{},CancellationToken.None,"1s-background","safe");
        bool Contains(CutPlan p,double time)=>p.Segments.Any(s=>s.Start<=time&&s.End>time);
        Check(programme.ColorModelFitted&&programme.LogoOpacity<.5,"multiple backgrounds recover a translucent logo colour model");
        Check(Contains(programme,15)&&Contains(programme,25)&&!Contains(programme,40),"translucent policy retains a bright hidden logo inside programme and cuts the long logo-free block");
        Check(safe.Segments.Sum(s=>s.End-s.Start)>=programme.Segments.Sum(s=>s.End-s.Start)&&!Contains(safe,40),"safe policy keeps more uncertain footage while removing sustained absence");
        var saved=await engine.ExportAsync(programme,Path.Combine(dir,"cut"),Array.Empty<string>(),(_,_)=>{},CancellationToken.None);Check(File.Exists(saved),"new policy exports playable media and saves proof reasons");
        Check(LogoCutEngine.LoadPlan(Path.ChangeExtension(saved,"edit.json")).SampleReasons.Length>0,"review sidecar retains per-sample evidence");
        var old=new CutPlan{Duration=1740,Segments=Enumerable.Range(0,130).Select(i=>new KeepInterval(i*10,i*10+6)).ToList()};
        Check(LogoTemporalModel.Guard(old,true).Length>=2,"guard catches the previous short fragmented failure even without expected duration");
        Check(LogoTemporalModel.Guard(programme,true,100,2).Any(v=>v.Contains("想定")),"expected programme duration guard detects mismatch");
        Check(LogoTemporalModel.Guard(old,false).Length==0,"guard can be explicitly disabled");
        // A flagged file must not stop the following checked file or move its source.
        var first=Path.Combine(dir,"guard-first.ts");var second=Path.Combine(dir,"guard-next.ts");
        foreach(var path in new[]{first,second})await LogoCutEngine.CaptureAsync(ffmpeg,new[]{"-v","error","-i",media,"-c:v","mpeg2video","-f","mpegts",path},CancellationToken.None);
        var run=Path.Combine(dir,"run");
        var job=new JobConfig(new[]{first,second},Path.Combine(dir,"mp4"),ffmpeg,ffprobe,"x264","balanced","keep",false,0,true,"guard",run,Path.Combine(run,"stop"),new[]{new FileStep(first,false,true,media),new FileStep(second,true,false)},Path.Combine(dir,"guard-cut"),"","1s-background","programme",true,100,2);
        using var runner=new ConversionRunner();Check(await runner.RunAsync(job)==2,"batch returns review result when duration guard triggers");
        var events=runner.Lines.Where(l=>l.Text.StartsWith("@@TSGUI@@")).Select(l=>JsonDocument.Parse(l.Text[9..]).RootElement.Clone()).ToArray();
        Check(events.Any(e=>e.GetProperty("type").GetString()=="cm_proof")&&events.Any(e=>e.GetProperty("type").GetString()=="result"&&e.GetProperty("path").GetString()==first&&e.GetProperty("status").GetString()=="review"),"guard emits inspectable proof before marking file for review");
        Check(events.Any(e=>e.GetProperty("type").GetString()=="result"&&e.GetProperty("path").GetString()==second&&e.GetProperty("status").GetString()=="ok"),"review file does not stop the next checked conversion");
        Check(File.Exists(first)&&(!Directory.Exists(job.CmOutput)||!Directory.GetFiles(job.CmOutput,"*.mp4").Any())&&File.Exists(Path.Combine(dir,"TS","guard-next.ts")),"guard prevents CM publishing and source move only for flagged file");
        Console.WriteLine("POLICY_TEST_FOLDER="+dir);
    }
}
