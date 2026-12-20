using System.Diagnostics;
using SlideClock;

var failures=new List<string>();
int pass=0;
void Test(string name,Action check)
{
    try{check();pass++;Console.WriteLine("PASS "+name);}
    catch(Exception error){failures.Add(name);Console.Error.WriteLine($"FAIL {name}: {error.Message}");}
}
void Assert(bool value,string message="unexpected outcome")
{
    if(!value)throw new InvalidOperationException(message);
}
void Equal<T>(T value,T expected) where T:notnull
    =>Assert(EqualityComparer<T>.Default.Equals(value,expected),$"expected {expected}, got {value}");
Reminder Mark(string id,When when,int seconds,string sound="tone")
    =>new(id,when,seconds,Tint.None,SpanRule.Brief,Motion.None,SpanRule.Brief,sound);
ReminderTimeline Spec(params Reminder[] points)=>new(points);
string Ids(IReadOnlyList<Placed> due)=>string.Join(",",due.Select(x=>x.Point.Id));
long Tick(double seconds)=>(long)Math.Round((100+seconds)*Stopwatch.Frequency);

Test("default presets schedule start, thirty seconds left and zero at exact edges",()=>
{
    var run=new CueRun(ReminderTimeline.Default(),180);
    Equal(Ids(run.Due(0)),"start");
    Equal(Ids(run.Due(149.999)),"");
    Equal(Ids(run.Due(150)),"warning");
    Equal(Ids(run.Due(179.999)),"");
    Equal(Ids(run.Due(180)),"zero");
    Assert(run.Due(181).Count==0);
});
Test("shorter runs keep a thirty-second warning inactive instead of playing it at start",()=>
{
    var spec=ReminderTimeline.Default();
    foreach(var duration in new[]{3,29,30})
    {
        var run=new CueRun(spec,duration);Equal(Ids(run.Due(0)),"start");
        Equal(Ids(run.Due(duration)),"zero");Assert(spec.Summary(duration).Contains("2 个提醒")&&spec.Summary(duration).Contains("1 个未启用"));
        Assert(CueRun.Warnings(spec,duration,_=>.2).Length==1);
    }
    Equal(Ids(new CueRun(spec,31).Due(1)),"start,warning");
});
Test("zero wins audio at equal timestamps regardless of input order",()=>
{
    var run=new CueRun(Spec(Mark("zero",When.Zero,0,"end.wav"),Mark("elapsed",When.Elapsed,180),Mark("remaining",When.Remaining,0)),180);
    var due=run.Due(180);
    Equal(Ids(due),"elapsed,remaining,zero");
    Equal(CueRun.SoundFor(due,180,180)?.Id??"","zero");
});
Test("silence does not swallow a simultaneous nonempty sound",()=>
{
    var run=new CueRun(Spec(Mark("visual",When.Zero,0,""),Mark("sound",When.Elapsed,180)),180);
    Equal(CueRun.SoundFor(run.Due(181),180,181)?.Id??"","sound");
});
Test("repeated and retrograde snapshots never re-issue delivered events",()=>
{
    var run=new CueRun(ReminderTimeline.Default(),180);
    Equal(Ids(run.Due(150)),"start,warning");
    Equal(Ids(run.Due(0)),"");
    Equal(Ids(run.Due(150)),"");
    Equal(Ids(run.Due(180)),"zero");
    Equal(Ids(run.Due(180)),"");
});
Test("missed time selects one current sound, never replays stale audio after deadline",()=>
{
    var run=new CueRun(ReminderTimeline.Default(),180);
    var due=run.Due(154);
    Equal(Ids(due),"start,warning");
    Equal(CueRun.SoundFor(due,180,154)?.Id??"","warning");
    var firstLate=new CueRun(ReminderTimeline.Default(),180);
    Equal(CueRun.SoundFor(firstLate.Due(181),180,181)?.Id??"","zero");
    var noZero=new CueRun(Spec(Mark("mid",When.Elapsed,80)),180);
    Assert(CueRun.SoundFor(noZero.Due(181),180,181) is null);
});
Test("manual cancellation invalidates future cues and decorations",()=>
{
    var run=new CueRun(ReminderTimeline.Default(),180);
    Assert(run.Due(150).Count==2);
    Equal(run.Look(150).Color,Tint.Amber);
    Assert(run.Leave(false).Count==0);
    Assert(run.Due(190).Count==0);
    Equal(run.Look(190),default(CueLook));
});
Test("explicit leave emits only configured leave cue and never emits future zero",()=>
{
    var run=new CueRun(Spec(Mark("leave",When.Leave,0,"tone"),Mark("zero",When.Zero,0,"end.wav")),180);
    Assert(run.Due(10).Count==0);
    Equal(string.Join(",",run.Leave(true).Select(p=>p.Id)),"leave");
    Assert(run.Leave(true).Count==0&&run.Due(999).Count==0);
});
Test("empty timeline has no default effects or cues",()=>
{
    var spec=Spec();
    Assert(spec.Valid());
    var run=new CueRun(spec,180);
    Assert(run.Due(500).Count==0&&run.Leave(true).Count==0);
    Equal(run.Look(10),default(CueLook));
});
Test("every slideshow gets a clean schedule and prior edits cannot rewrite its copy",()=>
{
    var spec=Spec(Mark("start",When.Start,0),Mark("warn",When.Remaining,30));
    var first=new CueRun(spec,180);
    Equal(Ids(first.Due(0)),"start");
    spec.Points[1]=Mark("edited",When.Elapsed,1);
    Equal(Ids(first.Due(149.999)),"");
    Equal(Ids(first.Due(150)),"warn");
    first.Leave(false);
    var second=new CueRun(spec,180);
    Equal(Ids(second.Due(1)),"start,edited");
    Assert(first.Due(999).Count==0);
});
Test("tint and motion have independent lengths, boundaries and phase",()=>
{
    var run=new CueRun(Spec(Mark("warn",When.Elapsed,10) with
       {Color=Tint.Amber,ColorSpan=new(Until.ForSeconds,4),Motion=Motion.DoublePulse,MotionSpan=new(Until.ForSeconds,2)}),180);
    Equal(run.Look(9.999),default(CueLook));
    Equal(run.Look(10),new CueLook(Tint.Amber,Motion.DoublePulse,0));
    Equal(run.Look(11),new CueLook(Tint.Amber,Motion.DoublePulse,.5));
    Equal(run.Look(12),new CueLook(Tint.Amber,Motion.None,0));
    Equal(run.Look(14),default(CueLook));
});
Test("until zero expires; until leaving stays through overtime",()=>
{
    var run=new CueRun(Spec(
        Mark("warning",When.Remaining,30) with{Color=Tint.Amber,ColorSpan=new(Until.Zero,1)},
        Mark("end",When.Zero,0) with{Color=Tint.Coral,ColorSpan=new(Until.Leave,1),Motion=Motion.Pulse}),180);
    Equal(run.Look(179.99).Color,Tint.Amber);
    Equal(run.Look(180),new CueLook(Tint.Coral,Motion.Pulse,0));
    Equal(run.Look(184),new CueLook(Tint.Coral,Motion.None,0));
    Assert(run.Leave(true).Count==0);
    Equal(run.Look(190),default(CueLook));
});
Test("changing total moves only remaining-relative and zero points",()=>
{
    var spec=Spec(Mark("elapsed",When.Elapsed,30),Mark("remaining",When.Remaining,30),Mark("zero",When.Zero,0));
    var run180=new CueRun(spec,180);
    var due180=run180.Due(999).ToArray();
    var run240=new CueRun(spec,240);
    var due240=run240.Due(999).ToArray();
    Assert(due180.Select(x=>x.At).SequenceEqual([30d,150d,180d]));
    Assert(due240.Select(x=>x.At).SequenceEqual([30d,210d,240d]));
});
Test("out-of-range points are reported, never moved onto start or zero",()=>
{
    var spec=Spec(Mark("negative",When.Remaining,72),Mark("too-late",When.Elapsed,72),Mark("zero",When.Zero,0));
    var run=new CueRun(spec,60);
    Equal(Ids(run.Due(60)),"zero");
    var issues=CueRun.Warnings(spec,60,_=>1);
    Equal(issues.Length,2);
    Assert(issues.All(line=>line.Contains("不在本次时长内")));
});
Test("only vetted local aliases and content keys pass; paths and unknown clips do not",()=>
{
    foreach(var key in new[]{"","tone","start.wav","warning-30.wav","end.wav",new string('A',64)+".wav"})
        Assert(ReminderTimeline.SoundKey(key),key);
    foreach(var key in new string?[]{null,"", "C:/sample.wav","foo/clip.wav",@"..\end.wav",@"\\server\share\voice.wav","file:///c:/voice.wav","test.wav",new string('g',64)+".wav",new string('a',63)+".wav",new string('a',64)+".mp3"}.Where(x=>x!=""))
        Assert(!ReminderTimeline.SoundKey(key),key??"(null)");
});
Test("invalid settings reject duplicate IDs, invalid numbers and undefined enum",()=>
{
    var valid=Mark("point",When.Elapsed,30);
    Assert(Spec(valid).Valid());
    Assert(!Spec(valid,valid with{Seconds=12}).Valid());
    Assert(!Spec(valid with{When=(When)80}).Valid());
    Assert(!Spec(valid with{MotionSpan=new(Until.ForSeconds,double.NaN)}).Valid());
    Assert(!Spec(valid with{ColorSpan=new(Until.ForSeconds,.01)}).Valid());
    Assert(!Spec(valid with{Seconds=-1}).Valid());
});
Test("non-silent audio collisions are visible, silent effects and adjacent clips are not",()=>
{
    var specs=Spec(Mark("early",When.Elapsed,10),Mark("visual-only",When.Elapsed,11,""),Mark("later",When.Elapsed,12),Mark("touch",When.Elapsed,15));
    var warnings=CueRun.Warnings(specs,180,_=>3);
    Equal(warnings.Length,1);
    Assert(warnings[0].Contains("已过 10 秒")&&warnings[0].Contains("已过 12 秒")&&warnings[0].Contains("后一句优先"));
    var run=new CueRun(specs,180);
    Equal(CueRun.SoundFor(run.Due(12),180,12)?.Id??"","later");
});
Test("same-timestamp collisions describe the actual zero-last playback order",()=>
{
    var warning=Mark("early",When.Elapsed,180);
    var zero=Mark("zero",When.Zero,0,"end.wav");
    var a=CueRun.Warnings(Spec(zero,warning),180,_=>1);
    var b=CueRun.Warnings(Spec(warning,zero),180,_=>1);
    Assert(a.SequenceEqual(b),$"unreliable collision description from reversed input: [{string.Join(";",a)}] vs [{string.Join(";",b)}]");
    Assert(a.Length==1&&a[0].IndexOf(warning.Label(),StringComparison.Ordinal)<a[0].IndexOf(zero.Label(),StringComparison.Ordinal));
});
Test("sparse monotonic ticks drain in chronological order without fabricated events",()=>
{
    var rng=new Random(42);
    var points=Enumerable.Range(0,80).Select(i=>Mark(i.ToString(),When.Elapsed,rng.Next(1,180))).Reverse().ToArray();
    var want=points.OrderBy(x=>x.Seconds).Select(x=>x.Id).ToArray();
    var run=new CueRun(Spec(points),180);
    List<string> actual=[];
    int t=0;
    while(t<180)
    {
        t=Math.Min(180,t+rng.Next(1,28));
        actual.AddRange(run.Due(t).Select(x=>x.Point.Id));
        Assert(run.Due(t).Count==0);
    }
    Assert(actual.SequenceEqual(want));
});
Test("one monotonic clock freezes across pause and preserves deadline",()=>
{
    var clock=new SessionClock();
    clock.Start(Tick(0),180,30);
    Equal(clock.Frame(Tick(0)).Seconds,180);
    Assert(clock.Advance(Tick(149)) is null);
    Equal(clock.Advance(Tick(150))??throw new InvalidOperationException("missing warning"),TimerCue.Warning);
    clock.TogglePause(Tick(155));
    var paused=clock.Frame(Tick(155));
    Equal(paused.Seconds,25);
    Equal(paused.Phase,TimerPhase.Paused);
    Equal(clock.Frame(Tick(255)),paused);
    Assert(clock.Advance(Tick(255)) is null);
    clock.TogglePause(Tick(255));
    Equal(clock.Frame(Tick(255)).Seconds,25);
    Assert(clock.Advance(Tick(279.99)) is null);
    Equal(clock.Advance(Tick(280))??throw new InvalidOperationException("missing zero"),TimerCue.End);
    Assert(clock.Advance(Tick(290)) is null);
    Equal(clock.Frame(Tick(290)).Seconds,0);
    clock.Clear();
    Assert(!clock.Active&&!clock.Counting&&!clock.Expired);
});

Test("clock-derived elapsed time prevents paused cue delivery and resumes at frozen time",()=>
{
    var clock=new SessionClock();
    var run=new CueRun(ReminderTimeline.Default(),180);
    clock.Start(Tick(0),180,30);
    Equal(Ids(run.Due(clock.ElapsedSeconds(Tick(0)))),"start");
    clock.TogglePause(Tick(140));
    Equal(clock.ElapsedSeconds(Tick(340)),140d);
    Assert(run.Due(clock.ElapsedSeconds(Tick(340))).Count==0);
    Equal(run.Look(clock.ElapsedSeconds(Tick(340))),default(CueLook));
    clock.TogglePause(Tick(340));
    Equal(Ids(run.Due(clock.ElapsedSeconds(Tick(349)))),"");
    Equal(Ids(run.Due(clock.ElapsedSeconds(Tick(350)))),"warning");
    Assert(run.Due(clock.ElapsedSeconds(Tick(350))).Count==0);
    run.Leave(false);
    clock.Clear();
    Assert(run.Due(clock.ElapsedSeconds(Tick(701))).Count==0);
    var next=new CueRun(ReminderTimeline.Default(),180);
    clock.Start(Tick(701),180,30);
    Equal(Ids(next.Due(clock.ElapsedSeconds(Tick(701)))),"start");
    Equal(Ids(next.Due(clock.ElapsedSeconds(Tick(881)))),"warning,zero");
});

Test("factory profile ships 3 minutes, selected local sounds, and exits the sole owned slideshow",()=>
{
    var p=Preferences.FactoryDefaults();
    Equal(p.Seconds,180);Equal(p.Warning,30);Equal(p.Opacity,85);Equal(p.DisplayMode!,"all");
    Equal(p.HudCaption,"剩余时间");Assert(p.SoundEnabled&&p.ShowHourglass);
    Equal(p.OnZero,AtZeroBehavior.ExitSlideShow);
    Assert(p.Reminders.Points.Select(m=>m.Sound).SequenceEqual(["start.wav","warning-30.wav","end.wav"]));
});
Test("legacy profile keeps duration, mute, attendance-independent appearance and previous continue default",()=>
{
    var old=Preferences.Parse("""
    {"Seconds":40,"Warning":11,"SoundEnabled":false,"Opacity":62,"OnlyPlayback":true,
     "Monitor":"independent","ShowHourglass":false,"HudCaption":"旧配置"}
    """);
    Equal(old.Seconds,40);Equal(old.Warning,11);Equal(old.Opacity,62);Equal(old.Monitor,"independent");
    Equal(old.DisplayMode!,"playback");Equal(old.HudCaption,"旧配置");
    Assert(!old.SoundEnabled&&!old.ShowHourglass);
    Equal(old.OnZero,AtZeroBehavior.Continue);
    Equal(old.Reminders.Points.Single(m=>m.When==When.Remaining).Seconds,11);
});
Test("zero behavior and custom empty selection round-trip without duplicating timeline data",()=>
{
    var p=Preferences.FactoryDefaults() with {OnZero=AtZeroBehavior.Continue,DisplayMode="custom",
        SelectedDisplayIds=[],Timeline=new([])};
    var json=System.Text.Json.JsonSerializer.Serialize(p);
    Assert(!json.Contains("\"Reminders\""));
    Assert(json.Contains("\"OnZero\":\"Continue\""));
    var copy=Preferences.Parse(json);
    Equal(copy.DisplayMode!,"custom");Equal(copy.OnZero,AtZeroBehavior.Continue);
    Assert(copy.SelectedDisplayIds?.Length==0&&copy.Reminders.Points.Length==0);
    var defaults=Preferences.Parse(System.Text.Json.JsonSerializer.Serialize(Preferences.FactoryDefaults()));
    Equal(defaults.OnZero,AtZeroBehavior.ExitSlideShow);
    Equal(defaults.Reminders.Points.Length,3);
});

Console.WriteLine($"{pass} passed, {failures.Count} failed");
return failures.Count==0?0:1;
