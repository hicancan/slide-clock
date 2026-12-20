using Linen.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Diagnostics;
using Windows.Graphics;

namespace SlideClock;

/// Staged changes: Save is the only path into the live profile. Preview never touches PowerPoint.
internal sealed class TimelineEditor
{
    readonly Window window=new(){Title="提醒时间线"};
    readonly Grid page=new(),body=new(){ColumnSpacing=18,RowSpacing=14};
    readonly StackPanel details=new(){Spacing=10},marks=new(){Spacing=6};
    readonly WrapRow pointList=new(){Gap=6,RowGap=6};
    readonly TextBlock warning=Kit.Text("",Role.Caption,"warning",wrap:true);
    readonly TextBlock previewText=Kit.Text("",Role.Label);
    readonly TimelineSurface surface;
    readonly Button undo=new(){Content="撤销"},save=new(){Content="保存"},preview=new(){Content="预演"};
    readonly Func<bool> busy,soundOn;
    readonly Action<string> sample;
    readonly Action stopSound;
    readonly Action<ReminderTimeline> apply;
    readonly LocalSoundLibrary library;
    readonly Stack<ReminderTimeline> history=new();
    readonly DispatcherQueueTimer player;
    readonly SessionClock rehearsal=new();
    CueRun? rehearsalRun;
    readonly int total;
    ReminderTimeline draft;
    string? chosen;
    bool rendering,closed;
    public event Action? Closed;
    public void Activate()=>window.Activate();
    public void SetIcon(System.Drawing.Icon icon){try{window.AppWindow.SetIcon(Microsoft.UI.Win32Interop.GetIconIdFromIcon(icon.Handle));}catch{}}
    public void Close()=>window.Close();
    public TimelineEditor(ReminderTimeline initial,int seconds,LocalSoundLibrary sounds,
        Func<bool> busy,Func<bool> soundOn,Action<string> play,Action stop,Action<ReminderTimeline> apply,nint parent)
    {
        total=Math.Clamp(seconds,1,7200);draft=initial;library=sounds;this.busy=busy;this.soundOn=soundOn;sample=play;stopSound=stop;this.apply=apply;
        chosen=draft.Points.FirstOrDefault(x=>x.When==When.Remaining)?.Id??draft.Points.FirstOrDefault()?.Id;
        surface=new TimelineSurface(Select,AddAt,MoveTo,Resize);
        page.Background=Paint.Brush("paper");page.RowDefinitions.Add(new(){Height=GridLength.Auto});
        page.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});page.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var top=new Grid{ColumnSpacing=12,Padding=new(20,14,20,10)};
        top.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});top.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        top.Children.Add(Kit.Column(2,Kit.Text("倒计时",Role.Title),Kit.Text(total%60==0?$"{total/60} 分钟":ConsolePage.Format(total),Role.Label,"muted")));
        preview.Click+=(_,_)=>Preview();Grid.SetColumn(preview,1);top.Children.Add(preview);page.Children.Add(top);
        body.Padding=new(20,0,20,14);body.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});body.ColumnDefinitions.Add(new(){Width=new(0)});
        body.RowDefinitions.Add(new(){Height=GridLength.Auto});body.RowDefinitions.Add(new(){Height=GridLength.Auto});
        marks.Children.Add(surface.Root);marks.Children.Add(pointList);marks.Children.Add(warning);marks.Children.Add(previewText);
        body.Children.Add(marks);
        var inspector=new Border{Child=details,Padding=new Thickness(14),VerticalAlignment=VerticalAlignment.Top,CornerRadius=new(10),
            BorderBrush=Paint.Brush("line"),BorderThickness=new(1)};
        body.Children.Add(inspector);
        var scroll=new ScrollViewer{Content=body,HorizontalScrollMode=ScrollMode.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollMode=ScrollMode.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Grid.SetRow(scroll,1);page.Children.Add(scroll);
        var footer=new WrapRow{Gap=8,RowGap=5,Margin=new(20,8,20,12)};
        undo.Click+=(_,_)=>{if(history.TryPop(out var old)){draft=old;Refresh();}};
        var add=Btn("＋ 添加提醒点",()=>AddAt(total/2));var cancel=Btn("取消",()=>window.Close());
        Id(add,"AddReminder");Id(cancel,"CancelTimeline");Id(undo,"UndoTimeline");Id(preview,"RehearseTimeline");Id(pointList,"ReminderPoints");Id(previewText,"RehearsalCountdown");
        save.Click+=(_,_)=>{if(!draft.Valid())return;Stop();apply(draft);window.Close();};
        foreach(var el in new Button[]{undo,add,cancel,save})footer.Children.Add(el);
        Grid.SetRow(footer,2);page.Children.Add(footer);
        page.SizeChanged+=(_,_)=>{bool wide=page.ActualWidth>=750;body.ColumnSpacing=wide?18:0;
            body.ColumnDefinitions[1].Width=wide?new GridLength(260):new(0);Grid.SetColumn(inspector,wide?1:0);Grid.SetRow(inspector,wide?0:1);};
        player=DispatcherQueue.GetForCurrentThread().CreateTimer();player.Interval=TimeSpan.FromMilliseconds(80);player.Tick+=(_,_)=>PreviewFrame();
        window.Content=page;window.Closed+=(_,_)=>{closed=true;Stop();Closed?.Invoke();};
        int dpi=(int)NativeDpi(parent);var screen=System.Windows.Forms.Screen.FromHandle(parent).WorkingArea;
        int px(double d)=>(int)(d*Math.Max(1,dpi/96d));
        int w=Math.Min(px(965),screen.Width-px(16)),h=Math.Min(px(655),screen.Height-px(16));
        window.AppWindow.MoveAndResize(new RectInt32(screen.X+(screen.Width-w)/2,screen.Y+(screen.Height-h)/2,w,h));
        AutomationProperties.SetAutomationId(page,"ReminderTimeline");AutomationProperties.SetAutomationId(save,"SaveTimeline");
        Refresh();window.Activate();
    }
    [System.Runtime.InteropServices.DllImport("user32",EntryPoint="GetDpiForWindow")]static extern uint NativeDpi(nint hwnd);
    static void Id(FrameworkElement e,string value)=>AutomationProperties.SetAutomationId(e,value);
    static Button Btn(string text,Action a){var b=new Button{Content=text,MinWidth=0};b.Click+=(_,_)=>a();return b;}
    void Select(string key){if(draft.Points.Any(x=>x.Id==key)){chosen=key;Refresh();}}
    static string NextId()=>Guid.NewGuid().ToString("N");
    void AddAt(int elapsed)
    {
        if(draft.Points.Length>=96)return;
        var p=new Reminder(NextId(),When.Remaining,total-Math.Clamp(elapsed,0,total),Tint.Amber,SpanRule.Brief,Motion.None,SpanRule.Brief,"");
        chosen=p.Id;Edit(new([..draft.Points,p]));
    }
    void MoveTo(string id,int elapsed)
    {
        var p=draft.Points.FirstOrDefault(x=>x.Id==id);
        if(p==null||p.When is not (When.Elapsed or When.Remaining))return;
        chosen=id;Change(p,p with {Seconds=p.When==When.Elapsed?elapsed:total-elapsed});
    }
    void Resize(string id,bool color,double seconds)
    {
        var p=draft.Points.FirstOrDefault(x=>x.Id==id);if(p==null)return;
        var span=new SpanRule(Until.ForSeconds,Math.Clamp(Math.Round(seconds,1),.1,7200));chosen=id;
        Change(p,color?p with {ColorSpan=span}:p with {MotionSpan=span});
    }
    void Change(Reminder original,Reminder next)
    {
        if(rendering||original==next||!draft.Points.Contains(original))return;
        Edit(new(draft.Points.Select(x=>x.Id==original.Id?next:x).ToArray()));
    }
    void Edit(ReminderTimeline next){if(!next.Valid())return;Stop();history.Push(draft);draft=next;Refresh();}
    void Refresh()
    {
        rendering=true;
        try{
            var p=draft.Points.FirstOrDefault(x=>x.Id==chosen)??draft.Points.FirstOrDefault();chosen=p?.Id;
            surface.Bind(draft,total,chosen,library.Duration);
            undo.IsEnabled=history.Count>0;pointList.Children.Clear();details.Children.Clear();
            foreach(var item in draft.Points.OrderBy(x=>x.At(total)))
            {
                var b=Btn(item.Label(),()=>Select(item.Id));
                if(item.Id==chosen)b.BorderBrush=Paint.Brush("brand");
                AutomationProperties.SetName(b,(item.Id==chosen?"已选，":"")+item.Label());pointList.Children.Add(b);
            }
            var issues=CueRun.Warnings(draft,total,library.Duration);warning.Text=string.Join("；",issues.Distinct());
            warning.Visibility=issues.Length==0?Visibility.Collapsed:Visibility.Visible;
            if(p==null){details.Children.Add(Kit.Text("尚无提醒",Role.Heading));return;}
            details.Children.Add(Kit.Text(p.When switch{When.Start=>"开始提醒",When.Zero=>"到时提醒",When.Leave=>"退出提醒",_=>"提前提醒"},Role.Heading));
            var timing=Combo("提醒时间",new[]{"开始时","还剩","已过","时间到","退出放映"},(int)p.When,i=>{
                var at=Math.Clamp(p.At(total),0,total);if(!double.IsFinite(at))at=total;
                var when=(When)i;Change(p,p with {When=when,Seconds=when==When.Remaining?(int)(total-at):when==When.Elapsed?(int)at:0});
            });
            Id(timing,"ReminderTime");details.Children.Add(timing);
            if(p.When is When.Remaining or When.Elapsed){var n=Num("秒",p.Seconds,0,7200,1,n=>Change(p,p with {Seconds=(int)n}));Id(n,"ReminderSecond");details.Children.Add(n);}
            if(p.When!=When.Leave)
            {
                details.Children.Add(Combo("颜色",new[]{"不更改","薄荷绿","琥珀色","珊瑚红"},(int)p.Color,i=>Change(p,p with {Color=(Tint)i})));
                if(p.Color!=Tint.None)Span(p,true);
                details.Children.Add(Combo("动效",new[]{"无","缓缓明暗","轻闪两次"},(int)p.Motion,i=>Change(p,p with {Motion=(Motion)i})));
                if(p.Motion!=Motion.None)Span(p,false);
            }
            details.Children.Add(Kit.Text("声音",Role.Label));
            var audio=Btn(library.Label(p.Sound),async ()=>{
                if(closed||busy())return;
                try{
                    var key=await library.Choose(page.XamlRoot,WinRT.Interop.WindowNative.GetWindowHandle(window),p.Sound,busy,sample,stopSound,soundOn);
                    if(!closed&&key!=null&&draft.Points.Contains(p))Change(p,p with {Sound=key});
                }catch(Exception) {if(!closed){warning.Text="声音窗口未打开，请重试。";warning.Visibility=Visibility.Visible;}}
                if(!closed)details.Children.OfType<Button>().FirstOrDefault(x=>AutomationProperties.GetAutomationId(x)=="PickSound")?.Focus(FocusState.Programmatic);
            });Id(audio,"PickSound");AutomationProperties.SetName(audio,"选择声音，"+library.Label(p.Sound));
            details.Children.Add(audio);
            if(p.Sound!=""){var listen=Btn("试听",()=>{if(!busy()&&soundOn()){Stop();sample(p.Sound);}});listen.IsEnabled=soundOn();if(!listen.IsEnabled)ToolTipService.SetToolTip(listen,"本机声音已关闭");details.Children.Add(listen);}
            details.Children.Add(Btn("删除提醒",()=>Edit(new(draft.Points.Where(x=>x.Id!=p.Id).ToArray()))));
        }finally{rendering=false;}
    }
    void Span(Reminder p,bool color)
    {
        var val=color?p.ColorSpan:p.MotionSpan;
        void Set(SpanRule v)=>Change(p,color?p with {ColorSpan=v}:p with {MotionSpan=v});
        details.Children.Add(Combo(color?"颜色保持":"动效持续",new[]{"指定秒数","直到归零","直到退出放映"},(int)val.Until,i=>Set(val with{Until=(Until)i})));
        if(val.Until==Until.ForSeconds)details.Children.Add(Num("持续秒数",val.Seconds,.1,7200,.1,s=>Set(val with{Seconds=s})));
    }
    static ComboBox Combo(string label,string[] strings,int index,Action<int> changed)
    {
        var c=new ComboBox{Header=label,ItemsSource=strings,SelectedIndex=index,MinWidth=0,HorizontalAlignment=HorizontalAlignment.Stretch};
        c.SelectionChanged+=(_,_)=>{if(c.SelectedIndex>=0&&c.SelectedIndex!=index)changed(c.SelectedIndex);};return c;
    }
    static NumberBox Num(string label,double v,double min,double max,double step,Action<double> updated)
    {
        var n=new NumberBox{Header=label,Minimum=min,Maximum=max,Value=v,SmallChange=step,SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact};
        n.ValueChanged+=(_,a)=>{if(double.IsFinite(a.NewValue)){double k=Math.Clamp(Math.Round(a.NewValue/step)*step,min,max);if(Math.Abs(k-v)>.0001)updated(k);}};return n;
    }
    void Preview()
    {
        if(rehearsalRun!=null){Stop();return;}
        if(busy())return;
        stopSound();rehearsal.Start(Stopwatch.GetTimestamp(),total,0);rehearsalRun=new CueRun(draft,total);
        preview.Content="停止预演";player.Start();PreviewFrame();
    }
    public void Stop()
    {
        player.Stop();rehearsalRun=null;rehearsal.Clear();preview.Content="预演";previewText.Text="";
        stopSound();
    }
    void PreviewFrame()
    {
        if(busy()){Stop();return;}
        var run=rehearsalRun;if(run==null)return;
        long now=Stopwatch.GetTimestamp();var f=rehearsal.Frame(now);
        double t=rehearsal.ElapsedSeconds(now);
        var due=run.Due(t);var audio=CueRun.SoundFor(due,total,t);if(audio!=null)sample(audio.Sound);
        var v=run.Look(t);previewText.Text=$"预演   {ConsolePage.Format(f.Seconds)}";
        previewText.Opacity=v.Motion==Motion.None?1:.66+.34*(.5+.5*Math.Cos(v.Phase*Math.PI*(v.Motion==Motion.DoublePulse?4:2)));
        previewText.Foreground=Paint.Brush(v.Color switch{Tint.Amber=>"warning",Tint.Coral=>"danger",Tint.Mint=>"brand",_=>"ink"});
        if(t>=total){player.Stop();rehearsalRun=null;rehearsal.Clear();preview.Content="预演";}
    }
}
