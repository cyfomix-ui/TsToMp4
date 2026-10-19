using System.Globalization;
namespace TsToMp4Gui;
internal static class MediaDuration
{
    internal static async Task<double> ReadAsync(string ffprobe,string path,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var data=await LogoCutEngine.CaptureAsync(ffprobe,new[]{"-v","error","-show_entries","format=duration","-of","default=noprint_wrappers=1:nokey=1",path},timeout.Token);
        var text=System.Text.Encoding.UTF8.GetString(data).Trim();
        if(!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out var seconds)||!double.IsFinite(seconds)||seconds<=0)throw new InvalidOperationException("再生時間を取得できません。");
        return seconds;
    }
    internal static string Format(double seconds)=>double.IsFinite(seconds)&&seconds>0?$"{(int)(seconds/3600):00}:{(int)(seconds/60)%60:00}:{(int)seconds%60:00}":"—";
}
