namespace TsToMp4Gui;

internal sealed record LogoColorModel(double[] Foreground,double Opacity,bool Fitted);
internal static class LogoTemporalModel
{
    internal static LogoColorModel FitColor(List<(double[] Background,double[] Foreground)> observations)
    {
        if(observations.Count<8)return new(new[]{255d,255d,255d},1,false);
        var meanB=Enumerable.Range(0,3).Select(c=>observations.Average(p=>p.Background[c])).ToArray();
        var meanF=Enumerable.Range(0,3).Select(c=>observations.Average(p=>p.Foreground[c])).ToArray();
        var variance=observations.Sum(p=>Enumerable.Range(0,3).Sum(c=>Math.Pow(p.Background[c]-meanB[c],2)));
        if(variance/observations.Count<300)return new(meanF,1,false);
        var covariance=observations.Sum(p=>Enumerable.Range(0,3).Sum(c=>(p.Background[c]-meanB[c])*(p.Foreground[c]-meanF[c])));
        var estimate=1-covariance/variance;
        if(estimate<.03||estimate>1.05)return new(meanF,1,false);
        var opacity=Math.Clamp(estimate,.03,1);
        var intrinsic=Enumerable.Range(0,3).Select(c=>Math.Clamp(meanB[c]+(meanF[c]-meanB[c])/opacity,0,255)).ToArray();
        var error=Math.Sqrt(observations.Average(p=>Enumerable.Range(0,3).Average(c=>Math.Pow((1-opacity)*p.Background[c]+opacity*intrinsic[c]-p.Foreground[c],2))));
        return error<=20?new(intrinsic,opacity,true):new(meanF,1,false);
    }
    internal static List<(int Start,int End)> Runs(bool[] values,bool value)
    {
        var result=new List<(int,int)>();for(var i=0;i<values.Length;){if(values[i]!=value){i++;continue;}var start=i;while(i<values.Length&&values[i]==value)i++;result.Add((start,i));}return result;
    }
    internal static (bool[] Keep,string[] Reasons) Decide(double[] strong,double[] weak,bool[] ambiguous,double threshold,double interval,string policy)
    {
        if(policy is not ("programme" or "safe"))throw new InvalidOperationException("判定方針が不正です。");
        if(strong.Length!=weak.Length||strong.Length!=ambiguous.Length||interval<=0)throw new InvalidOperationException("判定データが不正です。");
        var keep=weak.Select(v=>v>=Math.Max(.5,threshold)).ToArray();
        var reasons=Enumerable.Range(0,keep.Length).Select(i=>keep[i]?(strong[i]>=threshold?"ロゴ検出":"薄いロゴを検出"):"ロゴ不在候補").ToArray();
        foreach(var (start,end) in Runs(keep,false)){
            var length=(end-start)*interval;var bounded=start>0&&end<keep.Length;
            var hidden=Enumerable.Range(start,end-start).Count(i=>ambiguous[i])>=Math.Max(1,(end-start)*.6);
            var bridge=bounded&&(length<=5||hidden&&length<=15);
            var uncertain=policy=="safe"&&length<20;
            if(bridge||uncertain)for(var i=start;i<end;i++){keep[i]=true;reasons[i]=bridge?(hidden?"半透明・同色による短い消失を保持":"前後の本編から短い消失を保持"):"ロゴ不在が20秒未満のため保持";}
            else for(var i=start;i<end;i++)reasons[i]="持続したロゴ不在（カット候補）";
        }
        if(policy=="programme")foreach(var (start,end) in Runs(keep,true)){
            // Short weak-only islands in ads must not count as programme; a real run has a clear logo anchor.
            if((end-start)*interval<30&&!Enumerable.Range(start,end-start).Any(i=>strong[i]>=threshold))
                for(var i=start;i<end;i++){keep[i]=false;reasons[i]="短い弱反応のみ・本編の確証なし（カット候補）";}
        }
        return(keep,reasons);
    }
    internal static string[] Guard(CutPlan plan,bool enabled,double expectedMinutes=0,double toleranceMinutes=2)
    {
        if(!enabled)return Array.Empty<string>();
        if(!double.IsFinite(expectedMinutes)||!double.IsFinite(toleranceMinutes)||expectedMinutes<0||toleranceMinutes<0)throw new InvalidOperationException("想定本編長の設定が不正です。");
        var messages=new List<string>();var seconds=plan.Segments.Sum(s=>s.End-s.Start);
        if(expectedMinutes>0&&Math.Abs(seconds/60-expectedMinutes)>toleranceMinutes)
            messages.Add($"予定本編 {seconds/60:F1}分が想定 {expectedMinutes:F1}±{toleranceMinutes:F1}分の範囲外です。");
        if(plan.Duration>=300&&seconds/plan.Duration<.65)messages.Add($"保持率が{seconds/plan.Duration:P0}と低すぎます（65%未満）。");
        if(plan.Segments.Count>Math.Max(30,plan.Duration/60*2))messages.Add($"本編が{plan.Segments.Count}区間に分断されています。");
        return messages.ToArray();
    }
}
