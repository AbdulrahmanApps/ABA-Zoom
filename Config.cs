using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using Microsoft.Win32;

namespace ABAZoom;

public class Config
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "mouse";
    [JsonPropertyName("vk")] public int Vk { get; set; }
    /// <summary>0 left, 1 right, 2 middle, 3 and 4 the side buttons.</summary>
    [JsonPropertyName("button")] public int Button { get; set; } = 2;
    [JsonPropertyName("mode")] public string Mode { get; set; } = "hold";
    [JsonPropertyName("zoom")] public double Zoom { get; set; } = 2.5;
    [JsonPropertyName("size")] public int Size { get; set; } = 340;
    [JsonPropertyName("circle")] public bool Circle { get; set; } = true;
    [JsonPropertyName("startup")] public bool Startup { get; set; }
    [JsonPropertyName("seen")] public bool Seen { get; set; }
    /// <summary>How much the zoom window steadies the pointer: off, normal or strong.</summary>
    [JsonPropertyName("smoothing")] public string Smoothing { get; set; } = "normal";
    /// <summary>Whether the scroll wheel changes the zoom while it is open.</summary>
    [JsonPropertyName("wheel")] public bool Wheel { get; set; } = true;

    [JsonIgnore] public bool Hold => Mode != "toggle";
    [JsonIgnore] public string TriggerName => Kind == "mouse" ? MouseName(Button) : KeyName(Vk);

    public Config Fix()
    {
        if (Kind != "key" && Kind != "mouse") Kind = "mouse";
        if (Kind == "key" && (Vk <= 0 || Vk > 255 || Vk == 0x1B)) Kind = "mouse";
        if (Button is < 0 or > 4) Button = 2;
        if (Mode != "toggle") Mode = "hold";
        if (!(Zoom >= 1.5 && Zoom <= 8)) Zoom = 2.5;
        Size = Math.Clamp(Size, 200, 640);
        if (Smoothing != "off" && Smoothing != "strong") Smoothing = "normal";
        return this;
    }

    public static string MouseName(int button) => button switch
    {
        0 => "Left mouse button", 1 => "Right mouse button", 2 => "Middle mouse button", 3 => "Mouse button 4", _ => "Mouse button 5"
    };

    public static string KeyName(int vk) => vk switch
    {
        0x08 => "Backspace", 0x0D => "Enter", 0x14 => "Caps Lock", 0x20 => "Space", 0x21 => "Page Up", 0x22 => "Page Down",
        0x10 or 0xA0 => "Left Shift", 0xA1 => "Right Shift", 0x11 or 0xA2 => "Left Ctrl", 0xA3 => "Right Ctrl",
        0x12 or 0xA4 => "Left Alt", 0xA5 => "Right Alt", 0x5B => "Left Windows", 0x5C => "Right Windows",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        _ => KeyInterop.KeyFromVirtualKey(vk) is var k && k != Key.None ? k.ToString() : $"Key {vk}"
    };

    // ---------- Storage: a file next to the exe, so the app stays portable ----------

    static string ExeFolder => Environment.GetEnvironmentVariable("ABA_DATA_DIR") ?? Path.GetDirectoryName(Environment.ProcessPath)!;
    static string Fallback => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ABA Zoom");

    public static Config Load()
    {
        var places = new List<string> { Path.Combine(ExeFolder, "abazoom.json") };
        if (Environment.GetEnvironmentVariable("ABA_DATA_DIR") == null) places.Add(Path.Combine(Fallback, "abazoom.json"));
        // The newest file wins, in case the exe folder became read-only.
        foreach (var file in places.Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try { return (JsonSerializer.Deserialize<Config>(File.ReadAllText(file)) ?? new Config()).Fix(); }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return new Config();
    }

    public bool Save()
    {
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        foreach (var dir in new[] { ExeFolder, Fallback })
        {
            try { Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "abazoom.json"), json); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }
}

public static class StartWithWindows
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "ABA ZOOM";

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        foreach (var old in new[] { "Loupe", "ABC Zoom" }) key.DeleteValue(old, false);
        if (on) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(Name, false);
    }

    public static bool IsSet()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) != null;
    }
}

public enum ZoomAction { Show, Hide, Toggle, Bound, RecordCancelled, ZoomIn, ZoomOut }

/// <summary>Decides what a key or mouse button does. Returns true when the input must not reach other apps.</summary>
public class TriggerLogic(Func<Config> config, Func<bool> zoomVisible, Action<ZoomAction> act)
{
    const int Escape = 0x1B;
    // Buttons whose press we took, so the release is taken too. True means it was the zoom button.
    readonly Dictionary<(bool Mouse, int Code), bool> held = new();
    public bool Recording { get; set; }

    /// <summary>The scroll wheel changes the zoom while it is open, and is then kept from other apps.</summary>
    public bool Scroll(int delta, bool overOwnWindow)
    {
        if (delta == 0 || overOwnWindow || Recording || !config().Wheel || !zoomVisible()) return false;
        act(delta > 0 ? ZoomAction.ZoomIn : ZoomAction.ZoomOut);
        return true;
    }

    public bool Handle(bool mouse, int code, bool down, bool overOwnWindow)
    {
        var id = (mouse, code);
        if (!down)
        {
            if (!held.Remove(id, out var wasTrigger)) return false;
            if (wasTrigger && config().Hold) act(ZoomAction.Hide);
            return true;
        }
        if (held.ContainsKey(id))
        {
            if (!mouse) return true;   // keyboard auto-repeat
            held.Remove(id);           // a mouse release was missed
        }
        var c = config();
        if (Recording)
        {
            if (mouse && code == 0 && overOwnWindow) return false;
            Recording = false;
            held[id] = false;
            if (!mouse && code == Escape) { act(ZoomAction.RecordCancelled); return true; }
            if (mouse) { c.Kind = "mouse"; c.Button = code; }
            else { c.Kind = "key"; c.Vk = code; }
            act(ZoomAction.Bound);
            return true;
        }
        if (!mouse && code == Escape)
        {
            if (!zoomVisible()) return false;
            held[id] = false;
            act(ZoomAction.Hide);
            return true;
        }
        if (mouse && overOwnWindow) return false;
        bool match = mouse ? c.Kind == "mouse" && c.Button == code : c.Kind == "key" && c.Vk == code;
        if (!match) return false;
        held[id] = true;
        act(c.Hold ? ZoomAction.Show : ZoomAction.Toggle);
        return true;
    }
}
