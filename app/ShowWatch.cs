using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SlideClock;

/// Listens to native PowerPoint events. Only the matching, captured slide show view can ever exit.
internal sealed class ShowWatch : IDisposable
{
    public enum Connection { Waiting, Ready, ExistingShow, Multiple, Paused }
    static readonly Guid AppClass=new("91493441-5A91-11CF-8700-00AA0060263B"), Events=new("914934C2-5A91-11CF-8700-00AA0060263B");
    [DllImport("oleaut32")] static extern int GetActiveObject(ref Guid cls,nint reserved,[MarshalAs(UnmanagedType.IUnknown)] out object app);
    [DllImport("user32")] static extern bool IsWindow(nint h);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    delegate void PptEvent([MarshalAs(UnmanagedType.IDispatch)] object target);
    readonly PptEvent begin,end;
    object? application;
    bool eventsAttached;
    public bool Listening{get;private set;}=true;
    public Connection Link{get;private set;}=Connection.Waiting;
    public string Last{get;private set;}="";
    public int Seconds{get;set;}=180;
    public AtZeroBehavior OnZero{get;set;}=AtZeroBehavior.ExitSlideShow;
    public bool Manual{get;private set;}
    readonly SessionClock session=new();
    public bool Ring=>session.Expired;
    public bool TimerPaused=>session.Paused;
    public bool Busy=>Counting||Ring;
    public nint Window=>active?.Handle??0;
    public long Generation{get;private set;}
    public int Remaining=>session.Active?session.Frame(Now).Seconds:0;
    public CountdownFrame Frame(long now)=>session.Frame(now);
    public bool Counting=>session.Counting;
    public Action<string>? Trace;
    public ReminderTimeline Timeline{get;set;}=ReminderTimeline.Default();
    public Action? Opened;
    public Action<Reminder,TimerCue,long>? Cue;
    CueRun? run;
    int runLength;
    public CueLook Look(long now)=>run?.Look(session.ElapsedSeconds(now))??default;
    public Action<long>? CueCancelled;
    long cueGeneration;
    public long SoundGeneration=>cueGeneration;
    public void ToggleTimerPause()
    {
        bool was=TimerPaused;session.TogglePause(Now);
        if(was!=TimerPaused)Trace?.Invoke(TimerPaused?"timer paused":"timer resumed");
    }
    public string FileLabel=>active?.Name??"";
    sealed record Show(object Com,object Pres,string Name,nint Handle,uint Pid);
    Show? active;
    object? pending;
    long pendingAt,nextAttach,lastTick,idleProbe;
    AtZeroBehavior onZeroForShow;
    long beginRevision;
    long? endObservedAt;

    static long Now=>Stopwatch.GetTimestamp();
    static bool Same(object a,object b)
    {
        if(ReferenceEquals(a,b))return true;
        nint aa=0,bb=0;
        try{aa=Marshal.GetIUnknownForObject(a);bb=Marshal.GetIUnknownForObject(b);return aa==bb;}
        finally{if(aa!=0)Marshal.Release(aa);if(bb!=0)Marshal.Release(bb);}
    }
    static bool OfficeBusy(Exception e)=>e.HResult is unchecked((int)0x80010001) or unchecked((int)0x8001010A);
    public ShowWatch(){begin=Begin;end=End;}
    public void SetListening(bool value)
    {
        if(value==Listening)return;
        Listening=value;
        if(!value){if(!Manual)Cancel("已暂停自动监听");Detach();Link=Connection.Paused;Trace?.Invoke("paused");}
        else{Link=Connection.Waiting;nextAttach=0;idleProbe=0;Trace?.Invoke("resumed");}
    }
    void Attach()
    {
        if(!Listening||application!=null||Now<nextAttach)return;
        nextAttach=Now+Stopwatch.Frequency;
        try{
            var cls=AppClass;if(GetActiveObject(ref cls,0,out var app)<0)return;
            application=app;
            ComEventsHelper.Combine(app,Events,2011,begin);
            try{ComEventsHelper.Combine(app,Events,2014,end);}catch{ComEventsHelper.Remove(app,Events,2011,begin);throw;}
            eventsAttached=true;
            var shows=Snapshot();Link=shows.Count switch{0=>Connection.Ready,1=>Connection.ExistingShow,_=>Connection.Multiple};
            Trace?.Invoke("ready");
        }catch{Detach();Link=Connection.Waiting;}
    }
    void Detach()
    {
        pending=null;var app=application;application=null;
        if(app!=null&&eventsAttached){try{ComEventsHelper.Remove(app,Events,2011,begin);}catch{}try{ComEventsHelper.Remove(app,Events,2014,end);}catch{}}
        eventsAttached=false;
    }
    static Show? Read(object obj)
    {
        dynamic v=obj;object p=v.Presentation;string name=(string)((dynamic)p).Name;
        nint h=(nint)((Microsoft.Office.Interop.PowerPoint.SlideShowWindow)obj).HWND;
        if(h==0||!IsWindow(h)||GetWindowThreadProcessId(h,out var pid)==0)return null;
        return new Show(obj,p,name,h,pid);
    }
    List<Show> Snapshot()
    {
        dynamic a=application!;dynamic windows=a.SlideShowWindows;int count=(int)windows.Count;var list=new List<Show>();
        for(int i=1;i<=count;i++){var v=Read((object)windows.Item(i));if(v==null)throw new InvalidOperationException("放映窗口尚不稳定");list.Add(v);}
        return list;
    }
    static bool Match(Show a,Show b)=>a.Handle==b.Handle&&a.Pid==b.Pid&&Same(a.Com,b.Com)&&Same(a.Pres,b.Pres);
    void Begin(object com)
    {
        if(!Listening||(Manual&&session.Counting&&Remaining>0))return;
        beginRevision++;pending=com;pendingAt=Now;Trace?.Invoke("PPT SlideShowBegin received");
    }
    void End(object pres)
    {
        // PowerPoint can fire End inside our own COM Exit call, and provides a
        // Presentation, not a slideshow window. Wait for actual window removal.
        try{if(active!=null&&Same(active.Pres,pres))endObservedAt=Now;}
        catch(Exception ex){Trace?.Invoke("PPT end identity unavailable "+ex.GetType().Name);}
    }
    void Start(Show v)
    {
        active=v;Manual=false;onZeroForShow=OnZero;endObservedAt=null;
        session.Start(pendingAt,Seconds,0);Generation++;cueGeneration++;Last="";Trace?.Invoke($"begin {Generation} {v.Name}");
        BeginTimeline();
    }
    public void StartManual()
    {
        if(Busy)return;
        pending=null;Manual=true;session.Start(Now,Seconds,0);onZeroForShow=AtZeroBehavior.Continue;Generation++;cueGeneration++;Last="";Trace?.Invoke("manual");
        BeginTimeline();
    }
    public void Cancel(string reason="已结束本次计时",bool explicitExit=false)
    {
        CloseRun(reason,explicitExit?Departure.Deliberate:Departure.Uncertain);
    }
    enum Departure { Deliberate, Uncertain, AtZero }
    void CloseRun(string reason,Departure why,bool keepPending=false)
    {
        if(!keepPending)pending=null;
        if(session.Active)
        {
            Trace?.Invoke("stop "+Generation+" "+reason);Last=reason;
            // An intentional zero owns its final cue, even if PowerPoint raises End in Exit().
            // User-driven leave and uncertain ownership cancel outstanding audio first.
            var exits=run?.Leave(why==Departure.Deliberate)??[];
            if(why!=Departure.AtZero)CueCancelled?.Invoke(cueGeneration);
            if(exits.LastOrDefault(p=>p.Sound.Length>0) is {} exit)
                Cue?.Invoke(exit,TimerCue.End,++cueGeneration);
        }
        run=null;active=null;Manual=false;session.Clear();endObservedAt=null;
        onZeroForShow=AtZeroBehavior.Continue;Generation++;idleProbe=0;
    }
    public void Tick()
    {
        long now=Now;var gap=lastTick==0?0:Stopwatch.GetElapsedTime(lastTick,now).TotalSeconds;lastTick=now;
        if(gap>5&&Counting&&!TimerPaused&&!Manual){Cancel("电脑休眠或监听中断，未关闭任何窗口");return;}
        if(Manual&&Advance(now)==TimerCue.End)Trace?.Invoke("manual-expiry");
        if(!Listening)return;
        if(application==null){Attach();return;}
        if(Manual&&session.Counting)return;
        if(active==null&&pending==null&&now<idleProbe)return;
        idleProbe=now+Stopwatch.Frequency;
        try{
            var shows=Snapshot();
            if(shows.Count>1)
            {
                if(active!=null)Cancel("检测到多个放映窗口，已结束本次计时");
                pending=null;Link=Connection.Multiple;return;
            }
            if(pending!=null&&Stopwatch.GetElapsedTime(pendingAt).TotalSeconds>2)pending=null;
            if(pending is {} item&&shows.Count==1)
            {
                long candidateRevision=beginRevision;
                if(Same(item,shows[0].Com)&&candidateRevision==beginRevision)
                {
                    if(active!=null&&!Match(active,shows[0]))
                        CloseRun("放映已切换，已结束本次计时",Departure.Uncertain,keepPending:true);
                    if(Manual&&session.Expired)
                        CloseRun("新的 PowerPoint 放映已接管计时",Departure.Uncertain,keepPending:true);
                    if(candidateRevision==beginRevision)
                    {
                        pending=null;
                        if(active==null&&!Manual)Start(shows[0]);
                    }
                }
            }
            if(active==null){Link=shows.Count==0?Connection.Ready:Connection.ExistingShow;return;}
            var a=active;long g=Generation;
            if(shows.Count!=1||!Match(a,shows[0]))
            {
                bool left=shows.Count==0||endObservedAt.HasValue;
                CloseRun(left?"放映已退出，计时已结束":"放映已切换，计时已结束",
                    left?Departure.Deliberate:Departure.Uncertain,keepPending:true);
                Link=shows.Count==0?Connection.Ready:Connection.ExistingShow;
                return;
            }
            if(endObservedAt is long reported)
            {
                // Office notifies before the fullscreen HWND necessarily disappears. Briefly
                // withhold reminders and control. A still-matching live show afterwards wins.
                if(Stopwatch.GetElapsedTime(reported,now).TotalSeconds<.5)return;
                endObservedAt=null;Trace?.Invoke("stale PPT end ignored");
            }
            Link=Connection.Ready;
            if(Advance(now)!=TimerCue.End)return;
            if(onZeroForShow!=AtZeroBehavior.ExitSlideShow){Trace?.Invoke("reminder "+g+" "+a.Name);return;}
            // Recheck immediately before crossing the only boundary allowed to control PowerPoint.
            // No keyboard injection, file/application close, or retry after ambiguity.
            var revision=beginRevision;
            var at=Snapshot();
            if(at.Count!=1||!Match(a,at[0])||g!=Generation||!ReferenceEquals(a,active))
            {CloseRun("无法确认原放映，未退出",Departure.AtZero,keepPending:true);return;}
            dynamic target=a.Com;object view=target.View;
            if(g!=Generation||revision!=beginRevision||!ReferenceEquals(a,active)||pending!=null||endObservedAt.HasValue||
                GetWindowThreadProcessId(a.Handle,out var exactPid)==0||exactPid!=a.Pid)
            {CloseRun("无法确认原放映，未退出",Departure.AtZero,keepPending:true);return;}
            ((dynamic)view).Exit();
            Trace?.Invoke("exit "+g+" "+a.Name);
            CloseRun("时间到，已退出本次放映",Departure.AtZero,keepPending:true);
        }
        catch(Exception ex) when(OfficeBusy(ex))
        {
            if(active!=null&&session.Expired)CloseRun("PowerPoint 正忙，未强制退出",Departure.AtZero);
        }
        catch(Exception ex){Trace?.Invoke("disconnected "+ex);Cancel("与 PowerPoint 的连接中断，未关闭任何窗口");Detach();Link=Connection.Waiting;}
    }
    void BeginTimeline()
    {
        runLength=Seconds;run=new CueRun(Timeline,runLength);Opened?.Invoke();Dispatch(0);
    }
    void Dispatch(double used)
    {
        if(run==null)return;
        var due=run.Due(used);
        static TimerCue Type(Reminder p)=>p.When switch{When.Start=>TimerCue.Start,When.Zero=>TimerCue.End,_=>TimerCue.Warning};
        foreach(var c in due)Trace?.Invoke("cue "+Type(c.Point));
        if(CueRun.SoundFor(due,runLength,used) is {} sound)
            Cue?.Invoke(sound,Type(sound),cueGeneration);
    }
    TimerCue? Advance(long now)
    {
        var cue=session.Advance(now);
        if(cue==TimerCue.End)
        {
            // Stop any earlier clip, even if the zero reminder has no playable sound.
            CueCancelled?.Invoke(cueGeneration);cueGeneration++;
        }
        if(!session.Paused)Dispatch(session.ElapsedSeconds(now));
        return cue;
    }
    public void Dispose(){SetListening(false);Cancel();}
}
