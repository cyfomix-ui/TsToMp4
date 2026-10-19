using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace TsToMp4Gui;

internal sealed record KeepInterval(double Start, double End);
internal sealed record LogoRoi(double X, double Y, double Width, double Height);
internal sealed class LogoProfile
{
    public string Format { get; set; } = "ts-logo-v1";
    public LogoRoi Roi { get; set; } = new(.72,0,.28,.23);
    public byte[] Gray { get; set; } = Array.Empty<byte>();
    public int Width { get; set; }
    public int Height { get; set; }
}
internal sealed class CutPlan
{
    public string Format { get; set; } = "ts-cut-v1";
    public string Source { get; set; } = "";
    public double Duration { get; set; }
    public List<KeepInterval> Segments { get; set; } = new();
    public string Location { get; set; } = "";
    public double Threshold { get; set; }
    public double Confidence { get; set; }
    public LogoRoi Roi { get; set; } = new(0,0,1,1);
    public byte[] ProofGray { get; set; } = Array.Empty<byte>();
    public int ProofWidth { get; set; }
    public int ProofHeight { get; set; }
    public double ProofTime { get; set; }
    public double[] Scores { get; set; } = Array.Empty<double>();
    public double SampleInterval { get; set; } = 1;
    public string DetectionMode { get; set; } = "1s";
    public bool[] BackgroundRetained { get; set; } = Array.Empty<bool>();
    public string[] VideoArgs { get; set; } = Array.Empty<string>();
    public string CutPolicy { get; set; } = "strict";
    public double[] WeakScores { get; set; } = Array.Empty<double>();
    public string[] SampleReasons { get; set; } = Array.Empty<string>();
    public string[] ReviewWarnings { get; set; } = Array.Empty<string>();
    public double[] LogoForegroundRgb { get; set; } = Array.Empty<double>();
    public double LogoOpacity { get; set; } = 1;
    public bool ColorModelFitted { get; set; }
    public string Output { get; set; } = "";
    public CutPlan Copy() => JsonSerializer.Deserialize<CutPlan>(JsonSerializer.Serialize(this))!;
}
internal sealed class ReviewRequiredException(string message) : Exception(message);

internal sealed class LogoCutEngine(string ffmpeg, string ffprobe)
{
    internal const int Width=480, Height=270;
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented=true, PropertyNameCaseInsensitive=true };
    private static string N(double value) => value.ToString("0.######",CultureInfo.InvariantCulture);
    private static ProcessStartInfo StartInfo(string exe,IEnumerable<string> args)
    {
        var info=new ProcessStartInfo(exe) { UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true };
        foreach(var arg in args) info.ArgumentList.Add(arg);
        return info;
    }
    internal static async Task<byte[]> CaptureAsync(string exe,IEnumerable<string> args,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process=new Process { StartInfo=StartInfo(exe,args) };
        process.Start();
        using var registration=token.Register(()=> { try { if(!process.HasExited)process.Kill(true); } catch(InvalidOperationException){} });
        var errors=process.StandardError.ReadToEndAsync();
        using var output=new MemoryStream();
        try {
            await process.StandardOutput.BaseStream.CopyToAsync(output,token);
            await process.WaitForExitAsync(token);
            var error=await errors;
            token.ThrowIfCancellationRequested();
            if(process.ExitCode!=0) throw new InvalidOperationException(error.Length>3000?error[^3000..]:error);
            return output.ToArray();
        } finally { try { if(!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(); } } catch(InvalidOperationException){} }
    }
    internal async Task<double> DurationAsync(string path,CancellationToken token)
    {
        var data=await CaptureAsync(ffprobe,new[]{"-v","error","-show_format","-show_streams","-of","json",path},token);
        using var doc=JsonDocument.Parse(data);
        if(!doc.RootElement.GetProperty("streams").EnumerateArray().Any(s=>s.GetProperty("codec_type").GetString()=="video"))throw new InvalidOperationException("映像トラックがありません。");
        var duration=double.Parse(doc.RootElement.GetProperty("format").GetProperty("duration").GetString()!,CultureInfo.InvariantCulture);
        if(!double.IsFinite(duration)||duration<=0)throw new InvalidOperationException("動画の長さを取得できません。");
        return duration;
    }
    private async IAsyncEnumerable<byte[]> FramesAsync(string path,double interval,double start,double? length,
        [EnumeratorCancellation] CancellationToken token,bool rgb=false)
    {
        var args=new List<string>{"-v","error","-nostdin","-ss",N(start),"-i",path};
        if(length is not null)args.AddRange(new[]{"-t",N(length.Value)});
        args.AddRange(new[]{"-an","-sn","-vf",$"fps=1/{N(interval)},scale={Width}:{Height}","-pix_fmt",rgb?"rgb24":"gray","-f","rawvideo","pipe:1"});
        using var process=new Process {StartInfo=StartInfo(ffmpeg,args)};
        process.Start();
        using var registration=token.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}});
        var errorTask=process.StandardError.ReadToEndAsync();
        try {
            while(true) {
                token.ThrowIfCancellationRequested();
                var frame=new byte[Width*Height*(rgb?3:1)]; var count=0;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                while(count<frame.Length) { var read=await process.StandardOutput.BaseStream.ReadAsync(frame.AsMemory(count),timeout.Token); if(read==0)break; count+=read; }
                if(count==0)break;
                if(count!=frame.Length)throw new InvalidOperationException("映像フレームが途中で終了しました。");
                yield return frame;
            }
            await process.WaitForExitAsync(token);
            var error=await errorTask;
            token.ThrowIfCancellationRequested();
            if(process.ExitCode!=0)throw new InvalidOperationException(error);
        } finally {try{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}}catch(InvalidOperationException){} }
    }
    internal async Task<byte[]> GrayFrameAsync(string source,double seconds,CancellationToken token)
    {
        await foreach(var frame in FramesAsync(source,.1,seconds,.2,token))return frame;
        throw new InvalidOperationException("確認用のフレームを読み込めませんでした。");
    }
    internal async Task<Bitmap> PreviewAsync(string source,double seconds,CancellationToken token)
    {
        var bytes=await CaptureAsync(ffmpeg,new[]{"-v","error","-nostdin","-ss",N(seconds),"-i",source,"-frames:v","1","-vf","scale=960:-2","-f","image2pipe","-vcodec","png","pipe:1"},token);
        using var memory=new MemoryStream(bytes);using var image=Image.FromStream(memory);return new Bitmap(image);
    }
    internal static (int X,int Y,int W,int H) Pixels(LogoRoi roi)
    {
        if(!double.IsFinite(roi.X+roi.Y+roi.Width+roi.Height)||roi.X<0||roi.Y<0||roi.Width<=0||roi.Height<=0||roi.X+roi.Width>1.000001||roi.Y+roi.Height>1.000001)throw new InvalidOperationException("ロゴ範囲が映像の外です。");
        var x=(int)Math.Round(roi.X*Width);var y=(int)Math.Round(roi.Y*Height);
        var w=Math.Min(Width,(int)Math.Round((roi.X+roi.Width)*Width))-x;
        var h=Math.Min(Height,(int)Math.Round((roi.Y+roi.Height)*Height))-y;
        if(w<4||h<4)throw new InvalidOperationException("ロゴ範囲をもう少し大きく指定してください。");return(x,y,w,h);
    }
    internal static byte[] Crop(byte[] frame,LogoRoi roi)
    {
        var (x,y,w,h)=Pixels(roi);var patch=new byte[w*h];
        for(var row=0;row<h;row++)Array.Copy(frame,(y+row)*Width+x,patch,row*w,w);return patch;
    }
    internal static sbyte[] Edges(byte[] image,int w,int h,int threshold=12)
    {
        var edges=new sbyte[w*h*2];
        for(var y=1;y<h-1;y++)for(var x=1;x<w-1;x++) {
            var i=y*w+x;var dx=image[i+1]-image[i-1];var dy=image[i+w]-image[i-w];
            if(Math.Abs(dx)>=threshold)edges[2*i]=(sbyte)Math.Sign(dx);
            if(Math.Abs(dy)>=threshold)edges[2*i+1]=(sbyte)Math.Sign(dy);
        }
        return edges;
    }
    private static sbyte[] Template(List<sbyte[]> samples,int w,int h)
    {
        var pos=new int[w*h*2];var neg=new int[pos.Length];
        foreach(var sample in samples)for(var i=0;i<pos.Length;i++){if(sample[i]>0)pos[i]++;else if(sample[i]<0)neg[i]++;}
        var template=new sbyte[pos.Length];
        for(var y=2;y<h-2;y++)for(var x=2;x<w-2;x++)for(var d=0;d<2;d++){
            var i=(y*w+x)*2+d;if(Math.Max(pos[i],neg[i])>=samples.Count*.35)template[i]=(sbyte)(pos[i]>=neg[i]?1:-1);
        }
        int bw=Math.Min(100,w),bh=Math.Min(40,h);int bx=0,by=0,best=0;
        for(var y=0;y<=h-bh;y+=4)for(var x=0;x<=w-bw;x+=4){var sum=0;for(var v=y;v<y+bh;v++)for(var u=x;u<x+bw;u++)for(var d=0;d<2;d++)if(template[(v*w+u)*2+d]!=0)sum++;if(sum>best){best=sum;bx=x;by=y;}}
        for(var y=0;y<h;y++)for(var x=0;x<w;x++)if(x<bx||x>=bx+bw||y<by||y>=by+bh){template[(y*w+x)*2]=0;template[(y*w+x)*2+1]=0;}
        return template;
    }
    private static double[] Scores(List<sbyte[]> samples,sbyte[] template)
    {
        var indices=Enumerable.Range(0,template.Length).Where(i=>template[i]!=0).ToArray();
        if(indices.Length<24)throw new ReviewRequiredException("固定したロゴの輪郭を検出できません。ロゴ範囲を指定してください。");
        return samples.Select(sample=>indices.Count(i=>sample[i]==template[i])/(double)indices.Length).ToArray();
    }
    private static (double Threshold,double Confidence) Threshold(double[] values,double manual)
    {
        if(manual>0)return(manual,values.Max()-values.Min());
        if(values.Length<4)throw new ReviewRequiredException("動画が短すぎるため判定できません。");
        var ordered=values.Order().ToArray();var total=ordered.Sum();var sum=0d;var best=-1d;var threshold=0d;var confidence=0d;var highMean=0d;
        for(var k=1;k<ordered.Length;k++){sum+=ordered[k-1];var low=sum/k;var high=(total-sum)/(ordered.Length-k);var quality=k*(double)(ordered.Length-k)*Math.Pow(high-low,2);if(quality>best){best=quality;threshold=(low+high)/2;confidence=high-low;highMean=high;}}
        if(confidence<.20||highMean<.55)throw new ReviewRequiredException("ロゴの有無が不明確です。画像を確認してロゴ基準や区間を指定してください。");
        return(Math.Clamp(threshold,.35,.85),confidence);
    }
    internal static List<KeepInterval> Intervals(double[] scores,double interval,double duration,double threshold)
    {
        var flags=scores.Select(v=>v>=threshold).ToArray();var result=new List<KeepInterval>();
        for(var i=0;i<flags.Length;){if(!flags[i]){i++;continue;}var start=i;while(i<flags.Length&&flags[i])i++;var end=Math.Min(duration,i*interval);if(end-start*interval>=1)result.Add(new(start*interval,end));}return result;
    }
    internal static double DetectionInterval(string mode)=>mode switch{"1s" or "1s-background"=>1,"2s"=>2,"3s"=>3,_=>throw new InvalidOperationException("検出精度の設定が不正です。")};
    private static byte[] RgbCrop(byte[] frame,LogoRoi roi)
    {
        var (x,y,w,h)=Pixels(roi);var patch=new byte[w*h*3];
        for(var row=0;row<h;row++)Array.Copy(frame,((y+row)*Width+x)*3,patch,row*w*3,w*3);return patch;
    }
    internal static byte[] Gray(byte[] rgb)
    {
        var result=new byte[rgb.Length/3];for(var i=0;i<result.Length;i++)result[i]=(byte)((rgb[3*i]*77+rgb[3*i+1]*150+rgb[3*i+2]*29)>>8);return result;
    }
    private static int[] TemplatePixels(sbyte[] template,int w,int h)
    {
        var active=Enumerable.Range(0,w*h).Where(i=>template[2*i]!=0||template[2*i+1]!=0).ToArray();
        if(active.Length==0)return Array.Empty<int>();
        var x0=Math.Max(0,active.Min(i=>i%w)-3);var x1=Math.Min(w-1,active.Max(i=>i%w)+3);
        var y0=Math.Max(0,active.Min(i=>i/w)-3);var y1=Math.Min(h-1,active.Max(i=>i/w)+3);
        return Enumerable.Range(y0,y1-y0+1).SelectMany(y=>Enumerable.Range(x0,x1-x0+1).Select(x=>y*w+x)).ToArray();
    }
    private static int[] BackgroundPixels(sbyte[] template,int w,int h)
    {
        var active=Enumerable.Range(0,w*h).Where(i=>template[2*i]!=0||template[2*i+1]!=0).ToArray();if(active.Length==0)return Array.Empty<int>();
        var left=active.Min(i=>i%w);var right=active.Max(i=>i%w);var top=active.Min(i=>i/w);var bottom=active.Max(i=>i/w);
        return Enumerable.Range(Math.Max(0,top-8),Math.Min(h-1,bottom+8)-Math.Max(0,top-8)+1)
            .SelectMany(y=>Enumerable.Range(Math.Max(0,left-8),Math.Min(w-1,right+8)-Math.Max(0,left-8)+1).Select(x=>y*w+x))
            .Where(i=>i%w<left||i%w>right||i/w<top||i/w>bottom).ToArray();
    }
    // The dominant RGB bucket measures the backing colour, rather than scene brightness.
    private static double[] BackgroundColor(byte[] rgb,int[] pixels)
    {
        var bucket=pixels.GroupBy(i=>(rgb[3*i]/32)*64+(rgb[3*i+1]/32)*8+rgb[3*i+2]/32).MaxBy(g=>g.Count())!;
        return Enumerable.Range(0,3).Select(c=>bucket.Average(i=>(double)rgb[3*i+c])).ToArray();
    }
    private static double ColorDistance(double[] first,double[] second)=>Math.Sqrt(Enumerable.Range(0,3).Sum(c=>Math.Pow(first[c]-second[c],2))/3);
    private static double[] LogoColor(byte[] rgb,int[] pixels,int[] backing)
    {
        var background=BackgroundColor(rgb,backing.Length>0?backing:pixels);
        var ordered=pixels.OrderBy(i=>rgb[3*i]*.299+rgb[3*i+1]*.587+rgb[3*i+2]*.114).ToArray();
        var n=Math.Max(1,ordered.Length/8);
        double[] Mean(IEnumerable<int> points)=>Enumerable.Range(0,3).Select(c=>points.Average(i=>(double)rgb[3*i+c])).ToArray();
        var dark=Mean(ordered.Take(n));var light=Mean(ordered.TakeLast(n));
        return ColorDistance(light,background)>=ColorDistance(dark,background)?light:dark;
    }
    private static int[] ForegroundPixels(sbyte[] template,int w,int h,bool bright)
    {
        var points=new HashSet<int>();
        for(var i=0;i<w*h;i++)for(var direction=0;direction<2;direction++){
            var sign=template[i*2+direction];if(sign==0)continue;
            var offset=(direction==0?1:w)*sign*(bright?1:-1);var index=i+offset;
            if(index>=0&&index<w*h)points.Add(index);
        }return points.ToArray();
    }
    private static double[] AverageColor(byte[] rgb,int[] points)=>Enumerable.Range(0,3).Select(c=>points.Average(i=>(double)rgb[3*i+c])).ToArray();
    internal static bool MatchingBackground(byte[] rgb,sbyte[] template,int w,int h,double[] logoColor)
    {
        var pixels=BackgroundPixels(template,w,h);return pixels.Length>0&&ColorDistance(BackgroundColor(rgb,pixels),logoColor)<=28;
    }
    internal static List<KeepInterval> PadIntervals(List<KeepInterval> segments,double duration,double padding)
    {
        var result=new List<KeepInterval>();
        foreach(var segment in segments){var start=Math.Max(0,segment.Start-padding);var end=Math.Min(duration,segment.End+padding);
            if(result.Count>0&&start<=result[^1].End)result[^1]=new(result[^1].Start,Math.Max(end,result[^1].End));else result.Add(new(start,end));
        }return result;
    }
    internal async Task<CutPlan> DetectAsync(string path,string profilePath,Action<string,double> progress,CancellationToken token,string mode="1s",string policy="strict")
    {
        if(policy is not ("strict" or "programme" or "safe"))throw new InvalidOperationException("判定方針が不正です。");
        var modern=policy!="strict";var protect=mode=="1s-background";var useRgb=protect||modern;var requested=DetectionInterval(mode);
        var duration=await DurationAsync(path,token);var interval=Math.Max(requested,Math.Ceiling(duration/7200));
        LogoProfile? reference=null;if(!string.IsNullOrWhiteSpace(profilePath))reference=LoadProfile(profilePath);
        var regions=reference is null?new Dictionary<string,LogoRoi>{{"左上",new(0,0,.28,.23)},{"右上",new(.72,0,.28,.23)}}:new(){{"指定範囲",reference.Roi}};
        var bytesPerSample=regions.Sum(p=>{var size=Pixels(p.Value);return size.W*size.H*(modern?7:protect?5:2);});
        interval=Math.Max(interval,Math.Ceiling(duration*bytesPerSample/(256d*1024*1024)));
        var samples=regions.ToDictionary(p=>p.Key,_=>new List<sbyte[]>());
        var colors=regions.ToDictionary(p=>p.Key,_=>new List<byte[]>());
        var weakSamples=regions.ToDictionary(p=>p.Key,_=>new List<sbyte[]>());var index=0;
        await foreach(var frame in FramesAsync(path,interval,0,null,token,useRgb)){
            foreach(var (key,roi) in regions){var p=Pixels(roi);var patch=useRgb?RgbCrop(frame,roi):Crop(frame,roi);var gray=useRgb?Gray(patch):patch;
                if(useRgb)colors[key].Add(patch);samples[key].Add(Edges(gray,p.W,p.H));if(modern)weakSamples[key].Add(Edges(gray,p.W,p.H,2));}
            if(index++%10==0)progress($"ロゴ解析 {Math.Min(duration,index*interval):F0}/{duration:F0}秒",Math.Min(68,index*interval/duration*68));
        }
        return await AnalyzeAsync(path,duration,interval,mode,policy,reference,regions,samples,weakSamples,colors,progress,token);
    }
    internal async Task<CutPlan> AnalyzeAsync(string path,double duration,double interval,string mode,string policy,LogoProfile? reference,
        Dictionary<string,LogoRoi> regions,Dictionary<string,List<sbyte[]>> samples,Dictionary<string,List<sbyte[]>> weakSamples,
        Dictionary<string,List<byte[]>> colors,Action<string,double> progress,CancellationToken token)
    {
        var modern=policy!="strict";var protect=mode=="1s-background";var requested=DetectionInterval(mode);
        (string Key,List<KeepInterval> Segments,sbyte[] Template,double[] Scores,double Threshold,double Confidence)? selected=null;
        foreach(var (key,roi) in regions){token.ThrowIfCancellationRequested();var p=Pixels(roi);try{
            var template=reference is null?Template(samples[key],p.W,p.H):Edges(reference.Gray,reference.Width,reference.Height);
            var scores=Scores(samples[key],template);var threshold=Threshold(scores,0);var segments=Intervals(scores,interval,duration,threshold.Threshold);
            if(segments.Count>0&&(selected is null||threshold.Confidence>selected.Value.Confidence))selected=(key,segments,template,scores,threshold.Threshold,threshold.Confidence);
        }catch(ReviewRequiredException){}}
        if(selected is null)throw new ReviewRequiredException("局ロゴを明確に検出できませんでした。右クリックの「編集」から基準指定か手動編集をしてください。");
        var model=selected.Value;var roiUsed=regions[model.Key];var rp=Pixels(roiUsed);var refined=new List<KeepInterval>();
        var retained=new bool[model.Scores.Length];var weak=modern?Scores(weakSamples[model.Key],model.Template):Array.Empty<double>();
        var reasons=Array.Empty<string>();LogoColorModel? colorModel=null;
        if(protect||modern){
            var pixels=TemplatePixels(model.Template,rp.W,rp.H);var backing=BackgroundPixels(model.Template,rp.W,rp.H);
            var proofIndex=Enumerable.Range(0,model.Scores.Length).MaxBy(i=>model.Scores[i]);
            var fallback=LogoColor(colors[model.Key][proofIndex],pixels,backing);
            var bright=ForegroundPixels(model.Template,rp.W,rp.H,true);var dark=ForegroundPixels(model.Template,rp.W,rp.H,false);
            var proofPatch=colors[model.Key][proofIndex];var proofBack=BackgroundColor(proofPatch,backing);
            var foreground=ColorDistance(AverageColor(proofPatch,bright),proofBack)>=ColorDistance(AverageColor(proofPatch,dark),proofBack)?bright:dark;
            var observations=new List<(double[] Background,double[] Foreground)>();
            var candidates=Enumerable.Range(0,model.Scores.Length).Where(i=>model.Scores[i]>=.8).ToArray();
            for(var j=0;j<candidates.Length;j+=Math.Max(1,candidates.Length/128)){
                var patch=colors[model.Key][candidates[j]];var background=BackgroundColor(patch,backing);
                var spread=Math.Sqrt(backing.Average(i=>Enumerable.Range(0,3).Average(c=>Math.Pow(patch[3*i+c]-background[c],2))));
                if(spread<=18)observations.Add((background,AverageColor(patch,foreground)));
            }
            colorModel=LogoTemporalModel.FitColor(observations);
            if(!colorModel.Fitted)colorModel=new(fallback,1,false);
            for(var i=0;i<retained.Length;i++){
                var background=BackgroundColor(colors[model.Key][i],backing);
                var invisible=colorModel.Fitted?ColorDistance(background,colorModel.Foreground)*colorModel.Opacity<=8:ColorDistance(background,colorModel.Foreground)<=28;
                retained[i]=protect&&model.Scores[i]<model.Threshold&&invisible;
            }
            progress($"半透明モデル: {(colorModel.Fitted?$"濃度{colorModel.Opacity:P0}":"固定色")} / 同色候補 {retained.Count(v=>v)}サンプル",69);
        }
        if(modern){
            var decision=LogoTemporalModel.Decide(model.Scores,weak,retained,model.Threshold,interval,policy);reasons=decision.Reasons;
            // Mark only colour candidates actually retained; isolated white ads do not become programme by colour alone.
            for(var i=0;i<retained.Length;i++)retained[i]&=decision.Keep[i];
            model.Segments=Intervals(decision.Keep.Select(v=>v?1d:0).ToArray(),interval,duration,.5);
        }else if(protect){
            model.Segments=Intervals(model.Scores.Select((value,i)=>retained[i]?model.Threshold:value).ToArray(),interval,duration,model.Threshold);
        }
        if(interval>requested)progress($"長時間映像のメモリ制限により解析間隔は{interval:F0}秒です",69);
        progress(modern?"本編の連続性を考慮した境界を確定しています":protect&&retained.Any(v=>v)?"同色保護区間を含む境界を確定しています":"CM境界を0.1秒単位で精密化しています",70);
        foreach(var segment in model.Segments){if(modern||protect&&retained.Any(v=>v)){refined.Add(segment);continue;}var edges=new List<double>();foreach(var boundary in new[]{segment.Start,segment.End}){
            if(boundary<=0||boundary>=duration-.01){edges.Add(boundary);continue;}
            var origin=Math.Max(0,boundary-interval);var local=new List<sbyte[]>();
            await foreach(var frame in FramesAsync(path,.1,origin,Math.Min(2*interval,duration-origin),token))local.Add(Edges(Crop(frame,roiUsed),rp.W,rp.H));
            var values=Scores(local,model.Template);var rising=boundary==segment.Start;
            var transitions=Enumerable.Range(1,Math.Max(0,values.Length-1)).Where(i=>(values[i]>=model.Threshold)!=(values[i-1]>=model.Threshold)&&(values[i]>=model.Threshold)==rising).ToArray();
            edges.Add(transitions.Length==0?boundary:origin+transitions.MinBy(i=>Math.Abs(origin+i*.1-boundary))*.1);
        }if(edges[1]>edges[0])refined.Add(new(edges[0],edges[1]));}
        if(refined.Count==0)throw new ReviewRequiredException("本編区間を精密化できません。手動で区間を指定してください。");
        var positions=Enumerable.Range(0,rp.W*rp.H).Where(i=>model.Template[i*2]!=0||model.Template[i*2+1]!=0).ToArray();
        var x0=Math.Max(0,positions.Min(i=>i%rp.W)-2);var x1=Math.Min(rp.W,positions.Max(i=>i%rp.W)+3);
        var y0=Math.Max(0,positions.Min(i=>i/rp.W)-2);var y1=Math.Min(rp.H,positions.Max(i=>i/rp.W)+3);
        var proofRoi=new LogoRoi((rp.X+x0)/(double)Width,(rp.Y+y0)/(double)Height,(x1-x0)/(double)Width,(y1-y0)/(double)Height);
        var bestIndex=Enumerable.Range(0,model.Scores.Length).MaxBy(i=>model.Scores[i]);
        var proofTime=Math.Clamp((bestIndex+.5)*interval,0,duration-.1);
        refined=PadIntervals(refined,duration,requested*(modern?.25:.05));
        var proof=Crop(await GrayFrameAsync(path,proofTime,token),proofRoi);var pp=Pixels(proofRoi);
        return new CutPlan { Source=Path.GetFullPath(path),Duration=duration,Segments=refined,Location=model.Key,
            Threshold=model.Threshold,Confidence=model.Confidence,Roi=proofRoi,ProofGray=proof,ProofWidth=pp.W,ProofHeight=pp.H,
            ProofTime=proofTime,Scores=model.Scores,SampleInterval=interval,DetectionMode=mode,BackgroundRetained=retained,CutPolicy=policy,WeakScores=weak,SampleReasons=reasons,
            LogoForegroundRgb=colorModel?.Foreground??Array.Empty<double>(),LogoOpacity=colorModel?.Opacity??1,ColorModelFitted=colorModel?.Fitted??false };
    }
    internal static void Validate(CutPlan plan)
    {
        if(!double.IsFinite(plan.Duration)||plan.Duration<=0||plan.Segments.Count==0)throw new InvalidOperationException("本編区間がありません。");
        var last=0d;foreach(var segment in plan.Segments){if(!double.IsFinite(segment.Start+segment.End)||segment.Start<last||segment.End<=segment.Start||segment.End>plan.Duration+.001)throw new InvalidOperationException("区間は開始<終了、時間順、重複なしで指定してください。");last=segment.End;}
    }
    internal static string UniqueName(string folder,string stem,string extension)
    {
        Directory.CreateDirectory(folder);for(var i=0;i<100000;i++){var name=Path.Combine(folder,stem+(i==0?"":"+"+i)+extension);
            if(File.Exists(Path.ChangeExtension(name,"edit.json")))continue;
            try{using var file=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None);return name;}catch(IOException)when(File.Exists(name)){}
        }throw new IOException("保存先の連番を確保できません。");
    }
    internal static void ValidateVideoArgs(string[] args)
    {
        var allowed=new HashSet<string>{"-c:v","-preset","-rc","-cq","-crf","-b:v","-maxrate","-bufsize","-profile:v","-pix_fmt","-quality","-level"};
        if(args.Length%2!=0||args.Length>64)throw new InvalidOperationException("映像設定の形式が不正です。");
        for(var i=0;i<args.Length;i+=2)if(!allowed.Contains(args[i])||!Regex.IsMatch(args[i+1],@"^[A-Za-z0-9_.+]+$"))throw new InvalidOperationException("許可されていない映像設定です。");
    }
    internal async Task<string> ExportAsync(CutPlan original,string folder,string[] videoArgs,Action<string,double> progress,CancellationToken token)
    {
        var plan=original.Copy();Validate(plan);ValidateVideoArgs(videoArgs);token.ThrowIfCancellationRequested();
        if(!File.Exists(plan.Source))throw new FileNotFoundException("元動画がありません。",plan.Source);
        var output=UniqueName(folder,Path.GetFileNameWithoutExtension(plan.Source)+"_cut",".mp4");
        var temp=Path.Combine(Path.GetDirectoryName(output)!,".cm-work-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        var committed=false;var sidecar=Path.ChangeExtension(output,"edit.json");var wroteSide=false;
        try{
            for(var i=0;i<plan.Segments.Count;i++){
                var segment=plan.Segments[i];progress($"CMカット書出 {i+1}/{plan.Segments.Count}区間",75+i*22d/plan.Segments.Count);
                var args=new List<string>{"-v","error","-nostdin","-y","-ss",N(segment.Start),"-i",plan.Source,"-t",N(segment.End-segment.Start),"-map","0:v:0","-map","0:a:0?","-sn","-dn"};
                args.AddRange(videoArgs.Length>0?videoArgs:new[]{"-c:v","libx264","-preset","veryfast","-crf","18"});
                args.AddRange(new[]{"-c:a","aac","-b:a","192k","-af","aresample=async=1:first_pts=0","-movflags","+faststart",Path.Combine(temp,$"part{i:D5}.mp4")});
                await CaptureAsync(ffmpeg,args,token);
            }
            var parts=Path.Combine(temp,"parts.txt");await File.WriteAllLinesAsync(parts,Enumerable.Range(0,plan.Segments.Count).Select(i=>$"file 'part{i:D5}.mp4'"),token);
            var assembled=Path.Combine(temp,"result.mp4");progress("本編区間を結合・確認しています",98);
            await CaptureAsync(ffmpeg,new[]{"-v","error","-nostdin","-y","-f","concat","-safe","0","-i",parts,"-c","copy","-movflags","+faststart",assembled},token);
            var actual=await DurationAsync(assembled,token);if(Math.Abs(actual-plan.Segments.Sum(s=>s.End-s.Start))>Math.Max(1,plan.Segments.Count*.15))throw new InvalidOperationException("出力時間が予定と一致しません。");
            plan.Output=output;plan.VideoArgs=videoArgs;
            await using(var stream=new FileStream(sidecar,FileMode.CreateNew)){wroteSide=true;await JsonSerializer.SerializeAsync(stream,plan,JsonOptions,token);}
            token.ThrowIfCancellationRequested();File.Move(assembled,output,true);committed=true;return output;
        }finally{if(!committed){File.Delete(output);if(wroteSide)File.Delete(sidecar);}try{if(Directory.Exists(temp))Directory.Delete(temp,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    internal static CutPlan LoadPlan(string path)
    {
        if(new FileInfo(path).Length>8*1024*1024)throw new InvalidOperationException("編集記録が大きすぎます。");
        var plan=JsonSerializer.Deserialize<CutPlan>(File.ReadAllText(path),JsonOptions)??throw new InvalidOperationException("編集記録を読めません。");
        if(plan.Format!="ts-cut-v1")throw new InvalidOperationException("TsToMp4の編集記録ではありません。");Validate(plan);ValidateVideoArgs(plan.VideoArgs);return plan;
    }
    internal static LogoProfile LoadProfile(string path)
    {
        if(new FileInfo(path).Length>2*1024*1024)throw new InvalidOperationException("ロゴ基準が大きすぎます。");
        var profile=JsonSerializer.Deserialize<LogoProfile>(File.ReadAllText(path),JsonOptions)??throw new InvalidOperationException("ロゴ基準を読めません。");
        var p=Pixels(profile.Roi);if(profile.Format!="ts-logo-v1"||p.W!=profile.Width||p.H!=profile.Height||profile.Gray.Length!=p.W*p.H)throw new InvalidOperationException("ロゴ基準の形式が不正です。");return profile;
    }
    internal static Bitmap ProofBitmap(CutPlan plan)
    {
        if(plan.ProofWidth<=0||plan.ProofHeight<=0||plan.ProofWidth>Width||plan.ProofHeight>Height||plan.ProofGray.Length!=plan.ProofWidth*plan.ProofHeight)throw new InvalidOperationException("検出画像がありません。");
        var bitmap=new Bitmap(plan.ProofWidth,plan.ProofHeight);for(var y=0;y<bitmap.Height;y++)for(var x=0;x<bitmap.Width;x++){var value=plan.ProofGray[y*bitmap.Width+x];bitmap.SetPixel(x,y,Color.FromArgb(value,value,value));}return bitmap;
    }
}
