namespace SlideClock;

/// Fill level follows the area inside each tapered glass bulb, not a linear height guess.
internal static class SandGeometry
{
    const double Neck=2,Rim=13;
    public static double UpperHeight(double volume)
    {
        double a=Rim-Neck;
        return (Math.Sqrt(Neck*Neck+a*(Rim+Neck)*Math.Clamp(volume,0,1))-Neck)/a;
    }
    public static double LowerHeight(double volume)
    {
        double a=Rim-Neck;
        return (Rim-Math.Sqrt(Rim*Rim-a*(Rim+Neck)*Math.Clamp(volume,0,1)))/a;
    }
    public static double UpperVolume(double height){height=Math.Clamp(height,0,1);return (2*Neck*height+(Rim-Neck)*height*height)/(Rim+Neck);}
    public static double LowerVolume(double height){height=Math.Clamp(height,0,1);return (2*Rim*height-(Rim-Neck)*height*height)/(Rim+Neck);}
}
