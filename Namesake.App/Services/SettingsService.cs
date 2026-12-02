using System.Text.Json;
using Windows.Storage;

namespace Namesake.App.Services;

/// <summary>Everything the user can tune, serialized to settings.json in the app's local folder.</summary>
public sealed class AppSettings
{
    /// <summary>Folder screenshots land in. Default: Pictures\Namesake.</summary>
    public string SaveFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Namesake");

    /// <summary>Copy every capture to the clipboard the moment it is taken.</summary>
    public bool AutoCopy { get; set; } = true;

    /// <summary>Show the post-capture card after every shot.</summary>
    public bool ShowCard { get; set; } = true;

    /// <summary>Naming style: clean subject or date-first.</summary>
    public Namesake.Core.NamingStyle NamingStyle { get; set; } = Namesake.Core.NamingStyle.Clean;

    /// <summary>Read text off captures with Windows OCR for naming. On-device, free.</summary>
    public bool OcrNaming { get; set; } = true;

    /// <summary>AI clever naming with the user's own key. Off until a key is set AND this is on.</summary>
    public bool AiNamingEnabled { get; set; }

    /// <summary>openai | anthropic | gemini</summary>
    public string AiProvider { get; set; } = "openai";

    /// <summary>Model id, provider-specific. Empty = provider default.</summary>
    public string AiModel { get; set; } = "";

    /// <summary>Send the image itself (better names) instead of just the OCR text (more private).</summary>
    public bool AiSendImage { get; set; } = true;

    // Hotkeys, stored as modifiers+vk so they can be remapped later.
    public uint AreaHotkeyModifiers { get; set; } = Native.NativeMethods.MOD_CONTROL | Native.NativeMethods.MOD_SHIFT;
    public uint AreaHotkeyKey { get; set; } = 0x32; // '2'
    public uint FullHotkeyModifiers { get; set; } = Native.NativeMethods.MOD_CONTROL | Native.NativeMethods.MOD_SHIFT;
    public uint FullHotkeyKey { get; set; } = 0x31; // '1'
}

/// <summary>Loads and saves settings; a single instance shared across the app.</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static SettingsService Instance { get; } = new();

    public AppSettings Current { get; private set; } = new();

    private static string SettingsPath =>
        Path.Combine(ApplicationData.Current.LocalFolder.Path, "settings.json");

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (loaded != null) Current = loaded;
            }
        }
        catch
        {
            // A corrupt settings file should never cost the user their captures; start fresh.
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current, Json));
        }
        catch
        {
            // Settings are nice-to-have; never crash a capture over them.
        }
    }
}
