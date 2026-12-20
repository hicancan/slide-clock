using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Linen.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace SlideClock;

/// Stores remote-free, validated WAV copies in this device's SlideClock profile.
/// The timing configuration carries a name or an opaque asset key, never the source path.
internal sealed class LocalSoundLibrary
{
    const string Tone = "tone";
    const int MaxNameLength = 35;
    static readonly (string Key, string Name)[] Presets =
    [
        ("start.wav", "开始语音"),
        ("warning-30.wav", "还剩 30 秒语音"),
        ("end.wav", "到时语音"),
    ];
    sealed record Clip(string Key, string Name, double Seconds, bool IsLocal);
    readonly string profile, folder;
    bool choosing;
    public LocalSoundLibrary(string profile)
    {
        this.profile = profile;
        folder = Path.Combine(profile, "sounds");
    }
    readonly ConcurrentDictionary<string, Clip> cache = new(StringComparer.Ordinal);

    public string Label(string key) => Describe(key).Name;
    public double Duration(string key) => Describe(key).Seconds;

    public string PathFor(string key)
    {
        if (Presets.Any(p => p.Key == key)) return Path.Combine(profile, key);
        return IsImported(key) ? Path.Combine(folder, key.ToLowerInvariant()) : "";
    }

    Clip Describe(string key) => cache.GetOrAdd(key, Measure);

    Clip Measure(string key)
    {
        if (key.Length == 0) return new(key, "无声音", 0, false);
        if (key == Tone) return new(key, "提示铃", ReminderTone.Seconds(TimerCue.Warning), false);
        string path = PathFor(key);
        string problem = "无法读取";
        if (path.Length > 0 && IsLocalOrdinaryPath(path, leafMayNotExist: true))
        {
            var wave = CueAudio.LoadWarning(path);
            if (wave.Bytes is { } data)
            {
                var preset = Presets.FirstOrDefault(p => p.Key == key).Name;
                return new(key, preset ?? ReadName(path), MeasureValidatedWave(data), true);
            }
            problem = wave.Status switch { "missing" => "缺失", "invalid" => "已损坏或格式不支持", _ => problem };
        }
        if (key is CueAudio.WarningFile or CueAudio.EndFile)
            return new(key, $"提示铃（本机语音{problem}）", ReminderTone.Seconds(key==CueAudio.EndFile?TimerCue.End:TimerCue.Warning), false);
        string media = key == CueAudio.StartFile ? "语音" : "音频";
        return new(key, $"本机{media}{problem}（不播放）", 0, false);
    }

    static bool IsImported(string? key) => key is { Length: 68 } && ReminderTimeline.SoundKey(key);

    static bool IsLocalOrdinaryPath(string path, bool leafMayNotExist = false)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (root == null || full[root.Length..].Contains(':')) return false;
            var drive = new DriveInfo(root);
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram)) return false;
            for (string? current = full; current != null; current = Path.GetDirectoryName(current))
            {
                try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false; }
                catch (Exception e) when (leafMayNotExist && (e is FileNotFoundException or DirectoryNotFoundException)) {}
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    static string ReadName(string wavePath)
    {
        try
        {
            var labelPath = Path.ChangeExtension(wavePath, ".txt");
            if (IsLocalOrdinaryPath(labelPath) && new FileInfo(labelPath).Length <= 512)
                return CleanName(File.ReadAllText(labelPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {}
        return "已导入的音频";
    }

    static string CleanName(string raw)
    {
        string clean = new string(raw.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) is not
            (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)).ToArray()).Trim();
        var offsets = StringInfo.ParseCombiningCharacters(clean);
        if (offsets.Length > MaxNameLength) clean = clean[..offsets[MaxNameLength]];
        return clean.Length == 0 ? "已导入的音频" : clean;
    }

    static double MeasureValidatedWave(ReadOnlySpan<byte> data)
    {
        uint byteRate = 0, sampleBytes = 0;
        for (int at = 12; at < data.Length;)
        {
            var tag = data.Slice(at, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 4)..]);
            at += 8;
            if (tag.SequenceEqual("fmt "u8)) byteRate = BinaryPrimitives.ReadUInt32LittleEndian(data[(at + 8)..]);
            else if (tag.SequenceEqual("data"u8)) sampleBytes = size;
            at += (int)(size + (size & 1));
        }
        return byteRate == 0 ? 0 : sampleBytes / (double)byteRate;
    }

    Clip[] Discover()
    {
        cache.Clear();
        List<Clip> local = [];
        try
        {
            if (IsLocalOrdinaryPath(folder))
            {
                foreach (var path in Directory.EnumerateFiles(folder, "*.wav"))
                {
                    string key = Path.GetFileName(path);
                    if (IsImported(key) && Describe(key) is { IsLocal: true } clip) local.Add(clip);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {}
        return [Describe(""), Describe(Tone), ..Presets.Select(p => Describe(p.Key)).Where(c => c.IsLocal),
            ..local.OrderBy(c => c.Name, StringComparer.CurrentCulture).ThenBy(c => c.Key, StringComparer.Ordinal)];
    }

    (Clip? Clip, string? Error) Import(string path)
    {
        try
        {
            if (!IsLocalOrdinaryPath(path)) return (null, "请选择本机磁盘中的 WAV 文件。");
            var input = CueAudio.LoadWarning(path).Bytes;
            if (input is null) return (null, "需要 5 秒以内、2 MB 以下的 PCM WAV。");
            string key = Convert.ToHexStringLower(SHA256.HashData(input)) + ".wav";
            string target = PathFor(key);
            if (!IsLocalOrdinaryPath(target, leafMayNotExist: true)) return (null, "无法写入本机音频库。");
            Directory.CreateDirectory(folder);
            if (!IsLocalOrdinaryPath(target, leafMayNotExist: true)) return (null, "无法写入本机音频库。");
            var staging = target + "." + Guid.NewGuid().ToString("N") + ".pending";
            try
            {
                using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    file.Write(input);
                File.Move(staging, target, overwrite: true);
            }
            finally
            {
                try { File.Delete(staging); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) {}
            }

            string labelPath = Path.ChangeExtension(target, ".txt");
            string name = CleanName(Path.GetFileNameWithoutExtension(path));
            if (!File.Exists(labelPath) && IsLocalOrdinaryPath(labelPath, leafMayNotExist: true))
            {
                // The display name is optional; the user can still select the imported audio if saving it fails.
                try
                {
                    using var label = new StreamWriter(new FileStream(labelPath, FileMode.CreateNew, FileAccess.Write));
                    label.Write(name);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) {}
            }
            cache.TryRemove(key, out _);
            return (Describe(key), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return (null, "没能导入这段音频，请重试。"); }
    }

    public async Task<string?> Choose(XamlRoot root, nint hwnd, string current, Func<bool> isBusy,
        Action<string> preview, Action stopPreview, Func<bool>? soundEnabled = null)
    {
        if (isBusy() || choosing) return null;
        choosing = true;
        try { return await ShowChooser(root, hwnd, current, isBusy, preview, stopPreview, soundEnabled ?? (() => true)); }
        finally { choosing = false; }
    }

    async Task<string?> ShowChooser(XamlRoot root, nint hwnd, string current, Func<bool> isBusy,
        Action<string> preview, Action stopPreview, Func<bool> soundEnabled)
    {
        var rows = (await Task.Run(Discover)).ToList();
        if (isBusy()) return null;
        var currentClip = rows.Find(c => string.Equals(c.Key, current, StringComparison.Ordinal));
        string? selection = currentClip?.Key;
        var list = new StackPanel { Spacing = 3 };
        var status = Kit.Text("", Role.Caption, "muted", wrap: true);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var import = new Button { Content = "导入音频…", HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetAutomationId(import, "ImportSound");
        var scroll = new ScrollViewer
        {
            Content = list, MaxHeight = Math.Clamp(root.Size.Height - 212, 100, 300),
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = "选择声音", PrimaryButtonText = "使用这个声音", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            Content = Kit.Column(10, scroll, import, status),
        };
        AutomationProperties.SetAutomationId(dialog, "ChooseReminderSound");

        string group = "sound_" + Guid.NewGuid().ToString("N");
        bool loading = false, open = true, previewing = false;
        var previewButtons = new List<(Button Button, Border HitArea)>();
        void StopPreview()
        {
            if (!previewing) return;
            previewing = false;
            stopPreview();
        }
        void SetStatus(string? text)
        {
            status.Text = text ?? "";
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        void UpdateButtons()
        {
            var busy = isBusy();
            var muted = !soundEnabled();
            if (busy || muted) StopPreview();
            dialog.IsPrimaryButtonEnabled = !busy && !loading && selection != null;
            import.IsEnabled = !busy && !loading;
            foreach (var (button, hitArea) in previewButtons)
            {
                button.IsEnabled = !busy && !loading && !muted;
                string? tip = muted ? "本机声音已关闭" : null;
                if (!Equals(ToolTipService.GetToolTip(hitArea), tip))
                {
                    ToolTipService.SetToolTip(hitArea, tip);
                    AutomationProperties.SetHelpText(button, tip ?? "");
                }
            }
        }
        void DrawRows()
        {
            list.Children.Clear();
            previewButtons.Clear();
            foreach (var clip in rows)
            {
                var name = Kit.Text(clip.Name, Role.Label, wrap: true);
                var label = clip.IsLocal
                    ? Kit.Column(2, name, Kit.Text(
                        "本机音频 · 约 " + Math.Max(1, Math.Round(clip.Seconds)).ToString("0", CultureInfo.CurrentCulture) + " 秒",
                        Role.Caption, "muted"))
                    : (FrameworkElement)name;
                var choice = new RadioButton
                {
                    GroupName = group, Content = label, IsChecked = clip.Key == selection, MinWidth = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(choice, clip.Name);
                choice.Checked += (_, _) =>
                {
                    selection = clip.Key;
                    SetStatus(null);
                    UpdateButtons();
                };
                var row = new Grid { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(choice);
                if (clip.Seconds > 0)
                {
                    var hear = new Button { Content = "试听", VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(hear, "试听 " + clip.Name);
                    hear.Click += (_, _) =>
                    {
                        if (loading || isBusy() || !soundEnabled()) return;
                        StopPreview();
                        previewing = true;
                        preview(clip.Key);
                    };
                    // Keep the hover target enabled while the contained button is disabled.
                    var hitArea = new Border { Child = hear, Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                        VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(hitArea, 1);
                    row.Children.Add(hitArea);
                    previewButtons.Add((hear, hitArea));
                }
                list.Children.Add(row);
            }
            UpdateButtons();
        }

        DrawRows();
        SetStatus(currentClip != null || current.Length == 0 ? null : "当前：" + Describe(current).Name);
        import.Click += async (_, _) =>
        {
            if (loading || isBusy()) return;
            StopPreview();
            loading = true;
            SetStatus(null);
            UpdateButtons();
            try
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                picker.FileTypeFilter.Add(".wav");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                var file = await picker.PickSingleFileAsync();
                if (file is null || !open || isBusy()) return;
                string source = file.Path;
                var (clip, error) = await Task.Run(() => Import(source));
                if (!open) return;
                if (clip is not { IsLocal: true }) { SetStatus(error ?? "没能导入这段音频。"); return; }
                rows.RemoveAll(c => c.Key == clip.Key);
                rows.Add(clip);
                selection = clip.Key;
                DrawRows();
                SetStatus(null);
                scroll.ChangeView(null, scroll.ScrollableHeight, null, disableAnimation: true);
            }
            catch (Exception) { if (open) SetStatus("没能打开音频文件，请重试。"); }
            finally
            {
                loading = false;
                if (open) UpdateButtons();
            }
        };
        var stateCheck = list.DispatcherQueue.CreateTimer();
        stateCheck.Interval = TimeSpan.FromMilliseconds(180);
        stateCheck.Tick += (_, _) => UpdateButtons();
        stateCheck.Start();
        try
        {
            var result = await dialog.ShowAsync();
            return result == ContentDialogResult.Primary && !isBusy() && !loading ? selection : null;
        }
        finally
        {
            open = false;
            stateCheck.Stop();
            StopPreview();
        }
    }
}
