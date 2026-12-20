using System.Diagnostics;
using System.Globalization;
using Linen.UI;

namespace SlideClock;

/// One passive output per logical desktop; one optional, independent identification label while idle.
internal sealed class DisplayHuds : IDisposable
{
    readonly HudFanout<PassiveHud> playback=new();
    PassiveHud? badge;
    LogicalDisplay identifying;
    long badgeStarted;
    public bool IsIdentifying=>badge!=null;

    public void Frame(IReadOnlyList<LogicalDisplay> monitors,DisplayBounds? playbackArea,bool manual,string preferred,DisplayPlacement placement,IReadOnlyCollection<string> selectedIds,string caption,string value,int opacity,bool attention,HudLeading? leading=null)
    {
        DisplayBounds? focus=null;
        if(manual)
        {
            if(monitors.Count>0)
            {
                var selected=monitors.FirstOrDefault(m=>m.Device==preferred);
                if(selected.Number==0&&placement!=DisplayPlacement.Playback)selected=monitors[0];
                if(selected.Number>0)focus=selected.Bounds;
            }
        }
        else focus=playbackArea;

        var targets=HudTargets.ForMode(monitors,focus,placement,selectedIds);
        playback.Paint(targets,new(caption,value,opacity,attention),static ()=>new(),(hud,b,frame)=>
            // Each window probes its own monitor DPI. Logical size and placement do not vary by display.
            hud.Show(new(b.X,b.Y,b.Width,b.Height),0,frame.Caption,frame.Value,frame.Opacity,frame.Attention,leading:leading));
    }
    public void Identify(LogicalDisplay target)
    {
        ClearIdentification();
        var b=target.Bounds;
        badge=new();
        identifying=target;
        badgeStarted=Stopwatch.GetTimestamp();
        try{badge.Show(new(b.X,b.Y,b.Width,b.Height),0,"画面",target.Number.ToString(CultureInfo.InvariantCulture),94,centered:true);}
        catch{ClearIdentification();throw;}
    }
    public void CheckIdentification(IReadOnlyList<LogicalDisplay> monitors,bool allowed)
    {
        if(badge!=null&&(!allowed||!monitors.Contains(identifying)||Stopwatch.GetElapsedTime(badgeStarted).TotalSeconds>=1.3))
            ClearIdentification();
    }
    void ClearIdentification(){badge?.Dispose();badge=null;}
    public void ClearPlayback()=>playback.Clear();
    public void Dispose(){ClearPlayback();ClearIdentification();}
}
