using System;
using System.Collections.Generic;
namespace MouseFlick.Core;

public enum BoardMode
{
    Kana,
    Alphabet,
    Symbols,
}

public enum FlickDirection
{
    Center,
    Left,
    Up,
    Right,
    Down,
}

public enum KeyAction
{
    None,
    Text,
    Kana,
    Backspace,
    Space,
    Enter,
    SwitchKana,
    SwitchAlphabet,
    SwitchSymbols,
    ToggleCase,
    DakutenCycle,
    DragHandle,
    Function,
}

/// <summary>One cell of the board. Flick values are keyed by direction.</summary>
public sealed class KeyDef
{
    public required string Label { get; init; }
    public string? SubLabel { get; init; }
    public KeyAction Action { get; init; } = KeyAction.Text;
    public int Row { get; init; }
    public int Column { get; init; }
    public int RowSpan { get; init; } = 1;
    public bool IsModeKey { get; init; }
    public IReadOnlyDictionary<FlickDirection, string> Values { get; init; }
        = new Dictionary<FlickDirection, string>();

    public bool HasFlick => Values.Count > 1;

    public string? ValueFor(FlickDirection direction)
        => Values.TryGetValue(direction, out var value) ? value : null;
}

public static class FlickDirectionResolver
{
    /// <summary>
    /// Center when the drag is shorter than the thresholds,
    /// otherwise the dominant axis wins. Screen coordinates: y grows downward.
    /// </summary>
    public static FlickDirection Resolve(
        double dx, double dy, double thresholdX, double thresholdY)
    {
        if (Math.Abs(dx) < thresholdX && Math.Abs(dy) < thresholdY)
            return FlickDirection.Center;

        if (Math.Abs(dx) / thresholdX >= Math.Abs(dy) / thresholdY)
            return dx < 0 ? FlickDirection.Left : FlickDirection.Right;

        return dy < 0 ? FlickDirection.Up : FlickDirection.Down;
    }
}

public static class KanaConvert
{
    public static string ToKatakana(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (chars[i] is >= 'ぁ' and <= 'ゖ')
                chars[i] = (char)(chars[i] + 0x60);
        return new string(chars);
    }
}

public static class KanaRomaji
{
    private static readonly Dictionary<string, string> Map = new()
    {
        ["あ"] = "a", ["い"] = "i", ["う"] = "u", ["え"] = "e", ["お"] = "o",
        ["ぁ"] = "xa", ["ぃ"] = "xi", ["ぅ"] = "xu", ["ぇ"] = "xe", ["ぉ"] = "xo",
        ["ゔ"] = "vu",
        ["か"] = "ka", ["き"] = "ki", ["く"] = "ku", ["け"] = "ke", ["こ"] = "ko",
        ["が"] = "ga", ["ぎ"] = "gi", ["ぐ"] = "gu", ["げ"] = "ge", ["ご"] = "go",
        ["さ"] = "sa", ["し"] = "shi", ["す"] = "su", ["せ"] = "se", ["そ"] = "so",
        ["ざ"] = "za", ["じ"] = "ji", ["ず"] = "zu", ["ぜ"] = "ze", ["ぞ"] = "zo",
        ["た"] = "ta", ["ち"] = "chi", ["つ"] = "tsu", ["て"] = "te", ["と"] = "to",
        ["だ"] = "da", ["ぢ"] = "di", ["づ"] = "du", ["で"] = "de", ["ど"] = "do",
        ["っ"] = "xtu",
        ["な"] = "na", ["に"] = "ni", ["ぬ"] = "nu", ["ね"] = "ne", ["の"] = "no",
        ["は"] = "ha", ["ひ"] = "hi", ["ふ"] = "fu", ["へ"] = "he", ["ほ"] = "ho",
        ["ば"] = "ba", ["び"] = "bi", ["ぶ"] = "bu", ["べ"] = "be", ["ぼ"] = "bo",
        ["ぱ"] = "pa", ["ぴ"] = "pi", ["ぷ"] = "pu", ["ぺ"] = "pe", ["ぽ"] = "po",
        ["ま"] = "ma", ["み"] = "mi", ["む"] = "mu", ["め"] = "me", ["も"] = "mo",
        ["や"] = "ya", ["ゆ"] = "yu", ["よ"] = "yo",
        ["ゃ"] = "xya", ["ゅ"] = "xyu", ["ょ"] = "xyo",
        ["ら"] = "ra", ["り"] = "ri", ["る"] = "ru", ["れ"] = "re", ["ろ"] = "ro",
        ["わ"] = "wa", ["を"] = "wo", ["ん"] = "nn", ["ゎ"] = "xwa",
    };

    public static bool TryGetRomaji(string kana, out string romaji)
        => Map.TryGetValue(kana, out romaji!);

    public static bool IsKana(string text) => Map.ContainsKey(text);
}

/// <summary>
/// The ゛゜小 key: pressing it cycles the last kana through
/// dakuten / handakuten / small forms, like the iPhone board.
/// </summary>
public static class DakutenCycle
{
    private static readonly string[][] Cycles =
    {
        new[] { "あ", "ぁ" }, new[] { "い", "ぃ" }, new[] { "う", "ぅ", "ゔ" },
        new[] { "え", "ぇ" }, new[] { "お", "ぉ" },
        new[] { "か", "が" }, new[] { "き", "ぎ" }, new[] { "く", "ぐ" },
        new[] { "け", "げ" }, new[] { "こ", "ご" },
        new[] { "さ", "ざ" }, new[] { "し", "じ" }, new[] { "す", "ず" },
        new[] { "せ", "ぜ" }, new[] { "そ", "ぞ" },
        new[] { "た", "だ" }, new[] { "ち", "ぢ" }, new[] { "つ", "っ", "づ" },
        new[] { "て", "で" }, new[] { "と", "ど" },
        new[] { "は", "ば", "ぱ" }, new[] { "ひ", "び", "ぴ" },
        new[] { "ふ", "ぶ", "ぷ" }, new[] { "へ", "べ", "ぺ" },
        new[] { "ほ", "ぼ", "ぽ" },
        new[] { "や", "ゃ" }, new[] { "ゆ", "ゅ" }, new[] { "よ", "ょ" },
        new[] { "わ", "ゎ" },
    };

    private static readonly Dictionary<string, string> Next = BuildNext();

    private static Dictionary<string, string> BuildNext()
    {
        var map = new Dictionary<string, string>();
        foreach (var cycle in Cycles)
        {
            for (var i = 0; i < cycle.Length; i++)
                map[cycle[i]] = cycle[(i + 1) % cycle.Length];
        }
        return map;
    }

    public static bool TryGetNext(string kana, out string next)
        => Next.TryGetValue(kana, out next!);
}

/// <summary>
/// The familiar 5x4 flick board (iPhone Japanese kana layout),
/// plus its ABC and ☆123 siblings. The emoji key is replaced
/// by a drag handle for moving the board.
/// </summary>
public static class Boards
{
    private static Dictionary<FlickDirection, string> Flick(
        string center, string? left = null, string? up = null,
        string? right = null, string? down = null)
    {
        var values = new Dictionary<FlickDirection, string>
        {
            [FlickDirection.Center] = center,
        };
        if (left is not null) values[FlickDirection.Left] = left;
        if (up is not null) values[FlickDirection.Up] = up;
        if (right is not null) values[FlickDirection.Right] = right;
        if (down is not null) values[FlickDirection.Down] = down;
        return values;
    }

    private static KeyDef KanaKey(int row, int col, string center, string? left = null,
        string? up = null, string? right = null, string? down = null, string? label = null)
        => new()
        {
            Label = label ?? center,
            Action = KeyAction.Kana,
            Row = row,
            Column = col,
            Values = Flick(center, left, up, right, down),
        };

    private static KeyDef TextKey(int row, int col, string label, string? subLabel,
        string center, string? left = null, string? up = null,
        string? right = null, string? down = null)
        => new()
        {
            Label = label,
            SubLabel = subLabel,
            Action = KeyAction.Text,
            Row = row,
            Column = col,
            Values = Flick(center, left, up, right, down),
        };

    private static KeyDef FunctionKey(int row, int col, string label, KeyAction action,
        int rowSpan = 1, bool isModeKey = false)
        => new()
        {
            Label = label,
            Action = action,
            Row = row,
            Column = col,
            RowSpan = rowSpan,
            IsModeKey = isModeKey,
        };

    // Left-column mode key: tap switches mode, left flick toggles
    // the variant (ABC/abc, あいう/アイウ, ☆123/Fキー).
    private static KeyDef ModeKey(int row, string label, string altLabel,
        KeyAction action, bool isModeKey)
        => new()
        {
            Label = label,
            Action = action,
            Row = row,
            Column = 0,
            IsModeKey = isModeKey,
            Values = new Dictionary<FlickDirection, string>
            {
                [FlickDirection.Center] = label,
                [FlickDirection.Left] = altLabel,
            },
        };

    /// <summary>Left column (mode switches) + right column (delete / space / enter).</summary>
    private static IEnumerable<KeyDef> Frame(BoardMode mode)
    {
        yield return ModeKey(0, "☆123", "Fキー", KeyAction.SwitchSymbols,
            mode == BoardMode.Symbols);
        yield return ModeKey(1, "ABC", "abc", KeyAction.SwitchAlphabet,
            mode == BoardMode.Alphabet);
        yield return ModeKey(2, "あいう", "アイウ", KeyAction.SwitchKana,
            mode == BoardMode.Kana);
        yield return FunctionKey(3, 0, "⠿", KeyAction.DragHandle);
        yield return new KeyDef
        {
            Label = "⌫",
            Action = KeyAction.Backspace,
            Row = 0,
            Column = 4,
            Values = new Dictionary<FlickDirection, string>
            {
                [FlickDirection.Center] = "⌫",
                [FlickDirection.Left] = "全削除",
                [FlickDirection.Right] = "DEL",
                [FlickDirection.Up] = "設定",
                [FlickDirection.Down] = "閉じる",
            },
        };
        yield return new KeyDef
        {
            Label = "空白",
            Action = KeyAction.Space,
            Row = 1,
            Column = 4,
            Values = new Dictionary<FlickDirection, string>
            {
                [FlickDirection.Center] = "空白",
                [FlickDirection.Left] = "TAB",
                [FlickDirection.Up] = "コピー",
                [FlickDirection.Down] = "貼り付け",
                [FlickDirection.Right] = "Undo",
            },
        };
        yield return new KeyDef
        {
            Label = "⏎",
            Action = KeyAction.Enter,
            Row = 2,
            Column = 4,
            RowSpan = 2,
            Values = new Dictionary<FlickDirection, string>
            {
                [FlickDirection.Center] = "⏎",
                [FlickDirection.Left] = "⏎\nCtrl",
                [FlickDirection.Right] = "⏎\nShift",
            },
        };
    }

    public static IReadOnlyList<KeyDef> For(BoardMode mode) => mode switch
    {
        BoardMode.Kana => KanaBoard(),
        BoardMode.Alphabet => AlphabetBoard(),
        _ => SymbolBoard(),
    };

    private static IReadOnlyList<KeyDef> KanaBoard()
    {
        var keys = new List<KeyDef>(Frame(BoardMode.Kana))
        {
            KanaKey(0, 1, "あ", "い", "う", "え", "お"),
            KanaKey(0, 2, "か", "き", "く", "け", "こ"),
            KanaKey(0, 3, "さ", "し", "す", "せ", "そ"),
            KanaKey(1, 1, "た", "ち", "つ", "て", "と"),
            KanaKey(1, 2, "な", "に", "ぬ", "ね", "の"),
            KanaKey(1, 3, "は", "ひ", "ふ", "へ", "ほ"),
            KanaKey(2, 1, "ま", "み", "む", "め", "も"),
            // や row: left/right are brackets on the iPhone board.
            new KeyDef
            {
                Label = "や",
                Action = KeyAction.Kana,
                Row = 2,
                Column = 2,
                Values = Flick("や", "（", "ゆ", "）", "よ"),
            },
            KanaKey(2, 3, "ら", "り", "る", "れ", "ろ"),
            FunctionKey(3, 1, "゛゜小", KeyAction.DakutenCycle),
            new KeyDef
            {
                Label = "わ",
                Action = KeyAction.Kana,
                Row = 3,
                Column = 2,
                Values = Flick("わ", "を", "ん", "ー"),
            },
            new KeyDef
            {
                Label = "、。？！",
                Action = KeyAction.Text,
                Row = 3,
                Column = 3,
                Values = Flick("、", "。", "？", "！", "…"),
            },
        };
        return keys;
    }

    private static IReadOnlyList<KeyDef> AlphabetBoard()
    {
        var keys = new List<KeyDef>(Frame(BoardMode.Alphabet))
        {
            TextKey(0, 1, "@#/&_", null, "@", "#", "/", "&", "_"),
            TextKey(0, 2, "ABC", null, "A", "B", "C"),
            TextKey(0, 3, "DEF", null, "D", "E", "F"),
            TextKey(1, 1, "GHI", null, "G", "H", "I"),
            TextKey(1, 2, "JKL", null, "J", "K", "L"),
            TextKey(1, 3, "MNO", null, "M", "N", "O"),
            TextKey(2, 1, "PQRS", null, "P", "Q", "R", "S"),
            TextKey(2, 2, "TUV", null, "T", "U", "V"),
            TextKey(2, 3, "WXYZ", null, "W", "X", "Y", "Z"),
            FunctionKey(3, 1, "a/A", KeyAction.ToggleCase),
            TextKey(3, 2, "'\"()", null, "'", "\"", "(", ")"),
            TextKey(3, 3, ".,?!", null, ".", ",", "?", "!"),
        };
        return keys;
    }

    public static IReadOnlyList<KeyDef> FunctionBoard()
    {
        var keys = new List<KeyDef>(Frame(BoardMode.Symbols));
        for (var i = 0; i < 12; i++)
        {
            var label = $"F{i + 1}";
            keys.Add(new KeyDef
            {
                Label = label,
                Action = KeyAction.Function,
                Row = i / 3,
                Column = 1 + i % 3,
                Values = Flick(label),
            });
        }
        return keys;
    }

    private static IReadOnlyList<KeyDef> SymbolBoard()
    {
        var keys = new List<KeyDef>(Frame(BoardMode.Symbols))
        {
            TextKey(0, 1, "1", "☆♪→", "1", "☆", "♪", "→"),
            TextKey(0, 2, "2", "¥$€", "2", "¥", "$", "€"),
            TextKey(0, 3, "3", "%°#", "3", "%", "°", "#"),
            TextKey(1, 1, "4", "○*・", "4", "○", "*", "・"),
            TextKey(1, 2, "5", "+×÷", "5", "+", "×", "÷"),
            TextKey(1, 3, "6", "<=>", "6", "<", "=", ">"),
            TextKey(2, 1, "7", "「」:", "7", "「", "」", ":"),
            TextKey(2, 2, "8", "〒々〆", "8", "〒", "々", "〆"),
            TextKey(2, 3, "9", "^|\\", "9", "^", "|", "\\"),
            TextKey(3, 1, "()[]", null, "(", ")", "[", "]"),
            TextKey(3, 2, "0", "~…", "0", "~", "…"),
            TextKey(3, 3, ".,-/", null, ".", ",", "-", "/"),
        };
        return keys;
    }
}
