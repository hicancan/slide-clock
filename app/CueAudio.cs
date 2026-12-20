using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SlideClock;

/// Preloads bounded local cues; timer events play through one replaceable audio stream.
internal sealed class CueAudio : IDisposable
{
    public const string StartFile="start.wav", WarningFile="warning-30.wav", EndFile="end.wav";
    internal const int CustomWarningSeconds=30, MaxWaveBytes=2*1024*1024;
    const uint Async=0x0001, NoDefault=0x0002, Memory=0x0004;
    readonly Action<string> trace;
    readonly bool dryRun;
    readonly Dictionary<string,Task<CustomWave>> custom;
    readonly string profile;
    long serial;
    readonly byte[] warningTone=Build(TimerCue.Warning),endTone=Build(TimerCue.End);
    readonly object playbackGate=new();
    GCHandle pinned;
    Task current=Task.CompletedTask;
    volatile bool disposed;
    long session,playingSession;
    long lastIssued,cancelledThrough;

    public CueAudio(string profile,Action<string> trace,bool dryRun=false)
    {
        this.trace=trace;this.dryRun=dryRun;this.profile=profile;
        custom=new()
        {
            [StartFile]=Prepare(StartFile),
            [WarningFile]=Prepare(WarningFile),
            [EndFile]=Prepare(EndFile),
        };
        Task<CustomWave> Prepare(string name)=>Task.Run(()=>
        {
            var result=LoadWarning(Path.Combine(profile,name));
            trace($"audio {Path.GetFileNameWithoutExtension(name)} {result.Status}");
            return result;
        });
    }
    static byte[] Build(TimerCue cue){using var wave=ReminderTone.Build(cue);return wave.ToArray();}

    public Task Enqueue(TimerCue cue,int warningSeconds,long id)
        => Enqueue(cue,cue switch{TimerCue.Start=>StartFile,TimerCue.End=>EndFile,_=>warningSeconds==30?WarningFile:"tone"},id);
    public Task Enqueue(TimerCue cue,string key,long id)
    {
        if(id<=cancelledThrough||id<lastIssued||disposed||key.Length==0||!ReminderTimeline.SoundKey(key))return Task.CompletedTask;
        lastIssued=id;long ticket=Interlocked.Increment(ref serial);Interlocked.Exchange(ref session,id);
        bool tone=key=="tone",imported=key.Length==68;
        Task<CustomWave>? load=null;
        if(!tone&&!custom.TryGetValue(key,out load))
        {
            // Imported files are content-addressed; never pass an arbitrary path through the profile.
            load=Task.Run(()=>LoadWarning(Path.Combine(profile,"sounds",key.ToLowerInvariant())));
        }
        Queue(async ()=>
        {
            var chosen=new CustomWave(null,"threshold-mismatch");
            if(load!=null)
            {
                try{chosen=await load.WaitAsync(TimeSpan.FromMilliseconds(150)).ConfigureAwait(false);}
                catch(TimeoutException){chosen=new(null,"loading");}
            }
            lock(playbackGate)
            {
                if(disposed||Volatile.Read(ref session)!=id||Volatile.Read(ref serial)!=ticket)return;
                if(playingSession!=0&&playingSession!=id)StopPlaying();
                if(chosen.Bytes is { } speech && Play(speech,cue,imported?"local":"voice",id))return;
                if(!tone&&(key==StartFile||imported)){trace($"sound skipped {cue} reason="+chosen.Status);return;}
                trace($"audio {cue} tone reason="+chosen.Status);
                _=Play(key==EndFile?endTone:warningTone,cue,"tone",id);
            }
        });
        return current;
    }

    public void Cancel(long id)
    {
        cancelledThrough=Math.Max(cancelledThrough,id);
        if(Interlocked.CompareExchange(ref session,0,id)!=id)return;
        Queue(()=>
        {
            lock(playbackGate)if(!disposed&&playingSession==id)StopPlaying();
            return Task.CompletedTask;
        });
    }

    // Called by the UI thread. The worker preserves cue order without waiting for clip duration.
    void Queue(Func<Task> work)
    {
        var previous=current;
        current=Task.Run(async ()=>
        {
            try{await previous.ConfigureAwait(false);await work().ConfigureAwait(false);}
            catch(Exception e){trace("audio worker failed: "+e.GetType().Name);}
        });
    }

    bool Play(byte[] bytes,TimerCue cue,string source,long id)
    {
        if(dryRun){playingSession=id;trace($"sound dry-run {cue} {source}");return true;}
        if(OperatingSystem.IsWindows())
        {
            var memory=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            // On success the new asynchronous buffer replaces the old one. Keep only its handle.
            if(PlaySound(memory.AddrOfPinnedObject(),0,Async|Memory|NoDefault))
            {
                if(pinned.IsAllocated)pinned.Free();pinned=memory;
                playingSession=id;trace($"sound played {cue} {source}");
                return true;
            }
            memory.Free();
        }
        trace($"sound failed {cue} {source}");
        return false;
    }

    void StopPlaying()
    {
        if(playingSession==0)return;
        if(!dryRun&&OperatingSystem.IsWindows())_=PlaySound(0,0,0);
        playingSession=0;if(pinned.IsAllocated)pinned.Free();
    }
    [DllImport("winmm.dll",EntryPoint="PlaySoundW",ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool PlaySound(nint memory,nint module,uint flags);

    internal readonly record struct CustomWave(byte[]? Bytes,string Status);
    internal static CustomWave LoadWarning(string path)
    {
        try
        {
            if(path.StartsWith(@"\\",StringComparison.Ordinal)||
                (File.GetAttributes(Path.GetDirectoryName(path)!)&FileAttributes.ReparsePoint)!=0||
                (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                return new(null,"unsupported-path");
            using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(file.Length is <44 or >MaxWaveBytes)return new(null,"invalid");
            var bytes=new byte[(int)file.Length];file.ReadExactly(bytes);
            return IsValidWave(bytes)?new(bytes,"ready"):new(null,"invalid");
        }
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){return new(null,"missing");}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {return new(null,"unreadable");}
    }

    internal static bool IsValidWave(ReadOnlySpan<byte> data)
    {
        static uint U32(ReadOnlySpan<byte> chunk)=>BinaryPrimitives.ReadUInt32LittleEndian(chunk);
        static ushort U16(ReadOnlySpan<byte> chunk)=>BinaryPrimitives.ReadUInt16LittleEndian(chunk);
        if(data.Length is <44 or >MaxWaveBytes||!data[..4].SequenceEqual("RIFF"u8)
            ||!data[8..12].SequenceEqual("WAVE"u8)||U32(data[4..])!=data.Length-8)return false;
        uint sampleBytesPerSecond=0,payload=0;ushort blockAlign=0;
        bool haveFormat=false,haveData=false;
        int at=12;
        while(at<=data.Length-8)
        {
            var tag=data.Slice(at,4);uint size=U32(data[(at+4)..]);at+=8;
            if(size>data.Length-at||size+(size&1)>data.Length-at)return false;
            var chunk=data.Slice(at,(int)size);at+=(int)(size+(size&1));
            if(tag.SequenceEqual("fmt "u8))
            {
                if(haveFormat||size is not (16 or 18)||U16(chunk)!=1||(size==18&&U16(chunk[16..])!=0))return false;
                var channels=U16(chunk[2..]);var rate=U32(chunk[4..]);
                sampleBytesPerSecond=U32(chunk[8..]);blockAlign=U16(chunk[12..]);var bits=U16(chunk[14..]);
                if(channels is <1 or >2||rate is <8000 or >96000||bits is not (8 or 16)
                    ||blockAlign!=channels*(bits/8)||sampleBytesPerSecond!=rate*blockAlign)return false;
                haveFormat=true;
            }
            else if(tag.SequenceEqual("data"u8))
            {
                if(haveData||size==0)return false;
                haveData=true;payload=size;
            }
        }
        return at==data.Length&&haveFormat&&haveData&&payload%blockAlign==0&&payload<=sampleBytesPerSecond*5;
    }

    public void Dispose()
    {
        lock(playbackGate)
        {
            disposed=true;
            StopPlaying();
            if(pinned.IsAllocated)pinned.Free();
        }
    }
}
