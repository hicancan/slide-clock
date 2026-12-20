using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace SlideClock;

/// Resolve an active GDI source to verified target device paths. Device numbers are not durable identifiers.
internal readonly record struct DisplayOutput(string Id,string Name);
internal readonly record struct ActiveTargets(string StableId,DisplayOutput[] Outputs);

internal static class DisplayIdentity
{
    [StructLayout(LayoutKind.Sequential)] struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] struct Source { public Luid Adapter;public uint Id,Mode,Status; }
    [StructLayout(LayoutKind.Sequential)] struct Refresh { public uint Numerator,Denominator; }
    [StructLayout(LayoutKind.Sequential)] struct Target
    {
        public Luid Adapter;public uint Id,Mode;public int Output,Rotation,Scaling;public Refresh Rate;
        public int Scan,Available;public uint Status;
    }
    [StructLayout(LayoutKind.Sequential)] struct PathInfo{public Source Source;public Target Target;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)] struct Header {public int Type;public uint Size;public Luid Adapter;public uint Id;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct SourceName
    {
        public Header Header;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct TargetName
    {
        public Header Header;public uint Flags;public int Output;public ushort Vendor,Product;public uint Connector;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Friendly;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string DevicePath;
    }
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(uint flags,ref uint pathCount,[Out] PathInfo[] paths,ref uint modeCount,nint modes,nint topology);
    [DllImport("user32",EntryPoint="DisplayConfigGetDeviceInfo")] static extern int SourceInfo(ref SourceName request);
    [DllImport("user32",EntryPoint="DisplayConfigGetDeviceInfo")] static extern int TargetInfo(ref TargetName request);

    public static string Key(IEnumerable<string> paths)
    {
        var normalized=paths.Where(p=>!string.IsNullOrWhiteSpace(p)).Select(p=>p.Trim().ToUpperInvariant())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return normalized.Length>0?Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",normalized)))):"";
    }
    public static IReadOnlyDictionary<string,ActiveTargets> Read()
    {
        const uint active=2;
        var selected=new Dictionary<string,ActiveTargets>(StringComparer.OrdinalIgnoreCase);
        for(int retry=0;retry<3;retry++)
        {
            if(GetDisplayConfigBufferSizes(active,out uint paths,out uint modes)!=0||paths is 0 or >128||modes is 0 or >4096)return selected;
            var items=new PathInfo[paths];
            var buffer=Marshal.AllocHGlobal(checked((int)(64*modes))); // sizeof(DISPLAYCONFIG_MODE_INFO) from wingdi.h
            try
            {
                int result=QueryDisplayConfig(active,ref paths,items,ref modes,buffer,0);
                if(result==122)continue;
                if(result!=0)return selected;
                var bySource=new Dictionary<string,Dictionary<string,(string Path,string Name)>>(StringComparer.OrdinalIgnoreCase);
                var invalid=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<paths;i++)
                {
                    var path=items[i];
                    var view=new SourceName{Header=new(){Type=1,Size=(uint)Marshal.SizeOf<SourceName>(),Adapter=path.Source.Adapter,Id=path.Source.Id},Name=""};
                    if(SourceInfo(ref view)!=0||string.IsNullOrWhiteSpace(view.Name))return selected;
                    var target=new TargetName{Header=new(){Type=2,Size=(uint)Marshal.SizeOf<TargetName>(),Adapter=path.Target.Adapter,Id=path.Target.Id},Friendly="",DevicePath=""};

                    if(!bySource.TryGetValue(view.Name,out var targets)){targets=new(StringComparer.OrdinalIgnoreCase);bySource.Add(view.Name,targets);}
                    string output=$"{path.Target.Adapter.High:X8}/{path.Target.Adapter.Low:X8}/{path.Target.Id:X8}";
                    bool reported=path.Target.Available!=0&&TargetInfo(ref target)==0;
                    var friendly=reported?DisplayNames.Clean(target.Friendly):"";
                    if(!reported||string.IsNullOrWhiteSpace(target.DevicePath))
                    {
                        invalid.Add(view.Name);
                        if(path.Target.Available!=0)targets.TryAdd(output,("",friendly));
                        continue;
                    }
                    if(!targets.TryAdd(output,(target.DevicePath,friendly))&&!string.Equals(targets[output].Path,target.DevicePath,StringComparison.OrdinalIgnoreCase))
                        invalid.Add(view.Name);
                }
                foreach(var (source,targets) in bySource)
                {
                    var devicePaths=targets.Values.Select(x=>x.Path).ToArray();
                    bool verified=!invalid.Contains(source)&&targets.Count==devicePaths.Distinct(StringComparer.OrdinalIgnoreCase).Count();
                    selected.Add(source,new(verified?Key(devicePaths):"",targets.Select(kv=>new DisplayOutput(kv.Key,kv.Value.Name)).ToArray()));
                }
                return selected;
            }
            finally{Marshal.FreeHGlobal(buffer);}
        }
        return selected;
    }
}
