

namespace SlideClock;

internal enum When { Start, Remaining, Elapsed, Zero, Leave }
internal enum Tint { None, Mint, Amber, Coral }
internal enum Motion { None, Pulse, DoublePulse }
internal enum Until { ForSeconds, Zero, Leave }
internal readonly record struct SpanRule(Until Until,double Seconds)
{
    public static SpanRule Brief=>new(Until.ForSeconds,2);
    public double End(double at,int total)=>Until switch
    {
        Until.Zero=>total,Until.Leave=>double.PositiveInfinity,_=>at+Math.Clamp(Seconds,.1,7200)
    };
}
internal sealed record Reminder(string Id,When When,int Seconds,Tint Color,SpanRule ColorSpan,
    Motion Motion,SpanRule MotionSpan,string Sound)
{
    public double At(int total)=>When switch {When.Start=>0,When.Zero=>total,When.Leave=>double.PositiveInfinity,
        When.Elapsed=>Seconds,When.Remaining=>total-Seconds,_=>double.NaN};
    public bool AtThisDuration(int total)=>When==When.Leave|| (At(total)>=0&&At(total)<=total&&!(When==When.Remaining&&Seconds>=total));
    public string Label()=>When switch {When.Start=>"开始",When.Zero=>"时间到",When.Leave=>"退出放映",When.Elapsed=>$"已过 {Seconds} 秒",_=>$"还剩 {Seconds} 秒"};
}
internal sealed record ReminderTimeline(Reminder[] Points)
{
    public static ReminderTimeline Default(int warning=30)
    {
        var brief=SpanRule.Brief;
        List<Reminder> list=[new("start",When.Start,0,Tint.None,brief,Motion.None,brief,"start.wav")];
        if(warning>0)list.Add(new("warning",When.Remaining,warning,Tint.Amber,new(Until.Zero,2),Motion.DoublePulse,brief,warning==30?"warning-30.wav":"tone"));
        list.Add(new("zero",When.Zero,0,Tint.Coral,new(Until.Leave,2),Motion.Pulse,brief,"end.wav"));
        return new([..list]);
    }
    public string Summary(int total){int on=Points.Count(x=>x.AtThisDuration(total)),off=Points.Length-on;return $"{on} 个提醒"+(off>0?$"（{off} 个未启用）":"");}
    public static bool SoundKey(string? key)=>key is "" or "tone" or "start.wav" or "warning-30.wav" or "end.wav"
        || key is {Length:68} && key.EndsWith(".wav",StringComparison.Ordinal) && key[..64].All(c=>char.IsAsciiHexDigit(c));
    public bool Valid()=>Points is {Length:<=96} && Points.All(x=>x is not null)&&Points.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()==Points.Length
        &&Points.All(p=>!string.IsNullOrEmpty(p.Id)&&p.Id.Length<=64&&Enum.IsDefined(p.When)&&Enum.IsDefined(p.Color)&&Enum.IsDefined(p.Motion)
        &&p.Seconds is >=0 and <=7200&&ValidSpan(p.ColorSpan)&&ValidSpan(p.MotionSpan)&&SoundKey(p.Sound));
    static bool ValidSpan(SpanRule s)=>Enum.IsDefined(s.Until)&&double.IsFinite(s.Seconds)&&s.Seconds is >=.1 and <=7200;
}
internal readonly record struct Placed(Reminder Point,double At);
internal readonly record struct CueLook(Tint Color,Motion Motion,double Phase);
/// Immutable schedule for one run; extending a duration moves remaining-relative points only.
internal sealed class CueRun
{
    readonly Placed[] scheduled;
    readonly Reminder[] exits;
    int next;
    bool left;
    readonly int total;
    public CueRun(ReminderTimeline spec,int total)
    {
        this.total=Math.Clamp(total,1,7200);
        scheduled=spec.Points.Where(p=>p.When!=When.Leave).Select(p=>new Placed(p,p.At(this.total)))
            .Where(x=>x.Point.AtThisDuration(this.total)).OrderBy(x=>x.At)
            .ThenBy(x=>x.Point.When==When.Zero?1:0).ToArray();
        exits=spec.Points.Where(x=>x.When==When.Leave).ToArray();
    }
    public IReadOnlyList<Placed> Due(double elapsed)
    {
        if(left||next>=scheduled.Length||scheduled[next].At>elapsed)return Array.Empty<Placed>();
        int old=next;while(next<scheduled.Length&&scheduled[next].At<=elapsed)next++;
        return new ArraySegment<Placed>(scheduled,old,next-old);
    }
    public IReadOnlyList<Reminder> Leave(bool explicitExit)
    {
        if(left)return Array.Empty<Reminder>();
        left=true;return explicitExit?exits:Array.Empty<Reminder>();
    }
    public CueLook Look(double t)
    {
        if(left)return default;
        var tint=Tint.None;var motion=Motion.None;double phase=0;
        foreach(var p in scheduled)
        {
            if(p.At>t)break;
            if(p.Point.Color!=Tint.None&&t<p.Point.ColorSpan.End(p.At,total))tint=p.Point.Color;
            if(p.Point.Motion!=Motion.None&&t<p.Point.MotionSpan.End(p.At,total))
            {motion=p.Point.Motion;phase=(t-p.At)/Math.Max(.1,p.Point.MotionSpan.Until==Until.ForSeconds?p.Point.MotionSpan.Seconds:2);}
        }
        return new(tint,motion,phase);
    }
    // Several overdue events can arrive in one poll. Deliver one current sound, never a burst.
    public static Reminder? SoundFor(IReadOnlyList<Placed> due,int total,double t)
        => due.LastOrDefault(x=>x.Point.Sound.Length>0&&(t<total||x.At>=total)).Point;
    public static string[] Warnings(ReminderTimeline spec,int total,Func<string,double> soundLength)
    {
        List<string> issues=[];
        var placed=spec.Points.Where(p=>p.When!=When.Leave).Select(p=>new Placed(p,p.At(total))).OrderBy(p=>p.At).ThenBy(p=>p.Point.When==When.Zero?1:0).ToArray();
        Placed? prior=null;double end=0;
        foreach(var x in placed)
        {
            if(!x.Point.AtThisDuration(total)){issues.Add(x.Point.Label()+"不在本次时长内，未启用");continue;}
            if(x.Point.Sound.Length==0)continue;
            if(prior is {} last&&x.At<end)issues.Add($"{last.Point.Label()}和{x.Point.Label()}的声音重叠，后一句优先");
            prior=x;end=x.At+Math.Max(.01,soundLength(x.Point.Sound));
        }
        return [..issues];
    }
}
