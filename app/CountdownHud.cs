using Linen.UI;
using Windows.UI;

namespace SlideClock;

internal static class CountdownHud
{
    public static HudLeading Leading(CountdownFrame f,bool hourglass,CueLook look)
    {
        var tone=look.Color switch{Tint.Amber=>"warning",Tint.Coral=>"danger",Tint.Mint=>"brand",_=>"ink"};
        int motion=f.Phase==TimerPhase.Paused?0:(int)(f.AnimationSeconds*12)%96;
        int progress=(int)Math.Round(f.Progress*640);
        var key=HashCode.Combine(hourglass,f.Phase,look.Color,look.Motion,hourglass?progress:0,
            look.Motion!=Motion.None || hourglass ? motion:0);
        return new(hourglass?43:22,tone,key,(pixels,w,h,scale)=>Paint(pixels,w,h,scale,f,hourglass,look));
    }

    public static string Caption(CountdownFrame f,string custom)=>f.Phase switch
    {
        TimerPhase.Expired=>"时间到",TimerPhase.Paused=>"已暂停",_=>custom
    };

    static void Paint(int[] pixels,int width,int height,double scale,CountdownFrame f,bool glass,CueLook look)
    {
        var shade=look.Color switch {
            Tint.Amber=>Color.FromArgb(255,255,204,117),Tint.Coral=>Color.FromArgb(255,255,145,139),
            Tint.Mint=>Color.FromArgb(255,145,220,199),_=>f.Phase==TimerPhase.Paused?Color.FromArgb(255,188,198,208):Color.FromArgb(255,145,220,199)
        };
        double pulse=look.Motion switch {
            Motion.DoublePulse=>.5-.5*Math.Cos(Math.PI*4*look.Phase),
            Motion.Pulse=>.5-.5*Math.Cos(Math.PI*2*look.Phase),_=>0
        };
        if(look.Color!=Tint.None||look.Motion!=Motion.None)
            Border(pixels,width,height,scale,shade,.19+.55*pulse);
        int depth=Math.Max(1,(int)Math.Round(1.2*scale));
        if(!glass)
        {
            if(look.Color==Tint.None&&look.Motion==Motion.None&&f.Phase!=TimerPhase.Paused)return;
            // Numeric-only still has a small, non-colour-only state glyph.
            for(int y=(int)(27*scale);y<Math.Min(height,50*scale);y++)
                for(int x=(int)(10*scale);x<Math.Min(width,22*scale);x++)
                {
                    double u=x/scale-16,v=y/scale-38;
                    bool pixel=f.Phase==TimerPhase.Paused
                        ? Math.Abs(v)<=6 && (Math.Abs(u-2)<=.9||Math.Abs(u+2)<=.9)
                        : Math.Abs(u)<=.9 && (v>=-6&&v<=2||v>=4.5&&v<=6);
                    if(pixel)Blend(ref pixels[y*width+x],shade,.82);
                }
            return;
        }

        double upper=SandGeometry.UpperHeight(1-f.Progress),lower=SandGeometry.LowerHeight(f.Progress);
        const double top=16,neck=37,bottom=60,cx=25,half=13;
        // Only animate pigment inside the fixed glass. No redraw-driven time or independent animation clock.
        double flow=(f.AnimationSeconds*18)%5;
        for(int y=(int)(14*scale);y<Math.Min(height,62*scale);y++)
            for(int x=(int)(10*scale);x<Math.Min(width,40*scale);x++)
            {
                double xx=x/scale,yy=y/scale,relative=Math.Abs(xx-cx);
                double topWidth=2+11*(neck-yy)/(neck-top),bottomWidth=2+11*(yy-neck)/(bottom-neck);
                double coverage=0;
                bool inUpper=yy>top+2&&yy<neck-.3&&relative<topWidth-1;
                bool inLower=yy>neck+.3&&yy<bottom-2&&relative<bottomWidth-1;
                double upperEdge=neck-(neck-top)*upper,lowerEdge=bottom-(bottom-neck)*lower;
                if(inUpper&&yy>=upperEdge)coverage=.88;
                if(inLower&&yy>=lowerEdge)coverage=.88;
                bool sandMoving=f.Phase is TimerPhase.Counting or TimerPhase.Warning;
                if(sandMoving&&f.Progress>0&&f.Progress<1&&yy>=neck-1&&yy<lowerEdge&&relative<.8
                    && ((yy-neck-flow+10)%5)<2)coverage=Math.Max(coverage,.72);
                if(coverage>0)Blend(ref pixels[y*width+x],shade,coverage*(.78+.22*(look.Motion==Motion.None?1:pulse)));
                const double slant=.95;
                double rail=double.PositiveInfinity;
                if(yy>=top&&yy<=neck)rail=Math.Abs(relative-topWidth)*slant;
                if(yy>neck&&yy<=bottom)rail=Math.Abs(relative-bottomWidth)*slant;
                if(relative<=half+1)rail=Math.Min(rail,Math.Min(Math.Abs(yy-top),Math.Abs(yy-bottom)));
                double ga=Math.Clamp((depth/scale*.53+.65/scale-rail)*scale,0,1);
                if(ga>0)Blend(ref pixels[y*width+x],shade,ga*.78);
            }
    }

    static void Border(int[] pixels,int w,int h,double scale,Color shade,double strength)
    {
        double radius=10*scale,thick=Math.Max(1,scale*.6);
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            if(x>radius&&x<w-radius&&y>radius&&y<h-radius)continue;
            double dx=Math.Abs(x+.5-w*.5)-(w*.5-radius);
            double dy=Math.Abs(y+.5-h*.5)-(h*.5-radius);
            double inside=radius-Math.Sqrt(Math.Max(dx,0)*Math.Max(dx,0)+Math.Max(dy,0)*Math.Max(dy,0))-Math.Min(Math.Max(dx,dy),0);
            if(inside<.15||inside>thick+1)continue;
            double alpha=Math.Clamp(Math.Min(inside,thick+1-inside),0,1)*strength;
            Blend(ref pixels[y*w+x],shade,alpha);
        }
    }
    static void Blend(ref int pixel,Color c,double alpha)
    {
        int a=(int)Math.Round(alpha*255);int remaining=255-a;
        int r=(c.R*a+((pixel>>16)&255)*remaining+127)/255;
        int g=(c.G*a+((pixel>>8)&255)*remaining+127)/255;
        int b=(c.B*a+(pixel&255)*remaining+127)/255;
        int oa=a+((int)((uint)pixel>>24)*remaining+127)/255;
        pixel=(oa<<24)|(r<<16)|(g<<8)|b;
    }
}
