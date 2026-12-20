using System.Text;

namespace SlideClock;

/// Small fixed waveforms. Nothing is downloaded and no mixer setting is changed.
internal static class ReminderTone
{
    public static double Seconds(TimerCue cue)=>cue==TimerCue.End?.247:.207;
    public static MemoryStream Build(TimerCue cue)
    {
        const int rate=24000;
        double[] notes=cue==TimerCue.Warning?[520,650]:[650,490];
        int noteSamples=(int)(rate*(cue==TimerCue.Warning?.09:.11));
        int gap=(int)(rate*.027),total=notes.Length*noteSamples+gap;
        var stream=new MemoryStream(44+total*2);
        using(var w=new BinaryWriter(stream,Encoding.ASCII,leaveOpen:true))
        {
            void Tag(string s)=>w.Write(Encoding.ASCII.GetBytes(s));
            Tag("RIFF");w.Write(36+total*2);Tag("WAVE");Tag("fmt ");w.Write(16);w.Write((short)1);w.Write((short)1);
            w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);
            Tag("data");w.Write(total*2);
            for(int n=0;n<notes.Length;n++)
            {
                if(n>0)for(int i=0;i<gap;i++)w.Write((short)0);
                for(int k=0;k<noteSamples;k++)
                {
                    double t=(double)k/rate,position=(double)k/(noteSamples-1);
                    double envelope=Math.Pow(Math.Sin(Math.PI*position),1.6);
                    w.Write((short)Math.Round(32767*.12*envelope*Math.Sin(2*Math.PI*notes[n]*t)));
                }
            }
        }
        stream.Position=0;
        return stream;
    }
}
