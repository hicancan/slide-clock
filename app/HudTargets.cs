namespace SlideClock;

internal readonly record struct DisplayBounds(int X,int Y,int Width,int Height)
{
    public bool Usable=>Width>=40&&Height>=40;
}

internal readonly record struct HudFrame(string Caption,string Value,int Opacity,bool Attention);

/// Reconcile the actual output windows, giving each the same immutable countdown snapshot.
internal sealed class HudFanout<T> where T:IDisposable
{
    readonly Dictionary<DisplayBounds,T> active=new();
    public void Paint(IReadOnlyCollection<DisplayBounds> targets,HudFrame frame,Func<T> create,Action<T,DisplayBounds,HudFrame> paint)
    {
        foreach(var gone in active.Keys.Where(k=>!targets.Contains(k)).ToArray())
        {
            active[gone].Dispose();active.Remove(gone);
        }
        foreach(var area in targets)
        {
            if(!active.TryGetValue(area,out var view)){view=create();active.Add(area,view);}
            paint(view,area,frame);
        }
    }
    public void Clear(){foreach(var item in active.Values)item.Dispose();active.Clear();}
}

internal enum DisplayPlacement { All, Playback, Custom }
internal readonly record struct DisplayArea(DisplayBounds Bounds,string Device,bool Primary,string StableId="",DisplayOutput[]? Outputs=null);
internal readonly record struct LogicalDisplay(int Number,DisplayBounds Bounds,string Device,bool Primary,string StableId="",int PhysicalOutputs=0,string DisplayNames="");

/// Select physical display areas, not device names. Mirroring creates one logical desktop.
internal static class HudTargets
{
    public static LogicalDisplay[] Identify(IEnumerable<DisplayArea> displays)
    {
        var groups=displays.Where(x=>x.Bounds.Usable).GroupBy(x=>x.Bounds).Select(g=>{
            var first=g.OrderByDescending(x=>x.Primary).ThenBy(x=>x.Device,StringComparer.OrdinalIgnoreCase).First();
            var keys=g.Select(x=>x.StableId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var id=keys.Any(string.IsNullOrEmpty)?"":keys.Length==1?keys[0]:DisplayIdentity.Key(keys);
            var outputs=g.SelectMany(d=>d.Outputs??[]).GroupBy(o=>o.Id,StringComparer.OrdinalIgnoreCase)
                .Select(group=>new DisplayOutput(group.Key,group.Select(x=>x.Name).FirstOrDefault(n=>n.Length>0)??"")).ToArray();
            return first with { StableId=id,Outputs=outputs };
        }).OrderByDescending(x=>x.Primary).ThenBy(x=>x.Bounds.X).ThenBy(x=>x.Bounds.Y)
            .ThenBy(x=>x.Device,StringComparer.OrdinalIgnoreCase).ToArray();
        var ambiguous=groups.Where(m=>m.StableId.Length>0).GroupBy(m=>m.StableId,StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return groups.Select((d,i)=>new LogicalDisplay(i+1,d.Bounds,d.Device,d.Primary,ambiguous.Contains(d.StableId)?"":d.StableId,d.Outputs?.Length??0,DisplayNames.Describe(d.Outputs??[]))).ToArray();
    }

    public static DisplayBounds[] ForMode(IReadOnlyList<LogicalDisplay> monitors,DisplayBounds? focus,DisplayPlacement placement,IReadOnlyCollection<string> selected)
    {
        if(placement!=DisplayPlacement.Custom)return ForFrame(monitors.Select(m=>m.Bounds),focus,placement==DisplayPlacement.Playback);
        if(focus is null||selected.Count==0)return [];
        var pairs=monitors.Where(m=>m.StableId.Length>0&&selected.Contains(m.StableId,StringComparer.OrdinalIgnoreCase)).Select(m=>m.Bounds);
        return pairs.Where(b=>b.Usable).Distinct().ToArray();
    }

    public static DisplayBounds[] ForFrame(IEnumerable<DisplayBounds> displays,DisplayBounds? focus,bool onlyFocus)
    {
        var areas=displays.Where(x=>x.Usable).Distinct().ToArray();
        // A missing or transient playback monitor means the caller cannot safely place the overlay.
        if(focus is not { } own || !areas.Contains(own))return [];
        return onlyFocus?[own]:areas;
    }
}
