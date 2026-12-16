using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Reflection;

namespace MouseFlick;

public enum ClickKind
{
    Input,
    Flick,
    Function,
    Delete,
}

/// <summary>
/// Input click sounds. The flick set is three embedded WAVs
/// (low = delete, mid = frame/space/enter, high = characters).
/// </summary>
public sealed class ClickSound : IDisposable
{
    public const string Flick = "フリック音";
    public const string Bubble = "バブル";
    public const string None = "なし";

    public static readonly string[] Choices =
    {
        Flick,
        Bubble,
        None,
    };

    private readonly Dictionary<ClickKind, SoundPlayer> _players = new();
    private string _choice = "";

    public void SetChoice(string choice)
    {
        if (choice == _choice)
            return;
        _choice = choice;
        foreach (var player in _players.Values)
            player.Dispose();
        _players.Clear();

        if (choice == None)
            return;

        try
        {
            var prefix = choice switch
            {
                Bubble => "bubble",
                _ => "key",
            };
            AddPlayer(ClickKind.Delete, LoadEmbedded($"{prefix}-low.wav"));
            AddPlayer(ClickKind.Function, LoadEmbedded($"{prefix}-mid.wav"));
            var high = LoadEmbedded($"{prefix}-high.wav");
            AddPlayer(ClickKind.Input, high);
            AddPlayer(ClickKind.Flick, high);
        }
        catch
        {
            // Sound must never break input.
            _players.Clear();
        }
    }

    private void AddPlayer(ClickKind kind, byte[] wave)
    {
        var player = new SoundPlayer(new MemoryStream(wave));
        player.Load();
        _players[kind] = player;
    }

    private static byte[] LoadEmbedded(string file)
    {
        using var stream = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream($"MouseFlick.Assets.Sounds.{file}");
        if (stream is null)
            return Array.Empty<byte>();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    public void Play(ClickKind kind)
    {
        if (!_players.TryGetValue(kind, out var player))
            return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { player.Play(); } catch { }
        });
    }

    public void Dispose()
    {
        foreach (var player in _players.Values)
            player.Dispose();
        _players.Clear();
    }
}
