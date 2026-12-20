using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SlideClock;

[JsonConverter(typeof(JsonStringEnumConverter<AtZeroBehavior>))]
internal enum AtZeroBehavior { Continue, ExitSlideShow }

internal sealed record Preferences(int Seconds=180,int Warning=30,int Opacity=85,string Monitor="",bool OnlyPlayback=false,
    bool ShowHourglass=true,string HudCaption="剩余时间",bool SoundEnabled=false,string? DisplayMode=null,
    string[]? SelectedDisplayIds=null,ReminderTimeline? Timeline=null,AtZeroBehavior OnZero=AtZeroBehavior.Continue)
{
    public const int MinSeconds=1,MaxSeconds=7200,CaptionLimit=12;
    public static Preferences FactoryDefaults()=>new(SoundEnabled:true,DisplayMode:"all",SelectedDisplayIds:[],
        Timeline:ReminderTimeline.Default(),OnZero:AtZeroBehavior.ExitSlideShow);
    [JsonIgnore] public ReminderTimeline Reminders=>Timeline??ReminderTimeline.Default(Warning);
    // Existing profiles had no persisted exit rule: never turn on automatic exit silently during migration.
    // A new install, or explicitly restoring the debate defaults, is different from an old profile.
    public static Preferences Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        if(doc.RootElement.ValueKind!=JsonValueKind.Object)throw new JsonException("Invalid settings");
        var p=JsonSerializer.Deserialize<Preferences>(json)??throw new JsonException("Empty settings");
        return p with
        {
            Seconds=Math.Clamp(p.Seconds,MinSeconds,MaxSeconds),Warning=Math.Clamp(p.Warning,0,MaxSeconds-1),
            Opacity=Math.Clamp(p.Opacity,20,100),Monitor=p.Monitor??"",HudCaption=CleanCaption(p.HudCaption),
            DisplayMode=p.DisplayMode is "custom" or "playback" or "all"?p.DisplayMode:p.OnlyPlayback?"playback":"all",
            SelectedDisplayIds=(p.SelectedDisplayIds??[]).Where(id=>id!=null&&id.Length==64&&id.All(Uri.IsHexDigit))
                .Select(id=>id.ToUpperInvariant()).Distinct(StringComparer.Ordinal).Take(32).ToArray(),
            Timeline=p.Timeline?.Valid()==true?p.Timeline:null,
            OnZero=Enum.IsDefined(p.OnZero)?p.OnZero:AtZeroBehavior.Continue
        };
    }
    public static string CleanCaption(string? text)
    {
        var line=new string((text??"剩余时间").Replace('\r',' ').Replace('\n',' ').Where(ch=>!char.IsControl(ch)).ToArray()).Trim();
        var parts=StringInfo.ParseCombiningCharacters(line);
        return parts.Length<=CaptionLimit?line:line[..parts[CaptionLimit]];
    }
}
