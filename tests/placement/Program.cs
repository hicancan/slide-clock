using SlideClock;
using System.Runtime.InteropServices;

var left=new DisplayBounds(-2800,0,2800,1840);
var main=new DisplayBounds(0,0,2560,1600);
var afterSwap=new DisplayBounds(2560,-110,1920,1080);
var invalid=new DisplayBounds(1,1,0,0);

void Check(string name,DisplayBounds[] desktop,DisplayBounds? focus,bool only,params DisplayBounds[] expected)
{
    if(!HudTargets.ForFrame(desktop,focus,only).SequenceEqual(expected))
        throw new Exception(name);
    Console.WriteLine("PASS "+name);
}

Check("one shared frame visits primary and negative-X display",[main,left],left,false,main,left);
Check("all displays still visited when the slideshow moves to primary",[main,left],main,false,main,left);
Check("duplicate mirror areas produce one window each",[main,left,left,main],main,false,main,left);
Check("playback-only mode routes to the actual show display",[main,left],left,true,left);
Check("manual mode uses configured single display",[main,left],main,true,main);
Check("disconnect stale monitor: keep only current active areas",[main],main,false,main);
Check("removed playback display stops displaying stale frames",[main],left,false);
Check("reconnected display has the new desktop geometry",[afterSwap,main],afterSwap,false,afterSwap,main);
Check("ambiguous show or unknown focus has no overlay",[main,left],null,false);
Check("bad or zero-sized native display rectangles are ignored",[main,invalid],main,false,main);
Check("no monitors returns no overlays",[],main,true);

var desktops=HudTargets.Identify([new(left,"mirror",false),new(main,"main",true),new(left,"aux",false),new(main,"duplicate main",false)]);
if(desktops.Length!=2 || desktops[0]!=new LogicalDisplay(1,main,"main",true) || desktops[1]!=new LogicalDisplay(2,left,"aux",false))
    throw new Exception("identify labels must match distinct logical desktops");
Console.WriteLine("PASS display identification numbers unique logical desktops without persisting their numbers");
var keyed=HudTargets.Identify([new(left,"second",false,"device-path-b"),new(main,"first",true,"device-path-a")]);
var chosenIds=new[]{"device-path-b"};
if(!HudTargets.ForMode(keyed,main,DisplayPlacement.Custom,chosenIds).SequenceEqual([left])
    || HudTargets.ForMode(keyed,main,DisplayPlacement.Custom,[]).Length!=0
    || HudTargets.ForMode(keyed.Where(d=>d.Bounds==main).ToArray(),main,DisplayPlacement.Custom,chosenIds).Length!=0
    || !HudTargets.ForMode(keyed,main,DisplayPlacement.Playback,chosenIds).SequenceEqual([main])
    || HudTargets.ForMode(keyed,null,DisplayPlacement.Playback,chosenIds).Length!=0
    || HudTargets.ForMode(keyed,main,DisplayPlacement.All,chosenIds).Length!=2)
    throw new Exception("three modes crossed roles or fell back to an unselected display");
var rearranged=HudTargets.Identify([new(afterSwap,"new device name",false,"device-path-b"),new(main,"first",true,"device-path-a")]);
if(!HudTargets.ForMode(rearranged,main,DisplayPlacement.Custom,chosenIds).SequenceEqual([afterSwap]))
    throw new Exception("selection should follow verified identity, not changing position or GDI view name");
var uncertain=HudTargets.Identify([new(main,"first",true,"duplicate"),new(left,"second",false,"duplicate")]);
if(uncertain.Any(x=>x.StableId.Length>0))throw new Exception("ambiguous identity must fail closed");
Console.WriteLine("PASS three display modes; empty/unplugged custom selection and unknown playback never fall back");
var singleKey=DisplayIdentity.Key(["audience display path"]);
var cloneKey=DisplayIdentity.Key(["audience display path","new visible target path"]);
var otherKey=DisplayIdentity.Key(["presenter display path"]);
var beforeClone=HudTargets.Identify([new(main,"gdi1",true,otherKey,[new("output-1","Built-in Display")]),new(left,"gdi2",false,singleKey,[new("output-2","DELL U2723QE")])]);
var afterClone=HudTargets.Identify([new(main,"gdi1",true,otherKey,[new("output-1","Built-in Display")]),new(left,"gdi2",false,cloneKey,[new("output-2","DELL U2723QE"),new("output-3","Projector")])]);
if(afterClone.Length!=2||afterClone[1].PhysicalOutputs!=2||afterClone[1].Number!=beforeClone[1].Number||
   afterClone[1].DisplayNames!="复制到 2 台显示器 · DELL U2723QE、Projector" || beforeClone[0].DisplayNames!="Built-in Display" ||
   !HudTargets.ForMode(afterClone,main,DisplayPlacement.Custom,[otherKey,singleKey]).SequenceEqual([main]) ||
   !HudTargets.ForMode(afterClone,main,DisplayPlacement.Custom,[cloneKey]).SequenceEqual([left]))
    throw new Exception("a newly added physical output must not inherit old consent; explicitly chosen clone gets one window");
Console.WriteLine("PASS clone group is one logical selection, expansion blocks stale selection, unaffected output stays visible");
if(DisplayNames.Clean("  ACME\n  A\u202E1 ")!="ACME A1" || DisplayNames.Clean(new string('x',50)).Length!=32 ||
   DisplayNames.Describe([new("a","ACME"),new("b","acme"),new("c","")])!="复制到 3 台显示器 · ACME ×2、部分设备名称不可用" ||
   DisplayNames.Describe([new("a",""),new("b","")])!="复制到 2 台显示器 · 设备名称不可用")throw new Exception("physical display names mislabeled or unsanitized");
Console.WriteLine("PASS monitor names sanitize control/format, cap length, group duplicates and report unknown labels");


var fanout=new HudFanout<FakeHud>();
var created=new List<FakeHud>();
FakeHud Create(){var hud=new FakeHud();created.Add(hud);return hud;}
void Render(FakeHud hud,DisplayBounds b,HudFrame f){hud.Bounds=b;hud.Frame=f;hud.Draws++;}
var initial=new HudFrame("放映剩余","02:31",85,false);
var next=new HudFrame("放映剩余","02:30",85,false);
fanout.Paint(HudTargets.ForFrame([main,left,left],left,false),initial,Create,Render);
if(created.Count!=2 || created.Any(h=>h.Frame!=initial||h.Draws!=1))throw new Exception("all displays must receive exactly one shared frame");
fanout.Paint(HudTargets.ForFrame([main,left],main,false),next,Create,Render);
if(created.Count!=2 || created.Any(h=>h.Frame!=next||h.Draws!=2))throw new Exception("screen switch must reuse both windows with the same new frame");
Console.WriteLine("PASS two windows receive one common immutable time frame; switching show monitor does not recreate either");
fanout.Paint(HudTargets.ForFrame([main,left],left,true),next,Create,Render);
if(!created[0].Disposed||created[1].Disposed||created[1].Draws!=3)throw new Exception("switching to one screen must dispose only outgoing windows");
fanout.Paint(HudTargets.ForFrame([main,afterSwap],afterSwap,false),next,Create,Render);
if(!created[1].Disposed||created.Count!=4||created[2].Bounds!=main||created[3].Bounds!=afterSwap||created[3].Frame!=next)
    throw new Exception("topology changes replace stale windows without resetting time");
fanout.Clear();
if(created.Any(x=>!x.Disposed))throw new Exception("ending must clean up all windows");
Console.WriteLine("PASS switching mode, changing topology and ending dispose exactly the required output windows");

long At(int s)=>System.Diagnostics.Stopwatch.Frequency*(100L+s);
var clock=new SessionClock();
clock.Start(At(0),180,30);
if(clock.Frame(At(0))!=new CountdownFrame(180,0,0,TimerPhase.Counting))throw new Exception("session didn't start with all sand above");
if(clock.Advance(At(149))!=null||clock.Advance(At(150))!=TimerCue.Warning||clock.Advance(At(151))!=null)
    throw new Exception("warning not once at the requested threshold");
clock.TogglePause(At(155));
var frozen=clock.Frame(At(155));
if(frozen.Seconds!=25||frozen.Phase!=TimerPhase.Paused||frozen!=clock.Frame(At(255))||clock.Advance(At(255))!=null)
    throw new Exception("paused clock or sand advanced");
clock.TogglePause(At(255));
if(clock.Frame(At(255)).Seconds!=25||clock.Advance(At(279))!=null||clock.Advance(At(280))!=TimerCue.End||clock.Advance(At(281))!=null)
    throw new Exception("resume changed deadline or repeated expiry");
var zero=clock.Frame(At(280));
if(zero.Seconds!=0||zero.Progress!=1||zero.Phase!=TimerPhase.Expired)throw new Exception("zero state must have all sand below");
clock.Clear();clock.Start(At(290),180,30);
if(clock.Advance(At(440))!=TimerCue.Warning||clock.Advance(At(470))!=TimerCue.End)
    throw new Exception("a new session must have its own two cues");
clock.Clear();clock.Start(At(480),180,30);
if(clock.Advance(At(660))!=TimerCue.End||clock.Advance(At(661))!=null)
    throw new Exception("a missed warning must not be replayed after the deadline");
Console.WriteLine("PASS one session emits at most two cues, pause freezes phase/time, resume preserves deadline, expiry fills lower bulb");

for(int i=0;i<=100;i++)
{
    double p=i/100.0;
    if(Math.Abs(p-SandGeometry.UpperVolume(SandGeometry.UpperHeight(p)))>1e-9 ||
        Math.Abs(p-SandGeometry.LowerVolume(SandGeometry.LowerHeight(p)))>1e-9)
        throw new Exception("sand height does not preserve the tapered-bulb fraction");
}
Console.WriteLine("PASS proportional fill for all sampled taper fractions");
using(var warn=ReminderTone.Build(TimerCue.Warning))
using(var end=ReminderTone.Build(TimerCue.End))
{
    if(warn.Length==end.Length||warn.Length>16000||end.Length>16000)throw new Exception("reminder sounds must be distinct and short");
    foreach(var sound in new[]{warn,end})
    {
        var reader=new BinaryReader(sound,System.Text.Encoding.ASCII,true);
        if(new string(reader.ReadChars(4))!="RIFF"||reader.ReadInt32()+8!=sound.Length||new string(reader.ReadChars(4))!="WAVE")
            throw new Exception("invalid WAV");
        sound.Position=44;
        while(sound.Position<sound.Length){if(Math.Abs((int)reader.ReadInt16())>4000)throw new Exception("peak above intended amplitude");}
    }
}
Console.WriteLine("PASS two distinct short PCM waveforms with bounded amplitude, no mixer changes");
using(var tone=ReminderTone.Build(TimerCue.Warning))
{
    byte[] wav=tone.ToArray();
    if(!CueAudio.IsValidWave(wav)||CueAudio.IsValidWave(wav.AsSpan(0,wav.Length-1))||
        CueAudio.IsValidWave(new byte[38]))throw new Exception("WAV preflight misclassified");
    wav[20]=3; // Unsupported compressed/float format, even when the tag and length look right.
    if(CueAudio.IsValidWave(wav))throw new Exception("non-PCM accepted");
}
int waveIndex=Array.IndexOf(args,"--wave");
if(waveIndex>=0)
{
    var verified=CueAudio.LoadWarning(args[waveIndex+1]);
    if(verified.Bytes is not { } loaded || !loaded.SequenceEqual(File.ReadAllBytes(args[waveIndex+1])))
        throw new Exception("the original clip must load into memory without modification");
    Console.WriteLine("PASS optional original WAV is valid 16-bit PCM and loaded byte for byte");
}
Console.WriteLine("PASS WAV preflight rejects truncation and non-PCM; no optional asset needed for built-in tones");
clock.Clear();clock.Start(At(700),31,30);clock.Clear();
if(clock.Advance(At(701))!=null||clock.Advance(At(731))!=null)
    throw new Exception("early release kept old reminder/expiry alive");
clock.Start(At(735),31,30);
if(clock.Frame(At(735)).Seconds!=31||clock.Advance(At(736))!=TimerCue.Warning||clock.Advance(At(766))!=TimerCue.End)
    throw new Exception("new generation didn't start from its own full duration");
var audioFolder=Directory.CreateTempSubdirectory("slideclock-cues-");
try
{
    using var fixture=ReminderTone.Build(TimerCue.Warning);
    File.WriteAllBytes(Path.Combine(audioFolder.FullName,CueAudio.StartFile),fixture.ToArray());
    var audioLog=new System.Collections.Concurrent.ConcurrentQueue<string>();
    using var output=new CueAudio(audioFolder.FullName,audioLog.Enqueue,true);
    await output.Enqueue(TimerCue.Start,30,10);
    output.Cancel(10);
    await output.Enqueue(TimerCue.Warning,30,10); // Stale continuation after early cancellation.
    await output.Enqueue(TimerCue.End,30,10);
    await output.Enqueue(TimerCue.Start,30,11);
    await output.Enqueue(TimerCue.Warning,30,10); // An older turn must not interrupt the next deck.
    await output.Enqueue(TimerCue.Warning,30,11);
    await output.Enqueue(TimerCue.End,30,11);
    var events=audioLog.Where(s=>s.StartsWith("sound dry-run ")).ToArray();
    if(!events.SequenceEqual(["sound dry-run Start voice","sound dry-run Start voice","sound dry-run Warning tone","sound dry-run End tone"]))
        throw new Exception("stale custom audio escaped its session or new generation was muted: "+string.Join("; ",events));
}
finally{audioFolder.Delete(true);}
Console.WriteLine("PASS cancel clears old deadline and drops stale queued cues; next generation starts with its own full time");

if(args.Contains("--native")&&OperatingSystem.IsWindows())
{
    var prior=TestNative.SetThreadDpiAwarenessContext(-4); // PMv2 as in the application's manifest.
    try
    {
        var windows=NativeDisplays.Read();
        if(windows.Length==0)throw new Exception("No active monitor in this interactive Windows session");
        if(windows.Select(x=>x.Bounds).Distinct().Count()!=windows.Length)throw new Exception("Real desktop repeated a monitor");
        foreach(var monitor in windows)
            Console.WriteLine($"LIVE {monitor.Number} {monitor.Device}, physicalKeyResolved={monitor.StableId.Length>0}, physicalOutputs={monitor.PhysicalOutputs}, name={monitor.DisplayNames}, {monitor.Bounds}");
        Console.WriteLine("PASS current Windows logical desktop via production enumeration; no windows opened");
    }
    finally{if(prior!=0)TestNative.SetThreadDpiAwarenessContext(prior);}
}

static class TestNative
{
    [DllImport("user32")] public static extern nint SetThreadDpiAwarenessContext(nint context);
}

sealed class FakeHud:IDisposable
{
    public bool Disposed;
    public int Draws;
    public DisplayBounds Bounds;
    public HudFrame Frame;
    public void Dispose()=>Disposed=true;
}
