using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseFlick;

public enum HotkeyKind
{
    /// <summary>Hold the right button in a text field.</summary>
    RightHold,
    RightDoubleClick,
    MiddleHold,
    CtrlRightClick,

    /// <summary>Hold left, then right-click. Rarely used by other apps.</summary>
    LeftRightChord,

    /// <summary>Four left clicks in a row.</summary>
    LeftQuadrupleClick,
}

public enum CloseHotkeyKind
{
    LeftRightChord,
    RightHold,
    LeftQuadrupleClick,
    None,
}

public enum BoardPositionKind
{
    /// <summary>Above the blinking text caret.</summary>
    AboveTextCaret,
    AboveMouseCursor,
    BelowMouseCursor,
}

public sealed class AppSettings
{
    public string ThemeName { get; set; } = Themes.DefaultName;
    public HotkeyKind Hotkey { get; set; } = HotkeyKind.LeftRightChord;
    public CloseHotkeyKind CloseHotkey { get; set; } = CloseHotkeyKind.LeftRightChord;
    public BoardPositionKind BoardPosition { get; set; } = BoardPositionKind.AboveMouseCursor;

    /// <summary>Seconds the button must be held before the board appears.</summary>
    public double HoldSeconds { get; set; } = 0.3;

    public double BoardWidth { get; set; } = 460;
    public double BoardHeight { get; set; } = 300;

    /// <summary>Drag distance (% of one key) before a flick counts.</summary>
    public double FlickDistance { get; set; } = 30;

    /// <summary>Input click sound choice (see ClickSound.Choices).</summary>
    public string SoundChoice { get; set; } = ClickSound.Flick;

    /// <summary>Legacy on/off flag, migrated into SoundChoice.</summary>
    public bool SoundEnabled { get; set; } = true;
    public bool WheelCaretBoardOnly { get; set; } = false;
    public bool PreserveAspectRatio { get; set; } = true;
    public bool EdgeResizeEnabled { get; set; } = false;
    public bool AlphabetAlwaysHalfwidth { get; set; } = true;
    public bool ModeFlickRight { get; set; } = true;

    /// <summary>Turn the IME on when the board appears (restored on close).</summary>
    public bool ImeAutoOn { get; set; } = true;

    [JsonIgnore]
    public static string SettingsDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MouseFlick");

    [JsonIgnore]
    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public AppSettings Clone() => new()
    {
        ThemeName = ThemeName,
        Hotkey = Hotkey,
        CloseHotkey = CloseHotkey,
        BoardPosition = BoardPosition,
        HoldSeconds = HoldSeconds,
        BoardWidth = BoardWidth,
        BoardHeight = BoardHeight,
        FlickDistance = FlickDistance,
        SoundChoice = SoundChoice,
        SoundEnabled = SoundEnabled,
        WheelCaretBoardOnly = WheelCaretBoardOnly,
        PreserveAspectRatio = PreserveAspectRatio,
        EdgeResizeEnabled = EdgeResizeEnabled,
        AlphabetAlwaysHalfwidth = AlphabetAlwaysHalfwidth,
        ModeFlickRight = ModeFlickRight,
        ImeAutoOn = ImeAutoOn,
    };

    public void Normalize()
    {
        HoldSeconds = Math.Clamp(HoldSeconds, 0.15, 1.0);
        BoardWidth = Math.Clamp(BoardWidth, 230, 770);
        BoardHeight = Math.Clamp(BoardHeight, 150, 500);
        FlickDistance = Math.Clamp(FlickDistance, 10, 60);
        if (ThemeName == "モノクロ")
            ThemeName = "ブラック";
        if (Themes.ByName(ThemeName) is null)
            ThemeName = Themes.DefaultName;
        if (!SoundEnabled)
            SoundChoice = ClickSound.None;
        if (Array.IndexOf(ClickSound.Choices, SoundChoice) < 0)
            SoundChoice = ClickSound.Flick;
        SoundEnabled = SoundChoice != ClickSound.None;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings is not null)
                {
                    settings.Normalize();
                    return settings;
                }
            }
        }
        catch
        {
            // A broken settings file must never stop the app from starting.
        }

        return new AppSettings();
    }

    public void Save()
    {
        Normalize();
        Directory.CreateDirectory(SettingsDirectory);
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };
}
