using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace DaleelHub.Core;

public sealed class Settings
{
    public string GameDir { get; set; } = "";
    public string VodkaDir { get; set; } = "";
    public string SuspectDir { get; set; } = "";
    public string Launcher { get; set; } = "vodka";
    public string Font { get; set; } = "ibm_plex";
    public bool Enabled { get; set; } = true;
    public bool SubtitlesOnly { get; set; } = false;
    public string GithubRepoUrl { get; set; } = UpdateService.DefaultRepoUrl;
    public string GithubToken { get; set; } = "";

    // Window bounds (0 / null means "use defaults and center").
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }
}

/// <summary>Single shared settings instance for the whole process (window bounds + localization + update).</summary>
public static class SettingsStore
{
    private static Settings? _current;

    public static Settings Current => _current ??= LocalizationCore.LoadSettings();

    public static void Reload() => _current = LocalizationCore.LoadSettings();
}

public readonly record struct FontOption(string Key, string Label, string File);

public sealed class StatusSnapshot
{
    /// <summary>Installed in the launcher currently selected in <see cref="Settings.Launcher"/>.</summary>
    public bool Installed { get; init; }
    public bool Enabled { get; init; }
    public bool SubtitlesOnly { get; init; }
    public byte[]? Pack { get; init; }
    public string PackSource { get; init; } = "غير موجودة";
    public int PackCount { get; init; }
    public double PackSizeMb { get; init; }
    public double CoveragePercent { get; init; }
    public bool GameReady { get; init; }
    public bool VodkaReady { get; init; }
    public bool SuspectReady { get; init; }
    public bool VodkaInstalled { get; init; }
    public bool SuspectInstalled { get; init; }
    public string Launcher { get; init; } = "vodka";
}

public static class LocalizationCore
{
    public const string ModDllName = "gta6_saudi_ar.dll";
    public const string ModIniName = "gta6_saudi_ar.ini";
    public const string PackRelPath = @"arabic_data\saudi\ar_strings_saudi.bin";
    public const string FontsRelDir = @"arabic_data\saudi\fonts";
    public const int ExpectedStringCount = 575038;

    public static readonly string SettingsDir = AppDataPaths.Root;
    public static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");
    public static readonly string CustomPackPath = Path.Combine(SettingsDir, "custom_pack.bin");

    public static readonly FontOption[] Fonts =
    {
        new("ibm_plex", "IBM Plex Arabic (مقترح)", "ar_font_ibm_plex.bin"),
        new("tajawal_comfort", "Tajawal — تجوال (جديد)", "ar_font_tajawal_comfort.bin"),
        new("cairo_comfort", "Cairo — القاهرة (جديد)", "ar_font_cairo_comfort.bin"),
        new("thmanyah_sans", "ثمانية سانس", "ar_font_thmanyah_sans.bin"),
        new("thmanyah_serif", "ثمانية سيريف", "ar_font_thmanyah_serif.bin"),
        new("tahoma", "تاهوما", "ar_font_tahoma.bin"),
    };

    public static string ExeDir => AppContext.BaseDirectory;

    public static FontOption FontByKey(string? key) =>
        Fonts.FirstOrDefault(f => f.Key == key) is { Key: not null } hit ? hit : Fonts[0];

    public static Settings LoadSettings()
    {
        var cfg = new Settings();
        try
        {
            if (File.Exists(SettingsPath))
            {
                var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath));
                if (s != null)
                {
                    cfg.GameDir = s.GameDir ?? "";
                    cfg.VodkaDir = s.VodkaDir ?? "";
                    cfg.SuspectDir = s.SuspectDir ?? "";
                    cfg.Launcher = string.Equals(s.Launcher, "suspect", StringComparison.OrdinalIgnoreCase) ? "suspect" : "vodka";
                    cfg.Font = s.Font ?? "ibm_plex";
                    cfg.Enabled = s.Enabled;
                    cfg.SubtitlesOnly = s.SubtitlesOnly;
                    cfg.GithubRepoUrl = UpdateService.DefaultRepoUrl;
                    cfg.GithubToken = UpdateService.EffectiveToken(s.GithubToken);
                    cfg.WindowWidth = s.WindowWidth;
                    cfg.WindowHeight = s.WindowHeight;
                    cfg.WindowLeft = s.WindowLeft;
                    cfg.WindowTop = s.WindowTop;
                    cfg.WindowMaximized = s.WindowMaximized;
                }
            }
        }
        catch { }
        return cfg;
    }

    public static void SaveSettings(Settings cfg)
    {
        Directory.CreateDirectory(SettingsDir);
        string json = JsonSerializer.Serialize(cfg, new JsonSerializerOptions { WriteIndented = true });
        // Write to a sibling temp file then swap, so a crash or killed process never leaves a half-written settings.json.
        string tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    /// <summary>Fills empty GameDir / VodkaDir / SuspectDir from known locations. Returns which ones were found.</summary>
    public static void AutoDetect(Settings cfg, out bool gameFound, out bool vodkaFound, out bool suspectFound)
    {
        if (string.IsNullOrWhiteSpace(cfg.GameDir))
        {
            string[] candidates =
            {
                @"C:\GTA6.Xbox.v1.0.2.1-CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK",
                @"D:\GTA6.Xbox.v1.0.2.1-CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK",
                @"E:\GTA6.Xbox.v1.0.2.1-CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK",
            };
            cfg.GameDir = candidates.FirstOrDefault(p => File.Exists(Path.Combine(p, "game_scarlett_master.exe"))) ?? "";
            if (string.IsNullOrEmpty(cfg.GameDir)) cfg.GameDir = FindFolder("game_scarlett_master.exe", @"C:\", 3);
        }

        if (string.IsNullOrWhiteSpace(cfg.VodkaDir))
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = { Path.Combine(local, "VODKA"), @"C:\VODKA", @"D:\VODKA" };
            cfg.VodkaDir = candidates.FirstOrDefault(p => File.Exists(Path.Combine(p, "vodka.exe"))) ?? "";
            if (string.IsNullOrEmpty(cfg.VodkaDir)) cfg.VodkaDir = FindFolder("vodka.exe", local, 3);
        }

        if (string.IsNullOrWhiteSpace(cfg.SuspectDir))
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = { Path.Combine(local, "Suspect"), @"C:\Suspect", @"D:\Suspect" };
            cfg.SuspectDir = candidates.FirstOrDefault(IsSuspectDir) ?? "";
        }

        gameFound = !string.IsNullOrEmpty(cfg.GameDir);
        vodkaFound = !string.IsNullOrEmpty(cfg.VodkaDir);
        suspectFound = !string.IsNullOrEmpty(cfg.SuspectDir) && IsSuspectDir(cfg.SuspectDir);
    }

    // ===== Suspect discovery =====

    public static readonly string[] SuspectEngineNames = { "suspect-classic.exe", "victory-suspect.exe" };

    /// <summary>True when a Suspect root (contains versions\v*\suspect-classic.exe) is present.</summary>
    public static bool IsSuspectDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            string versions = Path.Combine(dir.Trim(), "versions");
            if (!Directory.Exists(versions)) return false;
            foreach (string v in Directory.EnumerateDirectories(versions, "v*"))
            {
                foreach (string name in SuspectEngineNames)
                    if (File.Exists(Path.Combine(v, name))) return true;
            }
        }
        catch { }
        return false;
    }

    /// <summary>Picks the newest installed Suspect version folder and its engine executable.</summary>
    public static string FindSuspectVersionDir(string suspectRoot, out string exePath, out string version)
    {
        exePath = "";
        version = "";
        if (string.IsNullOrWhiteSpace(suspectRoot)) return "";
        string versions = Path.Combine(suspectRoot.Trim(), "versions");
        if (!Directory.Exists(versions)) return "";

        var hits = new List<(string Dir, string Exe, string Tag, Version Ver)>();
        try
        {
            foreach (string v in Directory.EnumerateDirectories(versions, "v*"))
            {
                foreach (string name in SuspectEngineNames)
                {
                    string exe = Path.Combine(v, name);
                    if (!File.Exists(exe)) continue;
                    string tag = Path.GetFileName(v);
                    Version.TryParse(tag.TrimStart('v', 'V'), out var ver);
                    hits.Add((v, exe, tag, ver ?? new Version(0, 0)));
                    break;
                }
            }
        }
        catch { }

        if (hits.Count == 0) return "";
        var best = hits.OrderByDescending(h => h.Ver).ThenByDescending(h => h.Tag, StringComparer.OrdinalIgnoreCase).First();
        exePath = best.Exe;
        version = best.Tag;
        return best.Dir;
    }

    /// <summary>Reads [meta] console from data\suspect.toml; only series-s / series-x are valid.</summary>
    public static string GetSuspectConsole(string suspectRoot)
    {
        try
        {
            string toml = Path.Combine(suspectRoot.Trim(), "data", "suspect.toml");
            if (File.Exists(toml))
            {
                string section = "";
                foreach (string raw in File.ReadLines(toml))
                {
                    string line = raw.Trim();
                    if (line.StartsWith('[') && line.EndsWith(']'))
                    {
                        section = line[1..^1].Trim().ToLowerInvariant();
                        continue;
                    }
                    if (section != "meta") continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    if (!line[..eq].Trim().Equals("console", StringComparison.OrdinalIgnoreCase)) continue;
                    string val = line[(eq + 1)..].Trim().Trim('"', '\'');
                    if (val.Equals("series-s", StringComparison.OrdinalIgnoreCase) || val.Equals("series-x", StringComparison.OrdinalIgnoreCase))
                        return val.ToLowerInvariant();
                }
            }
        }
        catch { }
        return "series-s";
    }

    public static bool IsSuspectReady(string? suspectDir) => IsSuspectDir(suspectDir);

    public static string FindFolder(string exe, string root, int depth)
    {
        try
        {
            var stack = new Stack<(string Path, int Depth)>();
            if (Directory.Exists(root)) stack.Push((root, 0));
            while (stack.Count > 0)
            {
                var (p, d) = stack.Pop();
                try
                {
                    if (File.Exists(Path.Combine(p, exe))) return p;
                    if (d >= depth) continue;
                    foreach (var dir in Directory.EnumerateDirectories(p))
                        stack.Push((dir, d + 1));
                }
                catch { }
            }
        }
        catch { }
        return "";
    }

    public static bool IsInstalled(string vodkaDir) => IsInstalledIn(vodkaDir);

    /// <summary>Checks a launcher root (VODKA or Suspect) for the Arabic mod files inside its mods folder.</summary>
    public static bool IsInstalledIn(string? launcherDir)
    {
        if (string.IsNullOrWhiteSpace(launcherDir)) return false;
        string mods = Path.Combine(launcherDir.Trim(), "mods");
        return File.Exists(Path.Combine(mods, ModDllName)) && File.Exists(Path.Combine(mods, PackRelPath));
    }

    public static bool IsVodkaReady(string? vodkaDir) =>
        !string.IsNullOrWhiteSpace(vodkaDir) && File.Exists(Path.Combine(vodkaDir.Trim(), "vodka.exe"));

    public static string ActiveModsDir(Settings cfg) =>
        string.Equals(cfg.Launcher, "suspect", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(cfg.SuspectDir.Trim(), "mods")
            : Path.Combine(cfg.VodkaDir.Trim(), "mods");

    private static byte[]? _cachedPack;
    private static string _cachedSource = "غير موجودة";
    private static bool _cacheValid;

    public static void InvalidatePackCache() => _cacheValid = false;

    public static byte[]? TryLoadPackBytes(out string source)
    {
        if (_cacheValid)
        {
            source = _cachedSource;
            return _cachedPack;
        }
        var bytes = LoadPackUncached(out string resolved);
        _cachedPack = bytes;
        _cachedSource = resolved;
        _cacheValid = true;
        source = resolved;
        return bytes;
    }

    private static byte[]? LoadPackUncached(out string source)
    {
        // priority: custom import > beside exe > Assets beside exe > data beside exe > embedded
        if (File.Exists(CustomPackPath))
        {
            try { var b = File.ReadAllBytes(CustomPackPath); ValidateLar1(b); source = "تعديلك المحلي"; return b; } catch { }
        }
        string[] candidates =
        {
            Path.Combine(ExeDir, "ar_strings_packed.bin"),
            Path.Combine(ExeDir, "Assets", "ar_strings_packed.bin"),
            Path.Combine(ExeDir, "data", "ar_strings_packed.bin"),
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c))
            {
                try { var b = File.ReadAllBytes(c); ValidateLar1(b); source = Path.GetFileName(Path.GetDirectoryName(c)!) == "." ? "بجانب البرنامج" : "ملف خارجي"; return b; } catch { }
            }
        }
        try
        {
            var b = Resource("ar_strings_packed.bin");
            ValidateLar1(b);
            source = "مضمّنة";
            return b;
        }
        catch { }
        source = "غير موجودة";
        return null;
    }

    public static StatusSnapshot GetStatus(Settings cfg)
    {
        var pack = TryLoadPackBytes(out string source);
        int count = pack != null ? CountLar1(pack) : 0;
        bool suspect = string.Equals(cfg.Launcher, "suspect", StringComparison.OrdinalIgnoreCase);
        bool vodkaReady = !string.IsNullOrWhiteSpace(cfg.VodkaDir) && File.Exists(Path.Combine(cfg.VodkaDir.Trim(), "vodka.exe"));
        bool suspectReady = IsSuspectDir(cfg.SuspectDir);
        bool vodkaInstalled = IsInstalledIn(cfg.VodkaDir);
        bool suspectInstalled = IsInstalledIn(cfg.SuspectDir);
        return new StatusSnapshot
        {
            Installed = suspect ? suspectInstalled : vodkaInstalled,
            Enabled = cfg.Enabled,
            SubtitlesOnly = cfg.SubtitlesOnly,
            Pack = pack,
            PackSource = source,
            PackCount = count,
            PackSizeMb = pack != null ? pack.Length / 1024.0 / 1024.0 : 0,
            CoveragePercent = pack != null ? count * 100.0 / ExpectedStringCount : 0,
            GameReady = !string.IsNullOrWhiteSpace(cfg.GameDir) && File.Exists(Path.Combine(cfg.GameDir, "game_scarlett_master.exe")),
            VodkaReady = vodkaReady,
            SuspectReady = suspectReady,
            VodkaInstalled = vodkaInstalled,
            SuspectInstalled = suspectInstalled,
            Launcher = suspect ? "suspect" : "vodka",
        };
    }

    public static byte[] Resource(string name)
    {
        var asm = typeof(LocalizationCore).Assembly;
        string full = $"DaleelHub.Assets.{name}";
        using var s = asm.GetManifestResourceStream(full)
            ?? throw new Exception($"المورد غير موجود: {full}");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static string ResourceText(string name) => Encoding.UTF8.GetString(Resource(name));

    public static string Validate(Settings cfg)
    {
        if (string.IsNullOrWhiteSpace(cfg.GameDir) || !File.Exists(Path.Combine(cfg.GameDir, "game_scarlett_master.exe")))
            return "مسار اللعبة غير صحيح: لازم يكون فيه game_scarlett_master.exe";
        if (string.Equals(cfg.Launcher, "suspect", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsSuspectDir(cfg.SuspectDir))
                return "مسار Suspect غير صحيح: لازم يحتوي versions\\v*\\suspect-classic.exe";
        }
        else
        {
            if (string.IsNullOrWhiteSpace(cfg.VodkaDir) || !File.Exists(Path.Combine(cfg.VodkaDir.Trim(), "vodka.exe")))
                return "مسار VODKA غير صحيح: لازم يكون فيه vodka.exe";
        }
        return "";
    }

    // ===== CLI (--install) =====

    public static int RunCli(string[] args)
    {
        var s = LoadSettings();
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--game" when i + 1 < args.Length: s.GameDir = args[++i]; break;
                case "--vodka" when i + 1 < args.Length: s.VodkaDir = args[++i]; break;
                case "--suspect" when i + 1 < args.Length: s.SuspectDir = args[++i]; break;
                case "--launcher" when i + 1 < args.Length:
                    s.Launcher = args[++i].Equals("suspect", StringComparison.OrdinalIgnoreCase) ? "suspect" : "vodka";
                    break;
                case "--font" when i + 1 < args.Length: s.Font = args[++i]; break;
                case "--subs-only": s.SubtitlesOnly = true; break;
                case "--off": s.Enabled = false; break;
            }
        }
        AutoDetect(s, out _, out _, out _);
        if (string.IsNullOrWhiteSpace(s.GameDir)) s.GameDir = @"C:\GTA6.Xbox.v1.0.2.1-CYBERLEEK\GTA6.Xbox.v1.0.2.1-CYBERLEEK";
        if (string.IsNullOrWhiteSpace(s.VodkaDir)) s.VodkaDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VODKA");
        if (!Fonts.Any(f => f.Key == s.Font)) s.Font = "ibm_plex";
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        string err = Validate(s);
        if (err.Length > 0) { Console.Error.WriteLine(err); return 1; }
        try
        {
            var pack = TryLoadPackBytes(out _) ?? throw new Exception("لم يتم العثور على حزمة الترجمة ar_strings_packed.bin");
            bool suspect = string.Equals(s.Launcher, "suspect", StringComparison.OrdinalIgnoreCase);
            string modsDir = suspect ? Path.Combine(s.SuspectDir.Trim(), "mods") : Path.Combine(s.VodkaDir.Trim(), "mods");
            InstallCore(modsDir, s.Font, s.Enabled, s.SubtitlesOnly, pack, m => Console.WriteLine(m), suspect ? "Suspect" : "VODKA");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }

    // ===== Operations =====

    /// <summary>Installs the Arabic mod into any launcher's mods folder (modsDir is the ...\mods directory itself).</summary>
    public static void InstallCore(string modsDir, string fontKey, bool enabled, bool subtitlesOnly, byte[] pack, Action<string> log,
        string launcherName = "VODKA")
    {
        var font = FontByKey(fontKey);
        string mods = modsDir;
        string saudi = Path.Combine(mods, "arabic_data", "saudi");
        string fonts = Path.Combine(saudi, "fonts");
        Directory.CreateDirectory(fonts);

        File.WriteAllBytes(Path.Combine(mods, ModDllName), Resource("gta6_saudi_ar.dll"));
        ValidateLar1(pack);
        File.WriteAllBytes(Path.Combine(mods, PackRelPath), pack);
        foreach (var f in Fonts)
            File.WriteAllBytes(Path.Combine(fonts, f.File), Resource(f.File));

        string ini =
            "[arabic]\n" +
            "enabled = " + (enabled ? "true" : "false") + "\n" +
            "target_language = all\n" +
            "subtitles_only = " + (subtitlesOnly ? "true" : "false") + "\n" +
            "font = " + font.Key + "\n" +
            "pack_path = arabic_data/saudi/ar_strings_saudi.bin\n" +
            "font_path = arabic_data/saudi/fonts/" + font.File + "\n";
        File.WriteAllText(Path.Combine(mods, ModIniName), ini, new UTF8Encoding(false));

        log($"تم تثبيت التعريب كمود داخل {launcherName} (مجلد mods).");
        log($"الخط: {font.Label}  |  عدد النصوص: {CountLar1(pack):N0}  |  حجم الحزمة: {pack.Length / 1024.0 / 1024.0:F1} MB");
        if (subtitlesOnly) log("وضع \"الحوارات فقط\" مفعّل.");
        if (launcherName == "VODKA")
        {
            log("المود مسجّل الآن في لانشر VODKA: افتح vodka-launcher.exe > Mods وستجده ضمن Native mods.");
            log("شغّل اللعبة من VODKA (أو من زر التشغيل هنا) مع تفعيل Native mods.");
        }
        else
        {
            log($"المود جاهز في مجلد mods الخاص بـ {launcherName}: {mods}");
            log("شغّل اللعبة من Suspect (أو من زر التشغيل هنا) وسيُحمَّل التعريب تلقائياً.");
        }
    }

    /// <summary>Launches the game through the launcher selected in settings (VODKA or Suspect).</summary>
    public static Process? Launch(Settings cfg, string fontKey, bool withArabic, Action<string> log)
    {
        if (string.Equals(cfg.Launcher, "suspect", StringComparison.OrdinalIgnoreCase))
            return LaunchSuspect(cfg, withArabic, log);
        return LaunchVodka(cfg.VodkaDir, cfg.GameDir, fontKey, withArabic, log);
    }

    public static Process? LaunchVodka(string vodkaDir, string gameDir, string fontKey, bool withArabic, Action<string> log)
    {
        string exe = Path.Combine(vodkaDir, "vodka.exe");
        string gameExe = Path.Combine(gameDir, "game_scarlett_master.exe");
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"run \"{gameExe}\" --execute",
            WorkingDirectory = vodkaDir,
            UseShellExecute = false,
        };
        if (withArabic)
        {
            psi.Environment.Remove("LARP_GAME_LANGUAGE");
            psi.Environment["VODKA_ARABIC_TARGET_LANG"] = "all";
            psi.Environment["VODKA_ARABIC_FONT"] = FontByKey(fontKey).Key;
            psi.Environment.Remove("LARP_NO_MODS");
            log("تشغيل اللعبة مع التعريب...");
        }
        else
        {
            psi.Environment["LARP_GAME_LANGUAGE"] = "en-US";
            psi.Environment["LARP_NO_MODS"] = "1";
            log("تشغيل اللعبة بدون تعريب...");
        }
        try
        {
            var p = Process.Start(psi);
            log(p == null ? "تعذر تشغيل VODKA." : "تم تشغيل VODKA.");
            return p;
        }
        catch (Exception e)
        {
            log($"فشل التشغيل: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// Suspect launch contract (toml_start.rs): run &lt;game_exe&gt; --execute --console &lt;series-s|series-x&gt;
    /// --config &lt;data\suspect.toml&gt; --progress-file &lt;logs\first-build.json&gt; -- with SUSPECT_CACHE_DIR /
    /// SUSPECT_DATA_DIR / SUSPECT_MODS_DIR (or the no-mods set for a clean launch).
    /// </summary>
    public static Process? LaunchSuspect(Settings cfg, bool withArabic, Action<string> log)
    {
        string root = cfg.SuspectDir.Trim();
        string versionDir = FindSuspectVersionDir(root, out string exe, out string version);
        if (versionDir.Length == 0)
        {
            log("فشل التشغيل: لم يتم العثور على suspect-classic.exe داخل مجلد Suspect.");
            return null;
        }

        string gameExe = Path.Combine(cfg.GameDir, "game_scarlett_master.exe");
        string dataDir = Path.Combine(root, "data");
        string logsDir = Path.Combine(root, "logs");
        string modsDir = Path.Combine(root, "mods");
        string cacheDir = Path.Combine(root, "suspect-cache-2");
        try
        {
            Directory.CreateDirectory(logsDir);
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(modsDir);
        }
        catch { }

        string config = Path.Combine(dataDir, "suspect.toml");
        string progress = Path.Combine(logsDir, "first-build.json");
        string console = GetSuspectConsole(root);

        string arguments =
            $"run \"{gameExe}\" --execute --console {console} --config \"{config}\" --progress-file \"{progress}\" --";
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = arguments,
            WorkingDirectory = versionDir,
            UseShellExecute = false,
        };
        psi.Environment["SUSPECT_CACHE_DIR"] = cacheDir;
        psi.Environment["SUSPECT_DATA_DIR"] = dataDir;

        if (withArabic)
        {
            psi.Environment["SUSPECT_MODS_DIR"] = modsDir;
            psi.Environment.Remove("SUSPECT_NO_MODS");
            psi.Environment.Remove("VISE_XINPUT_NO_BOOTSTRAP");
            psi.Environment.Remove("VISE_DISABLE_BOOTSTRAP");
            log($"تشغيل اللعبة مع التعريب عبر Suspect {version}...");
        }
        else
        {
            psi.Environment.Remove("SUSPECT_MODS_DIR");
            psi.Environment["SUSPECT_NO_MODS"] = "1";
            psi.Environment["VISE_XINPUT_NO_BOOTSTRAP"] = "1";
            psi.Environment["VISE_DISABLE_BOOTSTRAP"] = "1";
            log($"تشغيل اللعبة بدون تعريب عبر Suspect {version}...");
        }

        try
        {
            var p = Process.Start(psi);
            log(p == null ? "تعذر تشغيل Suspect." : $"تم تشغيل Suspect {version} (كونسول {console}).");
            return p;
        }
        catch (Exception e)
        {
            log($"فشل التشغيل عبر Suspect: {e.Message}");
            return null;
        }
    }

    public static void OpenTranslationFolder()
    {
        string dir = Path.Combine(ExeDir, "Translation");
        if (!Directory.Exists(dir)) dir = Path.Combine(ExeDir, "Assets");
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }

    /// <summary>Opens &lt;launcherDir&gt;\mods (launcherDir is the VODKA or Suspect root).</summary>
    public static void OpenModsFolder(string launcherDir)
    {
        string mods = Path.Combine(launcherDir.Trim(), "mods");
        if (!Directory.Exists(mods)) Directory.CreateDirectory(mods);
        Process.Start(new ProcessStartInfo(mods) { UseShellExecute = true });
    }

    /// <summary>Opens vodka-launcher.exe. Returns null on success or a message describing why it could not open.</summary>
    public static string? OpenVodkaLauncher(string vodkaDir, Action<string> log)
    {
        string launcher = Path.Combine(vodkaDir, "vodka-launcher.exe");
        if (!File.Exists(launcher))
            return "لم يتم العثور على vodka-launcher.exe داخل مجلد VODKA.";
        try
        {
            Process.Start(new ProcessStartInfo { FileName = launcher, WorkingDirectory = vodkaDir, UseShellExecute = true });
            log("تم فتح لانشر VODKA. من تبويب Mods تأكد أن gta6_saudi_ar.dll مفعّل ضمن Native mods.");
            return null;
        }
        catch (Exception e)
        {
            log($"فشل فتح لانشر VODKA: {e.Message}");
            return null;
        }
    }

    public static bool TranslationDirExists => Directory.Exists(Path.Combine(ExeDir, "Translation"));

    /// <summary>Rebuilds the pack from Translation/*.tsv merged over the current pack.</summary>
    public static void RebuildPackFromTranslation(Action<string> log)
    {
        string dir = Path.Combine(ExeDir, "Translation");
        if (!Directory.Exists(dir))
            throw new InvalidOperationException("ما لقيت مجلد Translation بجانب البرنامج.\nحط مجلد Translation (اللي فيه ملفات tsv) جنب exe ثم جرّب مرة ثانية.");

        var map = new Dictionary<uint, string>();
        int files = 0;
        foreach (var file in Directory.EnumerateFiles(dir, "*.tsv", SearchOption.AllDirectories))
        {
            files++;
            foreach (var raw in File.ReadLines(file, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(raw) || raw.StartsWith('#')) continue;
                var c = raw.Split('\t');
                // format: hash category group label english arabic source
                if (c.Length >= 6 && uint.TryParse(c[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash))
                {
                    string ar = Unesc(c[5]);
                    if (ar.Length > 0) map[hash] = ar;
                }
                // also accept old format: hash \t english \t arabic
                else if (c.Length == 3 && uint.TryParse(c[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash2))
                {
                    string ar = c[2].Trim();
                    if (ar.Length > 0) map[hash2] = ar;
                }
            }
        }
        if (map.Count == 0) { log("ما لقيت أي أسطر ترجمة في مجلد Translation."); return; }

        // Merge over existing pack (so partial edits work)
        var basePack = TryLoadPackBytes(out _);
        Dictionary<uint, string> merged;
        if (basePack != null)
        {
            merged = ReadLar1(basePack);
            foreach (var kv in map) merged[kv.Key] = kv.Value;
        }
        else merged = map;

        var bytes = BuildLar1(merged);
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllBytes(CustomPackPath, bytes);
        // also drop next to exe for clarity
        try { File.WriteAllBytes(Path.Combine(ExeDir, "ar_strings_packed.bin"), bytes); } catch { }
        InvalidatePackCache();
        log($"تم بناء الحزمة من {files} ملف ترجمة. العدد النهائي: {merged.Count:N0} نص.");
    }

    /// <summary>Imports edited TSV files (6, 3 or 2 column forms) merged over the base pack.</summary>
    public static void ImportFiles(string[] filePaths, Action<string> log)
    {
        var overrides = new Dictionary<uint, string>();
        foreach (var file in filePaths)
        {
            foreach (var line in File.ReadLines(file, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#')) continue;
                var c = line.Split('\t');
                if (c.Length >= 6 && uint.TryParse(c[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash))
                {
                    string ar = Unesc(c[5]);
                    if (ar.Length > 0) overrides[hash] = ar;
                }
                else if (c.Length == 3 && uint.TryParse(c[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash2))
                {
                    string ar = c[2].Trim();
                    if (ar.Length > 0) overrides[hash2] = ar;
                }
                else if (c.Length == 2 && uint.TryParse(c[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hash3))
                {
                    string ar = c[1].Trim();
                    if (ar.Length > 0) overrides[hash3] = ar;
                }
            }
        }
        if (overrides.Count == 0) { log("ما لقيت تعديلات صالحة في الملفات."); return; }
        var basePack = TryLoadPackBytes(out _) ?? throw new Exception("ما فيه حزمة أساس.");
        var merged = ReadLar1(basePack);
        foreach (var kv in overrides) merged[kv.Key] = kv.Value;
        var bytes = BuildLar1(merged);
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllBytes(CustomPackPath, bytes);
        try { File.WriteAllBytes(Path.Combine(ExeDir, "ar_strings_packed.bin"), bytes); } catch { }
        InvalidatePackCache();
        log($"تم استيراد {overrides.Count:N0} سطر معدل. العدد النهائي: {merged.Count:N0} نص.");
    }

    public static string CreditsText()
    {
        try { return ResourceText("CREDITS.txt"); }
        catch { return "GTA VI Arabic Localization Launcher"; }
    }

    public static string Unesc(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                if (n == 'n') { sb.Append('\n'); i++; continue; }
                if (n == 'r') { sb.Append('\r'); i++; continue; }
                if (n == 't') { sb.Append('\t'); i++; continue; }
                if (n == '\\') { sb.Append('\\'); i++; continue; }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    // ===== LAR1 =====

    public static Dictionary<uint, string> ReadLar1(byte[] data)
    {
        if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 4) != "LAR1")
            throw new Exception("ملف حزمة الترجمة غير صالح (LAR1)");
        int count = (int)BitConverter.ToUInt32(data, 8);
        int blobStart = 16 + count * 12;
        if (count <= 0 || blobStart > data.Length) throw new Exception("LAR1 فهرس غير صالح");
        var map = new Dictionary<uint, string>(count);
        for (int i = 0; i < count; i++)
        {
            int b = 16 + i * 12;
            uint hash = BitConverter.ToUInt32(data, b);
            int off = (int)BitConverter.ToUInt32(data, b + 4);
            int len = (int)BitConverter.ToUInt32(data, b + 8);
            map[hash] = Encoding.UTF8.GetString(data, blobStart + off, len);
        }
        return map;
    }

    public static void ValidateLar1(byte[] data)
    {
        if (data.Length < 16 || Encoding.ASCII.GetString(data, 0, 4) != "LAR1") throw new Exception("LAR1 header invalid");
        int count = (int)BitConverter.ToUInt32(data, 8);
        int blobStart = 16 + count * 12;
        if (count <= 0 || blobStart > data.Length) throw new Exception("LAR1 index invalid");
        uint prev = 0;
        for (int i = 0; i < count; i++)
        {
            int b = 16 + i * 12;
            uint hash = BitConverter.ToUInt32(data, b);
            if (i > 0 && hash <= prev) throw new Exception($"LAR1 not sorted at {i}");
            prev = hash;
        }
    }

    public static int CountLar1(byte[] data)
    {
        if (data.Length < 16) return 0;
        return (int)BitConverter.ToUInt32(data, 8);
    }

    public static byte[] BuildLar1(Dictionary<uint, string> map)
    {
        var sorted = map.OrderBy(kv => kv.Key).ToList();
        using var ms = new MemoryStream(sorted.Count * 48);
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("LAR1"));
        bw.Write(1u);
        bw.Write((uint)sorted.Count);
        bw.Write(1u); // flags: bit0 = shape_rtl
        // reserve full index table (count * 12 bytes)
        for (int i = 0; i < sorted.Count; i++) { bw.Write(0u); bw.Write(0u); bw.Write(0u); }

        var blob = new MemoryStream(sorted.Count * 32);
        long indexStart = 16;
        for (int i = 0; i < sorted.Count; i++)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(sorted[i].Value);
            int off = (int)blob.Length;
            blob.Write(utf8);
            blob.WriteByte(0);
            ms.Position = indexStart + (long)i * 12;
            bw.Write(sorted[i].Key);
            bw.Write((uint)off);
            bw.Write((uint)utf8.Length);
        }

        // write blob after the full index table (never at 16+count*4)
        ms.Position = indexStart + (long)sorted.Count * 12;
        bw.Write(blob.ToArray());
        bw.Flush();
        return ms.ToArray();
    }
}
