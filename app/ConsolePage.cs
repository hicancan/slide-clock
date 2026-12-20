using Linen.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace SlideClock;

/// A control surface, not a second timer. The same fields and keyboard order survive every reflow.
internal sealed class ConsolePage
{
    public Grid Root {get;}=new();
    readonly Grid cards=new(){ColumnSpacing=14,RowSpacing=14};
    readonly Grid stageGrid=new(){ColumnSpacing=18,RowSpacing=10};
    readonly Grid footerGrid=new(){ColumnSpacing=12,RowSpacing=4};
    readonly Grid appearanceGrid=new(){ColumnSpacing=18,RowSpacing=8};
    readonly StackPanel clockGroup;
    readonly WrapRow footerActions;
    readonly Border rulesCard,displayCard,stage;
    readonly Border preview=new();
    readonly Border previewSurface;
    readonly FrameworkElement previewGlass;
    readonly TextBlock previewCaption;
    readonly ScrollViewer scroll;
    readonly TextBlock status,clock,clockLabel,context,footNote,actionLabel;
    readonly Microsoft.UI.Xaml.Shapes.Ellipse statusDot;
    readonly StackPanel monitorIdentity,customRows=new(),customPanel;
    readonly TextBlock pickedHint,liveScreen;
    readonly HashSet<string> selectedDisplays=new(StringComparer.OrdinalIgnoreCase);
    readonly List<Tap> customIdentify=[];
    readonly Dictionary<DisplayBounds,Border> liveRoles=new();
    DisplayPlacement placement;
    readonly DurationInput duration;
    readonly Dictionary<int,Button> presets=[];
    readonly SelectionGroup modes;
    readonly TextBlock timelineSummary;
    readonly Slider opacity;
    readonly TextBlock opacityValue;
    readonly FormField monitorField;
    readonly ComboBox monitor=new();
    readonly ToggleSwitch hardStop=new(),hourglass=new(),sound=new();
    readonly TextBox hudCaption=new();
    readonly Tap action;
    readonly Button toggleListener,pauseTimer;
    readonly WrapRow identifyButtons=new(){Gap=8,RowGap=6};
    readonly TextBlock identifyHint;
    LogicalDisplay[] screens=[];
    readonly Action<Preferences> change;
    readonly Action<LogicalDisplay> identifyDisplay;
    Preferences prefs;
    bool editingMonitor,busy,manual,restoring;
    bool wide,canIdentify=true;
    string readiness="";

    public ConsolePage(Preferences prefs,Action<Preferences> change,Action startManual,
        Action end,Action pauseCountdown,Action pause,Action quit,Action<LogicalDisplay> identify,Action openTimeline)
    {
        this.prefs=prefs;this.change=change;identifyDisplay=identify;
        placement=App.DisplayModeOf(prefs);selectedDisplays.UnionWith(prefs.SelectedDisplayIds??[]);
        Root.Background=Paint.Brush("paper");

        Root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        Root.RowDefinitions.Add(new(){Height=GridLength.Auto});

        status=Id(Kit.Text("",Role.Heading,"ink",bold:true,wrap:true),"Status");
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        statusDot=new(){Width=7,Height=7,Fill=Paint.Brush("brand"),VerticalAlignment=VerticalAlignment.Center};
        var signal=new Grid{ColumnSpacing=8};
        signal.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        signal.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        signal.Children.Add(statusDot);Grid.SetColumn(status,1);signal.Children.Add(status);
        context=Kit.Text("",Role.Label,"muted",wrap:true);
        toggleListener=Id(new Button{Content="暂停自动监听",Padding=new Thickness(10,4,10,4),MinHeight=30},"ToggleListener");
        toggleListener.Click+=(_,_)=>pause();
        var stateColumn=Kit.Column(5,signal,context,toggleListener);
        clock=Id(Kit.Text(Format(prefs.Seconds),Role.Title,"ink"),"Countdown");
        clock.FontSize=47;clock.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        Typography.SetNumeralAlignment(clock,FontNumeralAlignment.Tabular);
        clockLabel=Kit.Text("默认时长",Role.Caption,"muted");
        clockGroup=Kit.Column(1,clockLabel,clock);
        clockGroup.VerticalAlignment=VerticalAlignment.Center;
        stateColumn.VerticalAlignment=VerticalAlignment.Center;
        stageGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        stageGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        stageGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        stageGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        stageGrid.Children.Add(stateColumn);stageGrid.Children.Add(clockGroup);
        stage=Box(stageGrid,"surface");stage.Padding=new Thickness(16,12,16,12);

        duration=Id(new DurationInput(prefs.Seconds,Preferences.MinSeconds,Preferences.MaxSeconds,
            minuteUnit:"分",secondUnit:"秒",minuteName:"时长分钟",secondName:"时长秒数",
            invalidValueHint:"请输入 1 秒到 120 分钟的时长，秒数不能超过 59。"),"Duration");
        AutomationProperties.SetName(duration,"时长");
        Id(duration.MinuteField,"DurationMinutes");Id(duration.SecondField,"DurationSeconds");
        var presetRow=new WrapRow{Gap=6,RowGap=6};
        AutomationProperties.SetName(presetRow,"快速选择时长");
        foreach(int minutes in new[]{2,3,5,10})
        {
            var seconds=minutes*60;
            var preset=Id(new Button
            {
                Content=$"{minutes} 分钟",Padding=new Thickness(8,4,8,4),
                MinHeight=32,CornerRadius=new CornerRadius(Paint.Number("radius","control"))
            },"DurationPreset"+minutes);
            preset.Click+=(_,_)=>{duration.Seconds=seconds;Save();};
            presets.Add(seconds,preset);presetRow.Children.Add(preset);
        }
        MarkPreset();
        timelineSummary=Kit.Text(prefs.Reminders.Summary(prefs.Seconds),Role.Label,wrap:true);
        var editTimeline=Id(Kit.Button("编辑",()=>{if(duration.TryCommit())openTimeline();}),"OpenTimeline");
        AutomationProperties.SetName(editTimeline,"编辑提醒时间线");
        var timelineRow=new WrapRow{Gap=12,RowGap=4,Children={timelineSummary,editTimeline}};
        hardStop.Header="归零后";
        hardStop.OnContent="退出本次放映";
        hardStop.OffContent="继续放映";
        Id(hardStop,"AutoExit");
        hardStop.IsOn=prefs.OnZero==AtZeroBehavior.ExitSlideShow;
        AutomationProperties.SetHelpText(hardStop,"仅退出本次 PowerPoint 放映，不关闭文稿或程序。");
        sound.Header="本机声音";sound.OffContent="关闭";sound.OnContent="开启";sound.IsOn=prefs.SoundEnabled;
        Id(sound,"SoundEnabled");
        var restore=Id(Kit.Button("恢复默认",RestoreDefaults),"RestoreDefaults");
        var rulesHead=new Grid{ColumnSpacing=8};
        rulesHead.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        rulesHead.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var rulesTitle=Kit.Text("计时设置",Role.Heading);rulesTitle.VerticalAlignment=VerticalAlignment.Center;
        rulesHead.Children.Add(rulesTitle);Grid.SetColumn(restore,1);rulesHead.Children.Add(restore);
        rulesCard=Box(Kit.Column(10,rulesHead,Kit.Column(7,new FormField("时长",duration),presetRow),timelineRow,hardStop,sound));

        opacity=Id(new Slider{Width=156,Minimum=20,Maximum=100,Value=prefs.Opacity,
            StepFrequency=1,SmallChange=1,LargeChange=5,IsThumbToolTipEnabled=false,
            VerticalAlignment=VerticalAlignment.Center},"Opacity");
        AutomationProperties.SetName(opacity,"悬浮窗不透明度，百分比");
        opacityValue=Id(Kit.Text("",Role.Label,"muted"),"OpacityValue");
        Typography.SetNumeralAlignment(opacityValue,FontNumeralAlignment.Tabular);
        opacityValue.Width=43;opacityValue.TextAlignment=TextAlignment.Right;
        opacityValue.VerticalAlignment=VerticalAlignment.Center;
        var opacityEdit=new WrapRow{Gap=10,RowGap=4,Children={opacity,opacityValue}};
        preview.Width=156;preview.Height=65;preview.HorizontalAlignment=HorizontalAlignment.Left;
        preview.Padding=new Thickness(12,5,12,7);preview.CornerRadius=new CornerRadius(10);

        previewCaption=Kit.Text("",Role.Caption);
        previewCaption.TextTrimming=TextTrimming.CharacterEllipsis;previewCaption.MaxLines=1;
        var digits=Kit.Text("02:31",Role.Heading);digits.FontSize=25;digits.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
        Typography.SetNumeralAlignment(digits,FontNumeralAlignment.Tabular);
        previewCaption.TextAlignment=digits.TextAlignment=TextAlignment.Center;
        previewGlass=Kit.Icon("M4,1 L12,1 M4,15 L12,15 M5,2 L5,4 L8,8 L5,12 L5,14 M11,2 L11,4 L8,8 L11,12 L11,14",25,"ink",16,1.25,
            new SolidColorBrush(Windows.UI.Color.FromArgb(255,145,220,199)));
        var sample=new Grid{ColumnSpacing=6};
        sample.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        sample.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        sample.Children.Add(previewGlass);
        var sampleText=Kit.Column(1,previewCaption,digits);
        sampleText.VerticalAlignment=VerticalAlignment.Center;
        Grid.SetColumn(sampleText,1);sample.Children.Add(sampleText);preview.Child=sample;
        AutomationProperties.SetAccessibilityView(preview,AccessibilityView.Raw);
        previewSurface=new Border{Background=Paint.Brush("surface"),CornerRadius=new CornerRadius(12),Padding=new Thickness(9),
            Child=preview,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        monitor.MaxWidth=252;monitor.HorizontalAlignment=HorizontalAlignment.Stretch;Id(monitor,"ManualDisplay");
        modes=Id(Kit.Choice("显示位置",[new("all","所有画面"),new("playback","跟随放映"),new("custom","指定画面")],
            App.ModeKey(placement),choice=>{placement=App.Mode(choice);UpdatePlacement();Save();}),"DisplayMode");
        monitor.PlaceholderText="请选择画面";
        monitorField=new FormField("手动计时位置",monitor,"不影响 PowerPoint 放映屏的识别。");

        identifyHint=Kit.Text("点编号即可识别。",Role.Caption,"muted",wrap:true);
        monitorIdentity=Kit.Column(4,Kit.Text("识别画面",Role.Label),identifyButtons,identifyHint);
        pickedHint=Id(Kit.Text("",Role.Caption,"muted",wrap:true),"SelectedDisplaysHint");
        AutomationProperties.SetLiveSetting(pickedHint,AutomationLiveSetting.Polite);
        liveScreen=Kit.Text("",Role.Caption,"muted",wrap:true);liveScreen.Visibility=Visibility.Collapsed;
        customRows.Spacing=4;customPanel=Kit.Column(5,customRows,pickedHint);

        displayCard=Box(Kit.Column(8,Kit.Text("悬浮显示",Role.Heading),
            Kit.Text("显示位置",Role.Label),modes,monitorField,customPanel,
            Kit.Text("背景不透明度",Role.Label),opacityEdit,monitorIdentity,liveScreen));

        hourglass.Header="样式";hourglass.OnContent="数字＋动态沙漏";hourglass.OffContent="数字";
        hourglass.IsOn=prefs.ShowHourglass;Id(hourglass,"ShowHourglass");
        hudCaption.Text=prefs.HudCaption;hudCaption.MaxLength=Preferences.CaptionLimit;
        hudCaption.PlaceholderText="可留空";hudCaption.MaxWidth=272;hudCaption.HorizontalAlignment=HorizontalAlignment.Left;
        Id(hudCaption,"HudCaption");
        var appearanceControls=Kit.Column(9,hourglass,new FormField("角标文字",hudCaption));
        appearanceGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        appearanceGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        appearanceGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        appearanceGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        appearanceGrid.Children.Add(appearanceControls);appearanceGrid.Children.Add(previewSurface);
        appearanceGrid.Visibility=Visibility.Collapsed;
        var reveal=Id(Kit.Disclosure("外观设置",false,expanded=>appearanceGrid.Visibility=expanded?Visibility.Visible:Visibility.Collapsed),"HudPreview");
        var appearance=Box(Kit.Column(8,reveal,appearanceGrid));appearance.Padding=new Thickness(14,2,14,6);
        RefreshTheme();

        cards.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        cards.ColumnDefinitions.Add(new(){Width=new GridLength(0)});
        cards.RowDefinitions.Add(new(){Height=GridLength.Auto});
        cards.RowDefinitions.Add(new(){Height=GridLength.Auto});
        cards.Children.Add(rulesCard);cards.Children.Add(displayCard);

        var sheet=Kit.Column(12,stage,cards,appearance);sheet.Padding=new Thickness(22,16,22,12);
        scroll=Id(new ScrollViewer{Content=sheet,
            HorizontalScrollMode=ScrollMode.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollMode=ScrollMode.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,ZoomMode=ZoomMode.Disabled},"SettingsScroll");
        Root.Children.Add(scroll);

        footNote=Kit.Text("关窗后仍在托盘运行。",Role.Caption,"muted",wrap:true);
        footNote.VerticalAlignment=VerticalAlignment.Center;
        var quitBtn=Id(Kit.Button("退出程序",quit),"Quit");
        actionLabel=Kit.Text("开始手动计时",Role.Label,"onBrand",bold:true);
        action=new Tap(Paint.Brush("brand"),Paint.Faded("brand",.85))
        {
            Content=actionLabel,Padding=new Thickness(14,8,14,8),MinHeight=38,CornerRadius=new CornerRadius(9)
        };
        Id(action,"MainAction");action.Click+=(_,_)=>{if(busy)end();else if(duration.TryCommit())startManual();};
        pauseTimer=Id(new Button{Content="暂停计时",Visibility=Visibility.Collapsed,MinHeight=37},"PauseTimer");
        pauseTimer.Click+=(_,_)=>pauseCountdown();
        footerActions=new WrapRow{Gap=8,RowGap=6,Children={quitBtn,pauseTimer,action}};
        footerGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        footerGrid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        footerGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        footerGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        footerGrid.Children.Add(footNote);footerGrid.Children.Add(footerActions);
        var footer=new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=Paint.Brush("line"),Background=Paint.Brush("paper"),
            Padding=new Thickness(22,8,22,10),Child=footerGrid};
        Grid.SetRow(footer,1);Root.Children.Add(footer);

        duration.ValueCommitted+=(_,_)=>Save();
        opacity.ValueChanged+=(_,_)=>{RefreshTheme();Save();};
        monitor.SelectionChanged+=(_,_)=>{if(!editingMonitor)Save();};
        hardStop.Toggled+=(_,_)=>Save();
        sound.Toggled+=(_,_)=>{UpdatePlacement();Save();};
        hourglass.Toggled+=(_,_)=>{RefreshTheme();Save();};
        hudCaption.TextChanged+=(_,_)=>{RefreshTheme();Save();};
        Root.SizeChanged+=(_,_)=>Reflow();
        Reflow();UpdatePlacement();UpdateAction();
    }

    void Reflow()
    {
        wide=Root.ActualWidth>=622;
        cards.ColumnSpacing=wide?16:0;
        cards.ColumnDefinitions[1].Width=wide?new GridLength(1,GridUnitType.Star):new GridLength(0);
        cards.RowSpacing=wide||busy?0:14;
        Grid.SetRow(displayCard,wide||busy?0:1);
        Grid.SetColumn(displayCard,wide&&!busy?1:0);
        Grid.SetColumnSpan(displayCard,wide&&busy?2:1);
        bool heroWide=Root.ActualWidth>=440;
        stageGrid.ColumnSpacing=heroWide?18:0;
        Grid.SetRow(clockGroup,heroWide?0:1);Grid.SetColumn(clockGroup,heroWide?1:0);
        clockGroup.HorizontalAlignment=heroWide?HorizontalAlignment.Right:HorizontalAlignment.Left;
        clock.TextAlignment=clockLabel.TextAlignment=heroWide?TextAlignment.Right:TextAlignment.Left;
        clock.FontSize=heroWide?47:41;
        Grid.SetColumn(previewSurface,heroWide?1:0);Grid.SetRow(previewSurface,heroWide?0:1);
        previewSurface.HorizontalAlignment=heroWide?HorizontalAlignment.Right:HorizontalAlignment.Left;
        Grid.SetRow(footerActions,heroWide?0:1);Grid.SetColumn(footerActions,heroWide?1:0);
        footerActions.HorizontalAlignment=heroWide?HorizontalAlignment.Right:HorizontalAlignment.Left;
        // Resize never reparents focused control or changes Tab order.
    }
    static T Id<T>(T control,string id) where T:FrameworkElement{AutomationProperties.SetAutomationId(control,id);return control;}
    static Border Box(UIElement child,string ground="paper")=>new()
    {
        Child=child,Background=Paint.Brush(ground),BorderBrush=Paint.Brush("line"),BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(Paint.Number("radius","card")),Padding=new Thickness(14),VerticalAlignment=VerticalAlignment.Top
    };
    public void CommitTimeline(ReminderTimeline timeline)
    {
        prefs=prefs with {Timeline=timeline};timelineSummary.Text=timeline.Summary(prefs.Seconds);change(prefs);
    }
    void MarkPreset()
    {
        foreach(var (seconds,button) in presets)
        {
            bool chosen=duration.Seconds==seconds;
            AutomationProperties.SetItemStatus(button,chosen?"已选择":"");
            button.Background=Paint.Brush(chosen?"brandContainer":"surface");
            button.Foreground=Paint.Brush(chosen?"onBrandContainer":"ink");
        }
    }
    void RefreshDuration()
    {
        MarkPreset();
        timelineSummary.Text=prefs.Reminders.Summary(prefs.Seconds);
        if(!busy)clock.Text=Format(prefs.Seconds);
    }
    void RestoreDefaults()
    {
        // While timing, the entire rules card is unavailable. Never restart, stop or
        // read a new policy into a session that is already in progress.
        if(busy)return;
        var value=Preferences.FactoryDefaults();
        restoring=true;
        try
        {
            duration.Seconds=value.Seconds;
            hardStop.IsOn=value.OnZero==AtZeroBehavior.ExitSlideShow;
            sound.IsOn=value.SoundEnabled;
            opacity.Value=value.Opacity;
            hourglass.IsOn=value.ShowHourglass;
            hudCaption.Text=value.HudCaption;
            placement=App.DisplayModeOf(value);modes.SelectedKey=App.ModeKey(placement);
            selectedDisplays.Clear();
            foreach(var choice in customRows.Children.OfType<Grid>().SelectMany(row=>row.Children.OfType<CheckBox>()))
                choice.IsChecked=false;
            monitor.SelectedIndex=-1;
            prefs=value;
        }
        finally{restoring=false;}
        RefreshTheme();UpdatePlacement();RefreshDuration();change(prefs);
    }
    static bool Whole(double n,int lo,int hi)=>double.IsFinite(n)&&n>=lo&&n<=hi&&n%1==0;
    void Save()
    {
        if(restoring)return;
        var screen=monitor.SelectedIndex>=0&&monitor.SelectedIndex<screens.Length?screens[monitor.SelectedIndex].Device:prefs.Monitor;
        prefs=prefs with {
            Seconds=duration.Seconds,Opacity=Whole(opacity.Value,20,100)?(int)opacity.Value:prefs.Opacity,
            Monitor=screen,OnlyPlayback=placement==DisplayPlacement.Playback,ShowHourglass=hourglass.IsOn,
            HudCaption=Preferences.CleanCaption(hudCaption.Text),SoundEnabled=sound.IsOn,DisplayMode=App.ModeKey(placement),
            SelectedDisplayIds=selectedDisplays.Order(StringComparer.Ordinal).ToArray(),
            OnZero=hardStop.IsOn?AtZeroBehavior.ExitSlideShow:AtZeroBehavior.Continue
        };
        RefreshDuration();change(prefs);
    }
    void UpdateAction()
    {
        var label=busy?"结束本次计时":"开始手动计时";
        actionLabel.Text=label;AutomationProperties.SetName(action,label);
    }
    public void UpdateMonitors(LogicalDisplay[] current,string selected)
    {
        if(screens.SequenceEqual(current))return;
        editingMonitor=true;
        screens=current;
        monitor.Items.Clear();identifyButtons.Children.Clear();customRows.Children.Clear();customIdentify.Clear();liveRoles.Clear();
        foreach(var s in screens)
        {
            var label=$"画面 {s.Number}";
            monitor.Items.Add(s.PhysicalOutputs>1?$"{label} · 复制到 {s.PhysicalOutputs} 台显示器":$"{label} · {(s.DisplayNames.Length>0?s.DisplayNames:$"{s.Bounds.Width}×{s.Bounds.Height}")}");
            var tile=Kit.Button(s.PhysicalOutputs>1?$"{label} · 复制":label,()=>identifyDisplay(s));
            Id(tile,"IdentifyDisplay"+s.Number);
            AutomationProperties.SetName(tile,$"识别画面 {s.Number}");
            if(s.DisplayNames.Length>0)ToolTipService.SetToolTip(tile,s.DisplayNames);
            tile.IsEnabled=canIdentify;identifyButtons.Children.Add(tile);
            var line=new Grid{ColumnSpacing=4};
            line.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            line.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var labelText=Kit.Text(label,Role.Label);
            UIElement checkboxLabel=labelText;
            if(s.DisplayNames.Length>0)
            {
                var hardware=Kit.Text(s.DisplayNames,Role.Caption,"muted");
                hardware.TextTrimming=TextTrimming.CharacterEllipsis;hardware.MaxLines=1;
                checkboxLabel=Kit.Column(1,labelText,hardware);
                ToolTipService.SetToolTip(hardware,s.DisplayNames);
            }
            var check=Id(new CheckBox{Content=checkboxLabel,MinWidth=0,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,IsEnabled=s.StableId.Length>0,
                IsChecked=selectedDisplays.Contains(s.StableId)},"DisplayChoice"+s.Number);
            AutomationProperties.SetName(check,s.DisplayNames.Length>0?$"{label}，{s.DisplayNames}":label);
            if(s.StableId.Length==0)AutomationProperties.SetHelpText(check,"无法确认此画面的稳定标识，请重新连接后选择。");
            check.Checked+=(_,_)=>{if(s.StableId.Length>0&&selectedDisplays.Add(s.StableId)){UpdatePlacement();Save();}};
            check.Unchecked+=(_,_)=>{if(selectedDisplays.Remove(s.StableId)){UpdatePlacement();Save();}};
            var mark=Id(Kit.Button("识别",()=>identifyDisplay(s)),"IdentifySelectedDisplay"+s.Number);
            AutomationProperties.SetName(mark,$"识别画面 {s.Number}");mark.IsEnabled=canIdentify;customIdentify.Add(mark);
            var role=new Border{Child=Kit.Text("正在放映",Role.Caption,"muted"),Padding=new Thickness(5,1,5,1),
                BorderBrush=Paint.Brush("line"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(5),
                VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
            liveRoles.Add(s.Bounds,role);
            line.Children.Add(check);Grid.SetColumn(role,1);line.Children.Add(role);Grid.SetColumn(mark,2);line.Children.Add(mark);
            customRows.Children.Add(line);
        }
        int index=Array.FindIndex(screens,x=>x.Device==selected);
        monitor.SelectedIndex=index;
        editingMonitor=false;
        UpdatePlacement();
    }
    void UpdatePlacement()
    {
        var custom=placement==DisplayPlacement.Custom;
        monitorField.Visibility=placement==DisplayPlacement.Playback?Visibility.Visible:Visibility.Collapsed;
        monitorIdentity.Visibility=!custom&&!busy?Visibility.Visible:Visibility.Collapsed;
        customPanel.Visibility=custom?Visibility.Visible:Visibility.Collapsed;
        int selected=selectedDisplays.Count;
        var onlineScreens=screens.Where(m=>selectedDisplays.Contains(m.StableId)).ToArray();
        int online=onlineScreens.Length;
        string hint=selected==0
            ? (screens.Length>0&&screens.All(m=>string.IsNullOrEmpty(m.StableId))
                ?"无法确认画面，请重新连接后选择。":"未选择画面 · 不显示悬浮窗。")
            : online==0?$"已选 {selected} 个画面 · 所选画面未连接或拓扑已变化，请重新选择。"
            : online<selected?$"已选 {selected} 个画面 · {selected-online} 个画面未连接或拓扑已变化。":$"已选 {selected} 个画面";
        if(online==0)hint+=sound.IsOn?" 后台计时和提示音照常。":" 可在此窗口查看计时。";
        else hint+=$" 悬浮窗仅显示在{string.Join("、",onlineScreens.Select(m=>$"画面 {m.Number}"))}。";
        if(pickedHint.Text!=hint)pickedHint.Text=hint;
    }
    public void RefreshTheme()
    {
        var v=Whole(opacity.Value,20,100)?(int)opacity.Value:prefs.Opacity;
        preview.Background=new SolidColorBrush(Paint.Alpha(Paint.Of("surface",true),v/100d));
        var note=Preferences.CleanCaption(hudCaption.Text);
        previewCaption.Text=note;previewCaption.Visibility=note.Length>0?Visibility.Visible:Visibility.Collapsed;
        previewCaption.Foreground=new SolidColorBrush(Paint.Of("muted",true));
        if(preview.Child is Grid grid&&grid.Children[1] is StackPanel p)
            ((TextBlock)p.Children[1]).Foreground=new SolidColorBrush(Paint.Of("ink",true));
        previewGlass.Visibility=hourglass.IsOn?Visibility.Visible:Visibility.Collapsed;
        opacityValue.Text=$"{v}%";
    }
    public void Render(ShowWatch watch,int remaining,bool identifyAllowed,DisplayBounds? playback)
    {
        if(canIdentify!=identifyAllowed){canIdentify=identifyAllowed;foreach(var child in identifyButtons.Children.OfType<Control>())child.IsEnabled=identifyAllowed;foreach(var button in customIdentify)button.IsEnabled=identifyAllowed;}
        var hint=screens.Length==0?"暂无可识别的画面。":canIdentify?"点击编号可在对应画面上识别。":"放映或计时期间不显示识别编号。";
        if(identifyHint.Text!=hint)identifyHint.Text=hint;
        foreach(var (where,role) in liveRoles)role.Visibility=playback==where?Visibility.Visible:Visibility.Collapsed;
        var playing=playback is { } area?screens.FirstOrDefault(m=>m.Bounds==area):default;
        string screenStatus=playing.Number>0?$"画面 {playing.Number} · 正在放映":"";
        if(watch.Busy&&placement==DisplayPlacement.Playback&&watch.Manual&&monitor.SelectedIndex<0)screenStatus="未选择手动计时画面 · 不显示悬浮窗。";
        else if(watch.Busy&&placement==DisplayPlacement.Playback&&!watch.Manual&&playback is null)screenStatus="未识别放映画面 · 不显示悬浮窗。";
        if(liveScreen.Text!=screenStatus)liveScreen.Text=screenStatus;
        liveScreen.Visibility=placement!=DisplayPlacement.Custom&&screenStatus.Length>0?Visibility.Visible:Visibility.Collapsed;
        if(watch.Busy!=busy||manual!=watch.Manual)
        {
            busy=watch.Busy;manual=watch.Manual;
            rulesCard.Visibility=busy?Visibility.Collapsed:Visibility.Visible;
            toggleListener.Visibility=busy?Visibility.Collapsed:Visibility.Visible;
            clockLabel.Text=busy?"剩余时间":"默认时长";
            monitor.IsEnabled=!busy||manual;
            Reflow();UpdatePlacement();UpdateAction();
        }
        pauseTimer.Visibility=watch.Counting?Visibility.Visible:Visibility.Collapsed;
        var pauseAction=watch.TimerPaused?"继续计时":"暂停计时";
        if(!Equals(pauseTimer.Content,pauseAction))pauseTimer.Content=pauseAction;
        var line=watch.Ring?"时间到":watch.TimerPaused?"计时已暂停":watch.Counting?(watch.Manual?"手动计时":"PowerPoint 正在放映"):ConnectionName(watch.Link);
        if(status.Text!=line){status.Text=line;AutomationProperties.SetName(status,line);}
        statusDot.Fill=Paint.Brush(watch.Ring?"warning":watch.Busy||watch.Link==ShowWatch.Connection.Ready?"brand":"muted");
        clock.Foreground=Paint.Brush(watch.Busy?watch.Look(System.Diagnostics.Stopwatch.GetTimestamp()).Color switch{Tint.Amber=>"warning",Tint.Coral=>"danger",Tint.Mint=>"brand",_=>"ink"}:"ink");
        var count=Format(watch.Busy?remaining:watch.Seconds);
        if(clock.Text!=count)clock.Text=count;
        var explanation=watch.TimerPaused?"继续后从当前剩余时间开始。":watch.Busy
            ?(watch.Manual?"手动计时只提醒，不控制任何窗口。":watch.FileLabel)
            :watch.Link switch {
                ShowWatch.Connection.Ready=>"下一次 PowerPoint 放映开始时自动计时。",
                ShowWatch.Connection.ExistingShow=>"已在放映。重新开始放映，或使用手动计时。",
                ShowWatch.Connection.Multiple=>"同时检测到多个放映，不自动计时。",
                ShowWatch.Connection.Paused=>"自动监听已暂停，仍可启动手动计时。",
                _=>"打开桌面版 PowerPoint，再切换一次窗口。"
            };
        if(context.Text!=explanation)context.Text=explanation;
        var note=string.IsNullOrEmpty(watch.Last)?"关窗后仍在托盘运行。":watch.Last;
        if(footNote.Text!=note)footNote.Text=note;
        var listener=watch.Listening?"暂停自动监听":"恢复自动监听";
        if(readiness!=listener){readiness=listener;toggleListener.Content=listener;}
    }
    public static string ConnectionName(ShowWatch.Connection c)=>c switch
    {
        ShowWatch.Connection.Ready=>"监听就绪",ShowWatch.Connection.ExistingShow=>"正在观察已有放映",
        ShowWatch.Connection.Multiple=>"检测到多个放映",ShowWatch.Connection.Paused=>"已暂停自动监听",_=>"等待 PowerPoint"
    };
    public static string Format(int s)=>$"{s/60:00}:{s%60:00}";
}
