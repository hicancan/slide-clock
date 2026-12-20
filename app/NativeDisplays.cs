using System.Runtime.InteropServices;

namespace SlideClock;

/// Read the active Windows desktop without enumerating windows or changing the projection mode.
internal static class NativeDisplays
{
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct MonitorInfo
    {
        public uint Size;
        public NativeRect Area,Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Device;
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    delegate bool MonitorCallback(nint monitor,nint dc,ref NativeRect area,nint state);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint state);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    public static LogicalDisplay[] Read()
    {
        var result=new List<DisplayArea>();
        bool Add(nint monitor,nint _,ref NativeRect rect,nint __)
        {
            var data=new MonitorInfo{Size=(uint)Marshal.SizeOf<MonitorInfo>(),Device=""};
            if(GetMonitorInfo(monitor,ref data))
            {
                var a=data.Area;
                result.Add(new(new(a.Left,a.Top,a.Right-a.Left,a.Bottom-a.Top),data.Device,(data.Flags&1)!=0));
            }
            return true;
        }
        if(!EnumDisplayMonitors(0,0,Add,0))return [];
        var identities=DisplayIdentity.Read();
        return HudTargets.Identify(result.Select(d=>identities.TryGetValue(d.Device,out var targets)?d with { StableId=targets.StableId, Outputs=targets.Outputs }:d));
    }
}
