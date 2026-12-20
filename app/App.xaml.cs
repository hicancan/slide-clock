using System.Runtime.InteropServices;
using System.Text.Json;
using Linen.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Forms = System.Windows.Forms;

namespace SlideClock;

public partial class App : Application
{
    [DllImport("user32")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32")] static extern bool IsIconic(nint window);
    [DllImport("user32")] static extern bool ShowWindow(nint window,int mode);
    Window? main;
    ConsolePage? console;
    readonly DisplayHuds huds=new();
    Forms.NotifyIcon tray=null!;
    Forms.ToolStripMenuItem listenItem=null!,endItem=null!,pauseItem=null!;
    DispatcherQueue ui=null!;
    DispatcherQueueTimer timer=null!;
    Mutex? mutex;
    EventWaitHandle? activate;
    RegisteredWaitHandle? handleWait;
    System.Drawing.Icon? brandIcon;
    readonly ShowWatch watch=new();
    bool quitting;
    LogicalDisplay[] displays=[];
    long displaysAt,watchAt,saveAt;
    CueAudio? audio;
    TimelineEditor? editor;
    LocalSoundLibrary? library;
    long nextSoundOwner,liveOwner,liveGeneration,sampleOwner;
    readonly bool diagnosticAudioDryRun,diagnosticCueTest,diagnosticEditorTest,diagnosticShowTest;
    readonly bool diagnosticUseSettings;
    string? diagnostics;
    readonly object diagnosticsGate=new();
    Preferences settings=Preferences.FactoryDefaults();
    internal static DisplayPlacement DisplayModeOf(Preferences p)=>Mode(p.DisplayMode,p.OnlyPlayback);
    internal static DisplayPlacement Mode(string? key,bool legacy=false)=>key switch
    {
        "custom"=>DisplayPlacement.Custom,"playback"=>DisplayPlacement.Playback,"all"=>DisplayPlacement.All,
        _=>legacy?DisplayPlacement.Playback:DisplayPlacement.All
    };
    internal static string ModeKey(DisplayPlacement mode)=>mode switch
    {
        DisplayPlacement.Custom=>"custom",DisplayPlacement.Playback=>"playback",_=>"all"
    };
    readonly string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SlideClock");
    string Config=>Path.Combine(profile,"settings.json");

    public App()
    {
        var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"--diagnostic-log");
        if(i>=0&&i+1<args.Length)diagnostics=args[i+1];
        int sandbox=Array.IndexOf(args,"--diagnostic-profile");
        bool isolated=diagnostics!=null&&sandbox>=0&&sandbox+1<args.Length&&Path.IsPathFullyQualified(args[sandbox+1]);
        if(isolated)profile=Path.GetFullPath(args[sandbox+1]);
        diagnosticUseSettings=isolated||args.Contains("--diagnostic-use-settings");
        diagnosticAudioDryRun=diagnostics!=null&&args.Contains("--diagnostic-audio-dry-run");
        diagnosticCueTest=isolated&&args.Contains("--diagnostic-cue-test");
        diagnosticEditorTest=isolated&&diagnosticAudioDryRun&&args.Contains("--diagnostic-editor-test");
        diagnosticShowTest=isolated&&diagnosticAudioDryRun&&args.Contains("--diagnostic-show-test");
        UnhandledException+=(_,e)=>Diag(e.Exception.ToString());
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>Diag(e.ExceptionObject.ToString()??"");
        InitializeComponent();
    }
    void Diag(string line)
    {
        if(diagnostics==null)return;
        lock(diagnosticsGate)
            try{File.AppendAllText(diagnostics,DateTimeOffset.Now.ToString("O")+" "+line+Environment.NewLine);}catch{}
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        string instance=diagnosticCueTest||diagnosticEditorTest||diagnosticShowTest?".check."+Environment.ProcessId:"";
        mutex=new Mutex(true,"Local\\SlideClock.UserSession.1"+instance,out bool first);
        if(!first)
        {
            try{using var e=EventWaitHandle.OpenExisting("Local\\SlideClock.Show.1");e.Set();}catch{}
            Environment.Exit(0);return;
        }
        ui=DispatcherQueue.GetForCurrentThread();
        activate=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\SlideClock.Show.1"+instance);
        handleWait=ThreadPool.RegisterWaitForSingleObject(activate,(_,_)=>ui.TryEnqueue(()=>ShowSettings("second launch")),null,Timeout.Infinite,false);
        Resources.MergedDictionaries.Add(LinenTheme.Build());
        settings=Load();
        if(settings.SoundEnabled)PrepareAudio();
        ApplyRunProfile();
        watch.Trace=Diag;
        watch.Cue=PlayCue;
        watch.CueCancelled=id=>{if(liveGeneration==id)audio?.Cancel(liveOwner);};
        watch.Opened=()=>{editor?.Stop();StopSample();if(liveOwner!=0)audio?.Cancel(liveOwner);
            liveOwner=++nextSoundOwner;liveGeneration=watch.SoundGeneration;};
        try{
            using var icon=typeof(App).Assembly.GetManifestResourceStream("SlideClock.Brand.Icon");
            if(icon!=null){using var loaded=new System.Drawing.Icon(icon,32,32);brandIcon=(System.Drawing.Icon)loaded.Clone();}
        }catch(Exception ex){Diag("brand icon unavailable: "+ex.Message);}
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开设置",null,(_,_)=>ui.TryEnqueue(()=>ShowSettings("tray menu")));
        listenItem=new Forms.ToolStripMenuItem("暂停自动监听",null,(_,_)=>ui.TryEnqueue(ToggleListening));
        endItem=new Forms.ToolStripMenuItem("结束本次计时",null,(_,_)=>ui.TryEnqueue(EndTimer));
        pauseItem=new Forms.ToolStripMenuItem("暂停计时",null,(_,_)=>ui.TryEnqueue(ToggleTimerPause));
        menu.Items.Add(listenItem);menu.Items.Add(pauseItem);menu.Items.Add(endItem);menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出",null,(_,_)=>ui.TryEnqueue(Quit));
        menu.Opening+=(_,_)=>{listenItem.Text=watch.Listening?"暂停自动监听":"恢复自动监听";pauseItem.Text=watch.TimerPaused?"继续计时":"暂停计时";pauseItem.Visible=watch.Counting;endItem.Visible=watch.Busy;Diag("tray menu opened");};
        tray=new Forms.NotifyIcon{Icon=brandIcon??System.Drawing.SystemIcons.Application,Text="SlideClock",Visible=true,ContextMenuStrip=menu};
        tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)ui.TryEnqueue(()=>ShowSettings("tray single left click"));};
        timer=ui.CreateTimer();
        timer.Interval=TimeSpan.FromMilliseconds(180);
        timer.Tick+=(_,_)=>Pulse();
        timer.Start();
        Diag("tray-ready");
        if(diagnosticCueTest){watch.SetListening(false);StartManual();}
        else if(diagnosticEditorTest){watch.SetListening(false);ShowSettings("isolated editor check");}
        else if(diagnosticShowTest)ShowSettings("isolated slideshow check");
    }

    void ShowSettings(string source)
    {
        if(quitting)return;
        if(main==null)
        {
            main=new Window{Title="SlideClock"};
            console=new ConsolePage(settings,ChangeSettings,StartManual,EndTimer,ToggleTimerPause,ToggleListening,Quit,IdentifyDisplay,OpenTimeline);
            main.Content=console.Root;
            if(brandIcon!=null)try{main.AppWindow.SetIcon(Microsoft.UI.Win32Interop.GetIconIdFromIcon(brandIcon.Handle));}catch{}
            main.AppWindow.Closing+=(_,e)=>{if(!quitting){e.Cancel=true;main.AppWindow.Hide();FlushPreferences();Diag("settings hidden");}};
            var screen=Forms.Screen.FromPoint(Forms.Cursor.Position);
            var work=screen.WorkingArea;
            main.AppWindow.Move(new PointInt32(work.X+work.Width/4,work.Y+work.Height/4));
            nint h=WinRT.Interop.WindowNative.GetWindowHandle(main);
            var scales=GetDpiForWindow(h)/96d;if(scales<1)scales=1;
            int px(double d)=>(int)Math.Round(d*scales);
            var w=Math.Min(px(784),Math.Max(1,work.Width-px(24)));
            var hPx=Math.Min(px(620),Math.Max(1,work.Height-px(24)));
            main.AppWindow.MoveAndResize(new RectInt32(work.X+(work.Width-w)/2,work.Y+(work.Height-hPx)/2,w,hPx));
            console.Root.ActualThemeChanged+=(_,_)=>{Paint.Turn(console.Root.ActualTheme==ElementTheme.Dark);console.RefreshTheme();};
        }
        var hwnd=WinRT.Interop.WindowNative.GetWindowHandle(main);
        main.AppWindow.Show();
        if(IsIconic(hwnd))ShowWindow(hwnd,9);
        main.Activate();
        displaysAt=0;Draw();
        Diag("settings shown: "+source);
    }
    Preferences Load()
    {
        if(diagnostics!=null&&!diagnosticUseSettings)return Preferences.FactoryDefaults();
        try{return Preferences.Parse(File.ReadAllText(Config));}
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){return Preferences.FactoryDefaults();}
        catch(Exception e){Diag("settings could not be read: "+e.GetType().Name);return new();}
    }
    void ChangeSettings(Preferences p)
    {
        if(p==settings)return;
        if(settings.SoundEnabled&&!p.SoundEnabled){StopSample();audio?.Cancel(liveOwner);liveOwner=++nextSoundOwner;}
        settings=p;ApplyRunProfile();
        if(p.SoundEnabled)PrepareAudio();
        if(diagnostics==null||diagnosticEditorTest||diagnosticShowTest)
            saveAt=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/3;
        Draw();
    }
    void ApplyRunProfile()
    {
        watch.Seconds=settings.Seconds;watch.OnZero=settings.OnZero;watch.Timeline=settings.Reminders;
    }
    void FlushPreferences()
    {
        if(saveAt==0||(diagnostics!=null&&!diagnosticEditorTest&&!diagnosticShowTest))return;
        saveAt=0;
        var temporary=Config+".pending";
        try{Directory.CreateDirectory(profile);File.WriteAllText(temporary,JsonSerializer.Serialize(settings));File.Move(temporary,Config,true);}
        catch(Exception ex){Diag("settings save failed: "+ex.Message);}
    }
    void PrepareAudio()=>audio??=new(profile,Diag,diagnosticAudioDryRun);
    void OpenTimeline()
    {
        if(watch.Busy||main==null)return;
        if(editor!=null){editor.Activate();return;}
        editor=new TimelineEditor(settings.Reminders,settings.Seconds,library??=new(profile),
            ()=>watch.Busy,()=>settings.SoundEnabled,Sample,StopSample,profile=>console?.CommitTimeline(profile),WinRT.Interop.WindowNative.GetWindowHandle(main));
        if(brandIcon!=null)editor.SetIcon(brandIcon);
        editor.Closed+=()=>editor=null;
    }
    void StopSample(){if(sampleOwner>0){audio?.Cancel(sampleOwner);sampleOwner=0;}}
    void Sample(string key)
    {
        if(watch.Busy||!settings.SoundEnabled||key.Length==0)return;
        StopSample();PrepareAudio();sampleOwner=++nextSoundOwner;
        _=audio?.Enqueue(key==CueAudio.EndFile?TimerCue.End:TimerCue.Warning,key,sampleOwner);
    }
    void PlayCue(Reminder p,TimerCue cue,long session)
    {
        if(!settings.SoundEnabled){Diag("sound muted "+cue);return;}
        if(liveGeneration!=session){liveGeneration=session;liveOwner=++nextSoundOwner;}
        audio?.Enqueue(cue,p.Sound,liveOwner);
    }
    void Pulse()
    {
        try
        {
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(now>=watchAt||watch.Counting&&!watch.TimerPaused&&watch.Remaining==0){watchAt=now+System.Diagnostics.Stopwatch.Frequency/6;watch.Tick();}
            if(saveAt!=0&&now>=saveAt)FlushPreferences();
            bool animate=watch.Busy&&!watch.TimerPaused&&(settings.ShowHourglass||watch.Look(now).Motion!=Motion.None);
            var interval=TimeSpan.FromMilliseconds(animate?80:180);
            if(timer.Interval!=interval)timer.Interval=interval;
            Draw();
        }
        catch(Exception e){Diag(e.ToString());watch.Cancel("计时中断，未关闭任何窗口");huds.Dispose();}
    }
    void ToggleTimerPause(){watch.ToggleTimerPause();Draw();}
    void StartManual(){if(watch.Busy)return;watch.StartManual();Draw();}
    void EndTimer(){watch.Cancel(explicitExit:true);Draw();}
    void ToggleListening(){watch.SetListening(!watch.Listening);Draw();}
    void Quit()
    {
        if(quitting)return;
        quitting=true;editor?.Close();StopSample();timer.Stop();FlushPreferences();watch.Dispose();huds.Dispose();
        audio?.Dispose();
        tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Dispose();brandIcon?.Dispose();
        handleWait?.Unregister(null);activate?.Dispose();mutex?.ReleaseMutex();mutex?.Dispose();
        main?.Close();Diag("exit requested");Exit();
    }
    bool CanIdentify=>!watch.Busy&&watch.Link is not (ShowWatch.Connection.ExistingShow or ShowWatch.Connection.Multiple);
    void IdentifyDisplay(LogicalDisplay display)
    {
        if(!CanIdentify)return;
        // A display may have been unplugged between painting the button and clicking it.
        displays=NativeDisplays.Read();
        console?.UpdateMonitors(displays,settings.Monitor);
        if(!displays.Contains(display))return;
        try{huds.Identify(display);Diag("identified display "+display.Number);}
        catch(Exception e){Diag("identify unavailable: "+e.Message);}
    }
    void Draw()
    {
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        var frame=watch.Frame(now);
        var look=watch.Look(now);
        int remaining=watch.Busy?frame.Seconds:0;
        if(watch.Busy || huds.IsIdentifying || (console!=null && now>=displaysAt))
        {
            displaysAt=now+System.Diagnostics.Stopwatch.Frequency;
            displays=NativeDisplays.Read();
            console?.UpdateMonitors(displays,settings.Monitor);
        }
        huds.CheckIdentification(displays,CanIdentify);
        DisplayBounds? playback=null;
        if(watch.Busy&&!watch.Manual&&PassiveHud.MonitorOf(watch.Window) is { } rect)
        {
            var actual=new DisplayBounds(rect.X,rect.Y,rect.Width,rect.Height);
            if(displays.Any(d=>d.Bounds==actual))playback=actual;
        }
        console?.Render(watch,remaining,CanIdentify,playback);
        string tip="SlideClock · "+(watch.Counting?(watch.TimerPaused?"已暂停 ":"")+ConsolePage.Format(remaining):watch.Ring?"时间到":ConsolePage.ConnectionName(watch.Link));
        if(tray.Text!=tip)tray.Text=tip;
        if(!watch.Busy){huds.ClearPlayback();return;}
        huds.Frame(displays,playback,watch.Manual,settings.Monitor,DisplayModeOf(settings),settings.SelectedDisplayIds??[],
            CountdownHud.Caption(frame,settings.HudCaption),ConsolePage.Format(remaining),settings.Opacity,look.Color==Tint.Amber,CountdownHud.Leading(frame,settings.ShowHourglass,look));
    }
}
