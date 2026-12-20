using Linen.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace SlideClock;

/// Native display of a single countdown. Hit areas and render lengths are deliberately separate.
internal sealed class TimelineSurface
{
    const double Left=62, Right=23, Axis=54, First=84, RowHeight=43, Height=203;
    readonly Canvas canvas=new(){Height=Height,HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly Action<string> select;
    readonly Action<int> addAtElapsed;
    readonly Action<string,int> moveToElapsed;
    readonly Action<string,bool,double> resizeEffect;
    ReminderTimeline spec=new([]);
    int total=180;
    string? selected;
    Func<string,double> soundDuration=_=>0;
    readonly List<Hit> targets=[];
    Gesture? drag;
    FrameworkElement? guide;
    FrameworkElement? readout;

    enum Handle { Add, Select, Move, Color, Motion }
    readonly record struct Hit(Reminder Point,Handle Handle,double X,double Y,double Length=0);
    sealed record Gesture(Pointer Pointer,Point Origin,Handle Handle,Reminder? Point,double Length)
    {
        public bool Moved;
    }

    public FrameworkElement Root=>canvas;
    double LaneWidth=>Math.Max(1,canvas.ActualWidth-Left-Right);
    double X(double seconds)=>Left+LaneWidth*Math.Clamp(seconds/total,0,1);
    double Delta(double x)=>x/LaneWidth*total;

    public TimelineSurface(Action<string> select,Action<int> addAtElapsed,Action<string,int> moveToElapsed,Action<string,bool,double> resizeEffect)
    {
        this.select=select;
        this.addAtElapsed=addAtElapsed;
        this.moveToElapsed=moveToElapsed;
        this.resizeEffect=resizeEffect;
        canvas.Background=new SolidColorBrush(Color.FromArgb(0,0,0,0));
        AutomationProperties.SetAutomationId(canvas,"ReminderCanvas");
        // Use the synchronized reminder list for Tab navigation and exact values.
        canvas.SizeChanged+=(_,_)=>{Abort();PaintSurface();};
        canvas.ActualThemeChanged+=(_,_)=>PaintSurface();
        canvas.PointerPressed+=Press;
        canvas.PointerMoved+=Move;
        canvas.PointerReleased+=Release;
        canvas.PointerCanceled+=(_,_)=>Abort();
        canvas.PointerCaptureLost+=(_,_)=>Abort();
        canvas.Unloaded+=(_,_)=>Abort();
    }

    public void Bind(ReminderTimeline spec,int total,string? selected,Func<string,double> soundDuration)
    {
        Abort();
        this.spec=spec;
        this.total=Math.Clamp(total,1,7200);
        this.selected=selected;
        this.soundDuration=soundDuration;
        PaintSurface();
    }

    void Place(FrameworkElement element,double x,double y)
    {
        element.IsHitTestVisible=false;
        Canvas.SetLeft(element,x);Canvas.SetTop(element,y);canvas.Children.Add(element);
    }
    static SolidColorBrush Pigment(byte a,byte r,byte g,byte b)=>new(Color.FromArgb(a,r,g,b));
    Brush Accent=>canvas.ActualTheme==ElementTheme.Dark?Pigment(255,179,182,251):Pigment(255,88,78,179);
    Brush Track(int i,Reminder p,bool focused)
    {
        bool dark=canvas.ActualTheme==ElementTheme.Dark;
        byte a=focused?(byte)220:(byte)168;
        return i switch
        {
            0=>p.Color switch
            {
                Tint.Mint=>dark?Pigment(a,111,218,194):Pigment(a,15,132,108),
                Tint.Coral=>dark?Pigment(a,246,146,152):Pigment(a,181,61,79),
                _=>dark?Pigment(a,241,192,117):Pigment(a,163,101,10)
            },
            1=>dark?Pigment(a,173,158,250):Pigment(a,109,79,194),
            _=>dark?Pigment(a,126,184,249):Pigment(a,50,103,183)
        };
    }
    TextBlock Label(string s,bool small=false,string color="muted")
        =>new(){Text=s,FontSize=small?11:12,Foreground=Paint.Brush(color)};
    static string Clock(int seconds)=>$"{seconds/60:00}:{seconds%60:00}";
    void Line(double x,double y,double w,double h,Brush fill)
    {
        if(w<=0||h<=0)return;
        Place(new Rectangle{Width=w,Height=h,Fill=fill},x,y);
    }
    void Dot(double x,double y,double size,Brush fill,Brush? stroke=null,double width=0)
        =>Place(new Ellipse{Width=size,Height=size,Fill=fill,Stroke=stroke,StrokeThickness=width},x-size/2,y-size/2);

    void PaintSurface()
    {
        canvas.Children.Clear();targets.Clear();guide=readout=null;
        if(canvas.ActualWidth<Left+Right+24)return;
        var line=Paint.Brush("line");
        var surface=Paint.Brush("surface");
        var boundary=X(total);
        Line(Left,Axis,boundary-Left,1,line);
        string[] names=["颜色","动效","声音"];
        for(var i=0;i<names.Length;i++)
        {
            double y=First+i*RowHeight;
            Place(new Border{Width=LaneWidth+12,Height=32,Background=surface,CornerRadius=new CornerRadius(5)},Left-6,y-16);
            Place(Label(names[i]),8,y-8);
        }

        var tickCount=Math.Clamp((int)(LaneWidth/72),1,8);
        var marks=Enumerable.Range(0,tickCount+1).Select(i=>(int)Math.Round(total*i/(double)tickCount)).Distinct();
        foreach(var t in marks)
        {
            double x=X(t);
            Line(x,Axis-5,1,7,line);
            var caption=Label(Clock(total-t),true);
            caption.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            Place(caption,Math.Clamp(x-caption.DesiredSize.Width/2,0,Math.Max(0,canvas.ActualWidth-caption.DesiredSize.Width)),9);
            Line(x,Axis+6,1,Height-Axis-16,line);
        }

        foreach(var p in spec.Points.OrderBy(p=>p.Id==selected?1:0))
        {
            var at=p.At(total);
            if(!double.IsFinite(at)||!p.AtThisDuration(total))continue;
            bool focused=p.Id==selected;
            var x=X(at);
            var ink=focused?Accent:Paint.Brush("muted");
            var markerAt=Axis-1;
            if(focused)Line(x,Axis+6,1,Height-Axis-16,Accent);
            Dot(x,markerAt,focused?11:8,ink,surface,focused?1.5:1);
            targets.Add(new(p,total>1&&p.When is When.Elapsed or When.Remaining?Handle.Move:Handle.Select,x,markerAt));
            if(p.Color!=Tint.None)Effect(p,0,at,p.ColorSpan.End(at,total),p.ColorSpan.Until==Until.ForSeconds,focused);
            if(p.Motion!=Motion.None)Effect(p,1,at,p.MotionSpan.End(at,total),p.MotionSpan.Until==Until.ForSeconds,focused);
            if(!string.IsNullOrEmpty(p.Sound))
            {
                var d=soundDuration(p.Sound);
                Effect(p,2,at,at+(double.IsFinite(d)?Math.Max(0,d):0),false,focused);
            }
        }
    }

    void Effect(Reminder p,int track,double at,double end,bool timed,bool focused)
    {
        double start=X(at),finish=X(end),y=First+track*RowHeight;
        var fill=Track(track,p,focused);
        // Exact horizontal duration. The start cap is a point glyph, never disguised as a clip.
        Line(start,y-4,finish-start,8,fill);
        if(finish-start<2||focused)Line(start,y-7,1,14,fill);
        targets.Add(new(p,Handle.Select,start,y,finish-start));

        // Once clipped by the deadline, the numeric field can still edit the exact duration.
        if(!timed||end>total||end<=at)return;
        if(focused)Line(finish,y-8,1,16,Accent);
        targets.Add(new(p,track==0?Handle.Color:Handle.Motion,finish,y,end-at));
    }

    Hit? HitAt(Point p)
    {
        var hot=targets.Where(h=>Math.Abs(p.Y-h.Y)<=13&&(
                h.Handle==Handle.Select&&h.Length>0?p.X>=h.X-6&&p.X<=h.X+h.Length+6:Math.Abs(p.X-h.X)<=10))
            .OrderByDescending(h=>h.Point.Id==selected)
            .ThenBy(h=>h.Handle is Handle.Color or Handle.Motion?(Math.Abs(h.X-p.X)<6?0:2):1)
            .ThenBy(h=>h.Handle==Handle.Select&&h.Length>0&&p.X>=h.X&&p.X<=h.X+h.Length?0:Math.Abs(h.X-p.X))
            .ToArray();
        return hot.Length>0?hot[0]:null;
    }

    void Press(object sender,PointerRoutedEventArgs e)
    {
        if(drag!=null||canvas.ActualWidth<Left+Right+24)return;
        var current=e.GetCurrentPoint(canvas);
        if(!current.Properties.IsLeftButtonPressed&&e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Mouse)return;
        var at=current.Position;
        var hit=HitAt(at);
        if(hit is not {} target)
        {
            // A click on an empty axis adds a point; dragging and accidental lane clicks do not.
            if(total<2||at.Y<24||at.Y>Axis+10||at.X<Left||at.X>X(total))return;
            drag=new(e.Pointer,at,Handle.Add,null,0);
        }
        else drag=new(e.Pointer,at,target.Handle,target.Point,target.Length);
        if(!canvas.CapturePointer(e.Pointer)){drag=null;return;}
        e.Handled=true;
    }

    int MoveValue(Gesture g,Point p)=>Math.Clamp((int)Math.Round(g.Point!.At(total)+Delta(p.X-g.Origin.X)),1,total-1);
    double LengthValue(Gesture g,Point p)=>Math.Clamp(Math.Round((g.Length+Delta(p.X-g.Origin.X))*10)/10,.1,7200);
    static bool Far(Point a,Point b)=>Math.Max(Math.Abs(a.X-b.X),Math.Abs(a.Y-b.Y))>=5;
    void Move(object sender,PointerRoutedEventArgs e)
    {
        if(drag is not {} g||g.Pointer.PointerId!=e.Pointer.PointerId)return;
        var point=e.GetCurrentPoint(canvas).Position;
        g.Moved|=Far(g.Origin,point);
        if(!g.Moved||g.Point==null||g.Handle==Handle.Select)return;
        ClearGuide();
        bool move=g.Handle==Handle.Move;
        var length=move?0:LengthValue(g,point);
        var t=move?MoveValue(g,point):g.Point.At(total)+length;
        var x=X(t);
        guide=new Rectangle{Width=1,Height=Height-Axis-8,Fill=Accent,Opacity=.7};
        Place(guide,x,Axis-4);
        var txt=Label(move?Clock(total-(int)t):$"{length:0.#} 秒",true,"ink");
        var tip=new Border{Background=Paint.Brush("paper"),BorderBrush=Paint.Brush("line"),BorderThickness=new Thickness(1),Padding=new Thickness(5,1,5,1),CornerRadius=new CornerRadius(4),Child=txt};
        tip.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));readout=tip;
        Place(tip,Math.Clamp(x-tip.DesiredSize.Width/2,0,Math.Max(0,canvas.ActualWidth-tip.DesiredSize.Width)),28);
        e.Handled=true;
    }
    void Release(object sender,PointerRoutedEventArgs e)
    {
        if(drag is not {} g||g.Pointer.PointerId!=e.Pointer.PointerId)return;
        var point=e.GetCurrentPoint(canvas).Position;
        var moved=g.Moved||Far(g.Origin,point);
        Abort();
        e.Handled=true;
        if(g.Handle==Handle.Add)
        {
            if(!moved&&point.X>=Left&&point.X<=X(total))addAtElapsed(Math.Clamp((int)Math.Round(Delta(point.X-Left)),1,total-1));
            return;
        }
        var p=g.Point!;
        if(!moved){if(p.Id!=selected)select(p.Id);return;}
        if(g.Handle==Handle.Move)
        {
            var value=MoveValue(g,point);
            if(value!=p.At(total)){moveToElapsed(p.Id,value);return;}
        }
        else if(g.Handle is Handle.Color or Handle.Motion)
        {
            var value=LengthValue(g,point);
            if(Math.Abs(value-g.Length)>.0001){resizeEffect(p.Id,g.Handle==Handle.Color,value);return;}
        }
    }
    void ClearGuide()
    {
        if(guide!=null)canvas.Children.Remove(guide);
        if(readout!=null)canvas.Children.Remove(readout);
        guide=readout=null;
    }
    void Abort()
    {
        var old=drag;drag=null;
        ClearGuide();
        if(old!=null)canvas.ReleasePointerCapture(old.Pointer);
    }
}
