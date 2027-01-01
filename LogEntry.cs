using System;
using System.Windows.Media;

namespace Gta6SaudiLauncher;

public enum LogKind
{
    Info,
    Success,
    Warn,
    Error,
    Install,
    Launch,
    File,
}

public sealed class LogEntry
{
    private static readonly Brush InfoAccent = Make(0x7F, 0xB2, 0xF0);
    private static readonly Brush InfoSoft = Make(0x16, 0x21, 0x2F);
    private static readonly Brush InfoText = Make(0xDC, 0xE3, 0xED);

    private static readonly Brush OkAccent = Make(0x3E, 0xDB, 0x93);
    private static readonly Brush OkSoft = Make(0x13, 0x26, 0x1F);
    private static readonly Brush OkText = Make(0xE2, 0xF5, 0xEB);
    private static readonly Brush LaunchText = Make(0xDD, 0xF3, 0xE9);

    private static readonly Brush WarnAccent = Make(0xF0, 0xB4, 0x5E);
    private static readonly Brush WarnSoft = Make(0x2B, 0x21, 0x14);
    private static readonly Brush WarnText = Make(0xF3, 0xE7, 0xD5);

    private static readonly Brush ErrAccent = Make(0xF0, 0x72, 0x72);
    private static readonly Brush ErrSoft = Make(0x2B, 0x17, 0x19);
    private static readonly Brush ErrText = Make(0xF7, 0xDE, 0xDE);

    private static readonly Brush GoldAccent = Make(0xE7, 0xBA, 0x4B);
    private static readonly Brush GoldSoft = Make(0x2A, 0x24, 0x16);
    private static readonly Brush GoldText = Make(0xF1, 0xE7, 0xCF);

    private static readonly Brush FileAccent = Make(0x9F, 0xB0, 0xC8);
    private static readonly Brush FileSoft = Make(0x1A, 0x20, 0x29);
    private static readonly Brush FileText = Make(0xE0, 0xE6, 0xEE);

    public string Time { get; }
    public string Message { get; }
    public string Glyph { get; }
    public Brush AccentBrush { get; }
    public Brush SoftBrush { get; }
    public Brush TextBrush { get; }

    public LogEntry(LogKind kind, DateTime time, string message)
    {
        Time = time.ToString("HH:mm:ss");
        Message = message;
        (Glyph, AccentBrush, SoftBrush, TextBrush) = kind switch
        {
            LogKind.Success => ("\uE73E", OkAccent, OkSoft, OkText),
            LogKind.Warn => ("\uE7BA", WarnAccent, WarnSoft, WarnText),
            LogKind.Error => ("\uE783", ErrAccent, ErrSoft, ErrText),
            LogKind.Install => ("\uE896", GoldAccent, GoldSoft, GoldText),
            LogKind.Launch => ("\uE768", OkAccent, OkSoft, LaunchText),
            LogKind.File => ("\uE8B7", FileAccent, FileSoft, FileText),
            _ => ("\uE946", InfoAccent, InfoSoft, InfoText),
        };
    }

    public override string ToString() => $"[{Time}] {Message}";

    private static Brush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
