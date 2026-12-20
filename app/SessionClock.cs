using System.Diagnostics;

namespace SlideClock;

internal enum TimerCue { Start, Warning, End }
internal enum TimerPhase { Counting, Warning, Paused, Expired }
internal readonly record struct CountdownFrame(int Seconds,double Progress,double AnimationSeconds,TimerPhase Phase);

/// State of the one timed session. Callers inject Stopwatch ticks for deterministic tests.
internal sealed class SessionClock
{
    long? began,paused,expired;
    int duration,warning;
    bool warned;
    public bool Counting=>began.HasValue&&!expired.HasValue;
    public bool Paused=>Counting&&paused.HasValue;
    public bool Expired=>expired.HasValue;
    public bool Active=>began.HasValue;
    public int WarningSeconds=>warning;

    public void Start(long now,int seconds,int warningSeconds)
    {
        began=now;paused=expired=null;duration=Math.Max(1,seconds);
        warning=Math.Clamp(warningSeconds,0,duration-1);warned=false;
    }
    public void Clear(){began=paused=expired=null;warned=false;}
    public double ElapsedSeconds(long now)=>Elapsed(now);
    double Elapsed(long now)=>began is long start?Math.Max(0,(double)((paused??now)-start)/Stopwatch.Frequency):0;
    public void TogglePause(long now)
    {
        if(!Counting)return;
        if(paused is long frozen){began+=now-frozen;paused=null;}
        else if(Elapsed(now)<duration)paused=now;
    }
    public CountdownFrame Frame(long now)
    {
        double used=Elapsed(now);
        int left=Expired?0:Math.Max(0,(int)Math.Ceiling(duration-used));
        var phase=Expired?TimerPhase.Expired:Paused?TimerPhase.Paused:left<=warning&&warning>0?TimerPhase.Warning:TimerPhase.Counting;
        double animation=expired is long end?Math.Max(0,(double)(now-end)/Stopwatch.Frequency):used;
        return new(left,Expired?1:Math.Clamp(used/Math.Max(duration,1),0,1),animation,phase);
    }
    public TimerCue? Advance(long now)
    {
        if(!Counting||Paused)return null;
        var frame=Frame(now);
        if(frame.Seconds==0){expired=now;return TimerCue.End;}
        if(!warned&&frame.Phase==TimerPhase.Warning){warned=true;return TimerCue.Warning;}
        return null;
    }
}
