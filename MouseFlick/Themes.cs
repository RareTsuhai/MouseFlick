using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace MouseFlick;

/// <summary>Board colour scheme. Three simple, stylish themes.</summary>
public sealed record BoardTheme(
    string Name,
    Color Background,
    Color Key,
    Color KeyPressed,
    Color ModeKey,
    Color ModeKeyActive,
    Color Text,
    Color SubText,
    Color Accent,
    Color Border,
    Color? AccentText = null)
{
    public SolidColorBrush BackgroundBrush => new(Background);
    public SolidColorBrush KeyBrush => new(Key);
    public SolidColorBrush KeyPressedBrush => new(KeyPressed);
    public SolidColorBrush ModeKeyBrush => new(ModeKey);
    public SolidColorBrush ModeKeyActiveBrush => new(ModeKeyActive);
    public SolidColorBrush TextBrush => new(Text);
    public SolidColorBrush SubTextBrush => new(SubText);
    public SolidColorBrush AccentBrush => new(Accent);
    public SolidColorBrush AccentTextBrush =>
        new(AccentText ?? Color.FromRgb(0xFF, 0xFF, 0xFF));
    public SolidColorBrush BorderBrush => new(Border);
}

public static class Themes
{
    public const string DefaultName = "ミッドナイト";

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static IReadOnlyList<BoardTheme> All { get; } = new[]
    {
        // Near-black board with soft grey keys, like the familiar phone board.
        new BoardTheme(
            Name: "ミッドナイト",
            Background: C("#16181D"),
            Key: C("#3A3D45"),
            KeyPressed: C("#565B68"),
            ModeKey: C("#262932"),
            ModeKeyActive: C("#4A505F"),
            Text: C("#F2F3F5"),
            SubText: C("#A7ACB8"),
            Accent: C("#7CC7FF"),
            Border: C("#000000")),

        // Warm paper white with ink text; quiet and bright.
        new BoardTheme(
            Name: "ポーセリン",
            Background: C("#F4F1EA"),
            Key: C("#FFFFFF"),
            KeyPressed: C("#E7E0D2"),
            ModeKey: C("#E9E3D6"),
            ModeKeyActive: C("#D8CFBB"),
            Text: C("#2B2925"),
            SubText: C("#8A8474"),
            Accent: C("#C46A3A"),
            Border: C("#D9D2C2")),

        // Deep indigo with a pale cyan accent; calm at night.
        new BoardTheme(
            Name: "インディゴ",
            Background: C("#1B2340"),
            Key: C("#2C3763"),
            KeyPressed: C("#3E4C85"),
            ModeKey: C("#232D52"),
            ModeKeyActive: C("#46579B"),
            Text: C("#EEF1FF"),
            SubText: C("#A9B4DE"),
            Accent: C("#8FE3D4"),
            Border: C("#121830")),

        // Pale pink board with plum text.
        new BoardTheme(
            Name: "さくら",
            Background: C("#F7E8EC"),
            Key: C("#FFFFFF"),
            KeyPressed: C("#F3D3DC"),
            ModeKey: C("#EFD9E0"),
            ModeKeyActive: C("#E3B7C4"),
            Text: C("#4A2B36"),
            SubText: C("#9A7382"),
            Accent: C("#D9577B"),
            Border: C("#E8CBD4")),

        // Deep green with warm cream text.
        new BoardTheme(
            Name: "フォレスト",
            Background: C("#16241C"),
            Key: C("#26392E"),
            KeyPressed: C("#385242"),
            ModeKey: C("#1D2F24"),
            ModeKeyActive: C("#40604C"),
            Text: C("#EDF3E9"),
            SubText: C("#A9BFA9"),
            Accent: C("#E8C87A"),
            Border: C("#0D1711")),

        // Dusk orange-brown with amber accent.
        new BoardTheme(
            Name: "サンセット",
            Background: C("#2A1D18"),
            Key: C("#43302A"),
            KeyPressed: C("#5C4238"),
            ModeKey: C("#35241E"),
            ModeKeyActive: C("#6B4A3C"),
            Text: C("#F7EDE4"),
            SubText: C("#C4A894"),
            Accent: C("#FFB35C"),
            Border: C("#1C120E")),

        // Pure monochrome, black and white only.
        new BoardTheme(
            Name: "ブラック",
            Background: C("#000000"),
            Key: C("#1C1C1C"),
            KeyPressed: C("#383838"),
            ModeKey: C("#101010"),
            ModeKeyActive: C("#2E2E2E"),
            Text: C("#FFFFFF"),
            SubText: C("#AAAAAA"),
            Accent: C("#FFFFFF"),
            Border: C("#000000"),
            AccentText: C("#000000")),

        // Pure white board with black text; pressed cell inverts.
        new BoardTheme(
            Name: "ホワイト",
            Background: C("#FFFFFF"),
            Key: C("#F2F2F2"),
            KeyPressed: C("#E2E2E2"),
            ModeKey: C("#EAEAEA"),
            ModeKeyActive: C("#D4D4D4"),
            Text: C("#000000"),
            SubText: C("#666666"),
            Accent: C("#000000"),
            Border: C("#CCCCCC"),
            AccentText: C("#FFFFFF")),
    };

    public static BoardTheme? ByName(string? name)
        => All.FirstOrDefault(t => t.Name == name);

    public static BoardTheme Resolve(string? name)
        => ByName(name == "モノクロ" ? "ブラック" : name) ?? All[0];
}
