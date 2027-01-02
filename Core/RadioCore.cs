using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DaleelHub.Core;

public sealed class RadioTrack
{
    public string Id { get; set; } = "";
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Status { get; set; } = "pending"; // pending | downloading | ready | error
    public string Error { get; set; } = "";
    public long SizeBytes { get; set; }
    public string AddedAt { get; set; } = "";
    public string DownloadedAt { get; set; } = "";
}

public sealed class RadioLibrary
{
    public List<RadioTrack> Tracks { get; set; } = new();
}

/// <summary>Persistent radio preferences applied to station.ini and each installed local_radio.ini.</summary>
public sealed class RadioSettings
{
    public bool Shuffle { get; set; } = true;
    public bool RadioClock { get; set; } = true;
    public bool ShowHud { get; set; } = true;
    public double Volume { get; set; } = 1.0;
    /// <summary>Loudness multiplier when the player has stepped out of the car (0 = muted outside, 1 = full).</summary>
    public double ExteriorVolume { get; set; } = 0.65;
}

public sealed record RadioInstallState(bool VodkaReady, bool SuspectReady, bool VodkaInstalled, bool SuspectInstalled)
{
    public bool AnyInstalled => VodkaInstalled || SuspectInstalled;
}

/// <summary>
/// Radio feature: YouTube link library, download pipeline (yt-dlp), central station folder and
/// installation of the Local Radio mod into VODKA / Suspect mods directories.
/// Station layout expected by local_radio.asi:
///   stations\Daleel\{audio files, icon.png, station.ini}
/// </summary>
public static class RadioCore
{
    public const string StationFolderName = "Daleel";
    public const string StationDisplayName = "راديو دَليل";
    public const string ModAsiName = "local_radio.asi";
    public const string ModIniName = "local_radio.ini";
    public const int MaxStations = 32;
    public const long MaxAudioBytes = 200L * 1024 * 1024;

    public static readonly string[] AudioExtensions =
        { ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".aac", ".wma", ".opus" };

    public static readonly string DataDir =
        Path.Combine(AppDataPaths.Root, "Radio");
    public static readonly string StationsRoot = Path.Combine(DataDir, "stations");
    public static readonly string StationDir = Path.Combine(StationsRoot, StationFolderName);
    public static readonly string LibraryPath = Path.Combine(DataDir, "library.json");
    public static readonly string SettingsPath = Path.Combine(DataDir, "radio_settings.json");
    public static readonly string ToolsDir = Path.Combine(DataDir, "tools");
    public static readonly string YtDlpPath = Path.Combine(ToolsDir, "yt-dlp.exe");
    public static readonly string TmpDir = Path.Combine(DataDir, "tmp");

    public const string YtDlpDownloadUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";

    private static readonly HttpClient Http = CreateHttp();
    private static readonly SemaphoreSlim YtDlpGate = new(1, 1);
    private static readonly Regex YtIdRegex = new(
        @"(?:v=|youtu\.be/|shorts/|embed/|live/|/watch\?.*v=)([A-Za-z0-9_-]{11})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex BareYtIdRegex = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.Compiled);

    private static HttpClient CreateHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("DaleelHub/2.1");
        return c;
    }

    // ===== Link parsing =====

    /// <summary>Canonicalises a pasted YouTube / web link. Returns "" when the input is not a usable http(s) link.</summary>
    public static string NormalizeLink(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim().Trim('<', '>', '"', '\'');
        if (s.Length == 0) return "";
        if (BareYtIdRegex.IsMatch(s)) return "https://www.youtube.com/watch?v=" + s;

        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (YtIdRegex.IsMatch(s) || s.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("youtu.be", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("music.youtube.com", StringComparison.OrdinalIgnoreCase) ||
                s.StartsWith("m.youtube.com", StringComparison.OrdinalIgnoreCase))
                s = "https://" + s;
            else
                return "";
        }

        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return "";
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "";

        string host = uri.Host.ToLowerInvariant();
        bool isYouTube = host == "youtu.be" || host.EndsWith(".youtube.com", StringComparison.Ordinal) || host == "youtube.com";
        if (isYouTube)
        {
            string id = ExtractYouTubeId(s);
            if (id.Length == 11) return "https://www.youtube.com/watch?v=" + id;
        }
        return uri.ToString();
    }

    public static string ExtractYouTubeId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        string s = url.Trim();
        if (BareYtIdRegex.IsMatch(s)) return s;
        var m = YtIdRegex.Match(s);
        return m.Success ? m.Groups[1].Value : "";
    }

    public static bool IsYouTube(string url) => ExtractYouTubeId(url).Length == 11;

    private static string MakeId(string normalizedUrl, string youtubeId)
    {
        if (youtubeId.Length == 11) return youtubeId;
        return "u" + Sha1Hex(normalizedUrl).Substring(0, 10);
    }

    public static string Sha1Hex(string text)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(text));
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    public static string SanitizeFileName(string? name, int maxLength = 80)
    {
        if (string.IsNullOrWhiteSpace(name)) return "أغنية";
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
        name = name.Replace(" | ", " - ");
        var sb = new StringBuilder(name.Length);
        bool lastSpace = false;
        foreach (char ch in name.Trim())
        {
            char c = char.IsControl(ch) ? ' ' : ch;
            if (invalid.Contains(c) || c == ':' || c == '/' || c == '\\' || c == '|' || c == '?' || c == '*' || c == '"' || c == '<' || c == '>')
                c = ' ';
            if (c == ' ')
            {
                if (lastSpace) continue;
                lastSpace = true;
            }
            else lastSpace = false;
            sb.Append(c);
        }
        string cleaned = sb.ToString().Trim().TrimEnd('.', ' ').Trim();
        if (cleaned.Length == 0) cleaned = "أغنية";
        if (cleaned.Length > maxLength) cleaned = cleaned[..maxLength].Trim();
        if (cleaned.Length == 0) cleaned = "أغنية";
        return cleaned;
    }

    public static bool IsSupportedAudio(string path) =>
        AudioExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    // ===== Library storage =====

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static RadioLibrary LoadLibrary()
    {
        var lib = new RadioLibrary();
        try
        {
            if (File.Exists(LibraryPath))
            {
                var parsed = JsonSerializer.Deserialize<RadioLibrary>(File.ReadAllText(LibraryPath, Encoding.UTF8));
                if (parsed?.Tracks != null) lib = parsed;
            }
        }
        catch { lib = new RadioLibrary(); }

        // A crash mid-download leaves "downloading" behind; treat it as pending so the UI can retry.
        foreach (var t in lib.Tracks)
        {
            if (t.Status == "downloading" || string.IsNullOrEmpty(t.Status)) t.Status = "pending";
            if (t.Status == "ready")
            {
                string p = Path.Combine(StationDir, t.FileName);
                if (string.IsNullOrEmpty(t.FileName) || !File.Exists(p))
                {
                    t.Status = "error";
                    t.Error = "الملف غير موجود في مجلد المحطة";
                    t.SizeBytes = 0;
                }
                else
                {
                    try { t.SizeBytes = new FileInfo(p).Length; } catch { }
                }
            }
        }

        // Import audio files dropped into the station folder by hand / by an older install.
        try
        {
            Directory.CreateDirectory(StationDir);
            var known = new HashSet<string>(lib.Tracks.Where(t => !string.IsNullOrEmpty(t.FileName)).Select(t => t.FileName), StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(StationDir).Where(IsSupportedAudio).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(file);
                if (known.Contains(name)) continue;
                long size = 0;
                try { size = new FileInfo(file).Length; } catch { }
                lib.Tracks.Add(new RadioTrack
                {
                    Id = "local-" + Sha1Hex(name.ToLowerInvariant()).Substring(0, 8),
                    Url = "",
                    Title = Path.GetFileNameWithoutExtension(file),
                    Author = StationDisplayName,
                    FileName = name,
                    Status = "ready",
                    SizeBytes = size,
                    AddedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    DownloadedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                });
            }
        }
        catch { }

        return lib;
    }

    public static void SaveLibrary(RadioLibrary lib)
    {
        Directory.CreateDirectory(DataDir);
        string json = JsonSerializer.Serialize(lib, JsonOpts);
        string tmp = LibraryPath + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, LibraryPath, overwrite: true);
    }

    public static RadioSettings LoadSettings()
    {
        var s = new RadioSettings();
        try
        {
            if (File.Exists(SettingsPath))
            {
                var parsed = JsonSerializer.Deserialize<RadioSettings>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                if (parsed != null) s = parsed;
            }
        }
        catch { s = new RadioSettings(); }
        s.Volume = Math.Clamp(double.IsNaN(s.Volume) ? 1.0 : s.Volume, 0.0, 1.0);
        s.ExteriorVolume = Math.Clamp(double.IsNaN(s.ExteriorVolume) ? 0.65 : s.ExteriorVolume, 0.0, 1.0);
        return s;
    }

    public static void SaveSettings(RadioSettings settings)
    {
        settings.Volume = Math.Clamp(double.IsNaN(settings.Volume) ? 1.0 : settings.Volume, 0.0, 1.0);
        settings.ExteriorVolume = Math.Clamp(double.IsNaN(settings.ExteriorVolume) ? 0.65 : settings.ExteriorVolume, 0.0, 1.0);
        Directory.CreateDirectory(DataDir);
        string tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts), new UTF8Encoding(false));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    // ===== Title lookup =====

    private static readonly Regex TitleNoiseRegex = new(
        @"(?i)\s*(?:\(\s*(?:official\s*(?:music\s*)?video|official\s*audio|lyric(?:s)?\s*video|audio|clip\s*(?:oficial|رسمي)|كليب\s*رسمي|تصوير|حصري|hd|4k|live|remastered|version|opacity|lyrics)\b[^)]*\)|\[\s*[^\]]*(?:official|audio|lyrics?|hd|4k|clip|video)[^\]]*\])",
        RegexOptions.Compiled);

    /// <summary>Strips YouTube upload clutter and normalises Arabic presentation forms / tatweel for clean RTL labels.</summary>
    public static string TidyTitle(string? raw, string? author = null)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Normalize(NormalizationForm.FormKC);
        s = s.Replace('\u0640', '\0'); // tatweel (ـ)
        s = s.Replace("\0", "");
        s = TitleNoiseRegex.Replace(s, "");
        s = s.Replace(" | ", "\u0001");
        var segments = s.Split('\u0001', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
        if (segments.Length > 1)
        {
            var keep = new List<string>(segments.Length);
            foreach (string seg in segments)
            {
                if (IsTitleNoiseSegment(seg)) continue;
                keep.Add(seg);
            }
            if (author != null && keep.Count > 1)
            {
                string last = keep[^1];
                if (AuthorCovers(last, author)) keep.RemoveAt(keep.Count - 1);
            }
            s = string.Join(" | ", keep);
        }
        int dashTopic = s.LastIndexOf(" - Topic", StringComparison.OrdinalIgnoreCase);
        if (dashTopic > 0) s = s[..dashTopic];
        int bullet = s.IndexOf(" • ", StringComparison.Ordinal);
        if (bullet > 0) s = s[..bullet];
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (char c in s.Trim())
        {
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        return sb.ToString().Trim().Trim('-', '|', '»', '«', '–', ':', '.', ' ').Trim();
    }

    private static bool IsTitleNoiseSegment(string segment)
    {
        string s = segment.Trim(' ', '-', '|', '»', '«', '–', ':', '.', ')', ']', '(', '[');
        return s.Length == 0 || Regex.IsMatch(s, @"^(?:official\s*(?:music\s*)?video|official\s*audio|lyrics?\s*video|lyrics?|audio|clip|topic|hd|4k|live|remastered|verse|instrumental|كليب|رسمي|حصري|تصوير)\b", RegexOptions.IgnoreCase);
    }

    private static bool AuthorCovers(string segment, string author)
    {
        string a = author.Trim();
        if (a.Length == 0) return false;
        string l = segment.Trim();
        if (l.Length == 0) return true;
        if (string.Equals(l, a, StringComparison.OrdinalIgnoreCase)) return true;
        if (a.StartsWith(l, StringComparison.OrdinalIgnoreCase) || l.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return true;
        // YouTube often appends just the channel name ("Klash") next to the channel handle ("KlashFans").
        string aCore = Regex.Replace(a, @"(?i)\s*(topic|official|vevo)$", "");
        return aCore.StartsWith(l, StringComparison.OrdinalIgnoreCase) || l.StartsWith(aCore, StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<(string Title, string Author)> FetchTitleAsync(string url, CancellationToken ct = default)
    {
        string ytId = ExtractYouTubeId(url);
        if (ytId.Length == 11)
        {
            try
            {
                string oembed = "https://www.youtube.com/oembed?url=" + Uri.EscapeDataString("https://www.youtube.com/watch?v=" + ytId) + "&format=json";
                using var resp = await Http.GetAsync(oembed, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(body);
                    string title = doc.RootElement.TryGetProperty("title", out var t) ? (t.GetString() ?? "") : "";
                    string author = doc.RootElement.TryGetProperty("author_name", out var a) ? (a.GetString() ?? "") : "";
                    title = TidyTitle(title);
                    if (title.Length > 0) return (title, author.Trim());
                }
            }
            catch { /* fall through to yt-dlp */ }
        }

        // Non-YouTube links (or oEmbed blocked): ask yt-dlp for metadata.
        try
        {
            string ytdlp = await EnsureYtDlpAsync(ct).ConfigureAwait(false);
            var run = await RunProcessAsync(ytdlp,
                $"--no-playlist --no-warnings --skip-download --print \"%(title)s\\t%(uploader)s\" \"{url}\"",
                ct, 45000).ConfigureAwait(false);
            if (run.ExitCode == 0)
            {
                string line = run.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
                int tab = line.IndexOf('\t');
                string title = (tab >= 0 ? line[..tab] : line).Trim();
                string author = (tab >= 0 ? line[(tab + 1)..] : "").Trim();
                title = TidyTitle(title);
                if (title.Length > 0) return (title, author);
            }
        }
        catch { }

        return ("", "");
    }

    // ===== yt-dlp + ffmpeg =====

    public static string? FindYtDlpOnDisk()
    {
        if (File.Exists(YtDlpPath)) return YtDlpPath;

        string? env = Environment.GetEnvironmentVariable("GTA6_YTDLP");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        string? pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), "yt-dlp.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    public static async Task<string> EnsureYtDlpAsync(CancellationToken ct = default)
    {
        string? existing = FindYtDlpOnDisk();
        if (existing != null)
        {
            // Keep the bundled copy present so the mod's own tools lookup and later runs stay self-contained.
            if (!string.Equals(existing, YtDlpPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(ToolsDir);
                    if (!File.Exists(YtDlpPath) || new FileInfo(YtDlpPath).Length < 1024 * 1024)
                        File.Copy(existing, YtDlpPath, overwrite: true);
                    return File.Exists(YtDlpPath) ? YtDlpPath : existing;
                }
                catch { return existing; }
            }
            return existing;
        }

        await YtDlpGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(YtDlpPath) && new FileInfo(YtDlpPath).Length > 1024 * 1024) return YtDlpPath;

            Directory.CreateDirectory(ToolsDir);
            string tmp = YtDlpPath + ".tmp";
            using (var resp = await Http.GetAsync(YtDlpDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                if (!resp.IsSuccessStatusCode)
                    throw new Exception($"تعذر تنزيل yt-dlp (HTTP {(int)resp.StatusCode}).");
                await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await resp.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
                }
            }
            var fi = new FileInfo(tmp);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("ملف yt-dlp المنزَّل غير صالح.");
            File.Move(tmp, YtDlpPath, overwrite: true);
            return YtDlpPath;
        }
        finally { YtDlpGate.Release(); }
    }

    public static string? FindFfmpeg()
    {
        string? env = Environment.GetEnvironmentVariable("FFMPEG_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;

        string? pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }

        try
        {
            string pkgs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(pkgs))
            {
                foreach (string pkg in Directory.EnumerateDirectories(pkgs, "Gyan.FFmpeg*"))
                {
                    string[] hits = Directory.GetFiles(pkg, "ffmpeg.exe", SearchOption.AllDirectories);
                    if (hits.Length > 0) return hits[0];
                }
            }
        }
        catch { }
        return null;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunProcessAsync(
        string exe, string args, CancellationToken ct, int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = new Process { StartInfo = psi };
        if (!p.Start()) return (-1, "", "could not start process");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        try
        {
            await p.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw;
            return (-2, "", "انتهت مدة الانتظار");
        }
        string so = await outTask.ConfigureAwait(false);
        string se = await errTask.ConfigureAwait(false);
        return (p.ExitCode, so, se);
    }

    // ===== Download pipeline =====

    /// <summary>Downloads one track into the station folder and updates the track in place.</summary>
    public static async Task DownloadTrackAsync(RadioTrack track, Action<string>? log = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(StationDir);
        Directory.CreateDirectory(TmpDir);
        string tmp = Path.Combine(TmpDir, track.Id.Length > 0 ? track.Id : Sha1Hex(track.Url).Substring(0, 10));
        bool completed = false;
        try
        {
            // Keep .part files across attempts so a retry resumes instead of starting from zero.
            Directory.CreateDirectory(tmp);
            foreach (string junk in Directory.EnumerateFiles(tmp)
                         .Where(f => f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) ||
                                     f.EndsWith(".temp", StringComparison.OrdinalIgnoreCase)))
            {
                try { File.Delete(junk); } catch { }
            }

            string ytdlp = await EnsureYtDlpAsync(ct).ConfigureAwait(false);
            string outPattern = Path.Combine(tmp, "track.%(ext)s");
            string args =
                $"--no-playlist --no-warnings --no-progress --no-overwrites " +
                $"--retries 2 --fragment-retries 2 --socket-timeout 20 " +
                $"--no-write-info-json --no-write-thumbnail --no-write-subs " +
                $"-f \"bestaudio[ext=m4a]/bestaudio[ext=mp3]/bestaudio[ext=ogg]/bestaudio[ext=opus]/bestaudio\" " +
                $"-o \"{outPattern}\" \"{track.Url}\"";
            var run = await RunProcessAsync(ytdlp, args, ct, 600000).ConfigureAwait(false);
            if (run.ExitCode != 0)
            {
                var lines = (run.StdErr + "\n" + run.StdOut).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                string err = lines.LastOrDefault(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
                    ?? lines.LastOrDefault(l => !l.StartsWith("[", StringComparison.Ordinal))
                    ?? lines.LastOrDefault()
                    ?? $"yt-dlp exit {run.ExitCode}";
                throw new Exception("فشل تنزيل الرابط: " + err);
            }

            string? downloaded = Directory.EnumerateFiles(tmp)
                .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                            !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) &&
                            !f.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();
            if (downloaded == null) throw new Exception("لم يُنتج yt-dlp أي ملف صوتي.");

            string ext = Path.GetExtension(downloaded).ToLowerInvariant();
            if (!AudioExtensions.Contains(ext))
            {
                string ffmpeg = FindFfmpeg() ?? throw new Exception($"صيغة التنزيل ({ext.TrimStart('.')}) غير مدعومة في محرك الراديو، و ffmpeg غير موجود لتحويلها.");
                string converted = Path.Combine(tmp, "track.m4a");
                var conv = await RunProcessAsync(ffmpeg,
                    $"-y -hide_banner -loglevel error -i \"{downloaded}\" -vn -c:a aac -b:a 192k \"{converted}\"",
                    ct, 300000).ConfigureAwait(false);
                if (conv.ExitCode != 0 || !File.Exists(converted))
                    throw new Exception("فشل تحويل الصوت إلى m4a: " + (conv.StdErr.Trim().Length > 0 ? conv.StdErr.Trim() : "ffmpeg error"));
                downloaded = converted;
                ext = ".m4a";
            }

            long size = new FileInfo(downloaded).Length;
            if (size <= 0) throw new Exception("الملف المنزَّل فارغ.");
            if (size > MaxAudioBytes) throw new Exception($"حجم الملف ({size / 1024.0 / 1024.0:F1} MB) يتجاوز الحد المسموح.");

            string title = string.IsNullOrWhiteSpace(track.Title) || track.Title.StartsWith("أغنية ", StringComparison.Ordinal)
                ? "أغنية"
                : track.Title;
            string targetName = PickAvailableName(title + ext, track.FileName);
            string targetPath = Path.Combine(StationDir, targetName);

            if (!string.Equals(track.FileName, targetName, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrEmpty(track.FileName))
            {
                string oldPath = Path.Combine(StationDir, track.FileName);
                try { if (File.Exists(oldPath)) File.Delete(oldPath); } catch { }
            }
            File.Move(downloaded, targetPath, overwrite: true);

            track.FileName = targetName;
            track.SizeBytes = size;
            track.Status = "ready";
            track.Error = "";
            track.DownloadedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            completed = true;
            SyncStation();
            log?.Invoke($"تم تنزيل: {track.Title}  ({size / 1024.0 / 1024.0:F1} MB)");
        }
        catch (Exception ex)
        {
            track.Status = "error";
            track.Error = ex.Message;
            log?.Invoke($"فشل: {track.Title} — {ex.Message}");
            throw;
        }
        finally
        {
            if (completed)
            {
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); } catch { }
            }
            else
            {
                // Keep only the resumable .part; discard other scratch files.
                try
                {
                    if (Directory.Exists(tmp))
                    {
                        foreach (string junk in Directory.EnumerateFiles(tmp)
                                     .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase)))
                        {
                            try { File.Delete(junk); } catch { }
                        }
                    }
                }
                catch { }
            }
        }
    }

    /// <summary>Renames any messy stored titles (YouTube clutter) and their audio files to their tidy form.</summary>
    public static int TidyLibraryTitles(RadioLibrary lib)
    {
        int changed = 0;
        foreach (RadioTrack t in lib.Tracks)
        {
            string tidy = TidyTitle(t.Title, t.Author);
            if (tidy.Length == 0 || string.Equals(tidy, t.Title, StringComparison.Ordinal)) continue;
            try { RenameTrackFile(t, tidy); changed++; }
            catch { }
        }
        if (changed > 0) SaveLibrary(lib);
        return changed;
    }

    /// <summary>Returns a file name that does not clash with another file in the station folder.</summary>
    private static string PickAvailableName(string desired, string currentFileName)
    {
        string rawBase = Path.GetFileNameWithoutExtension(desired) ?? "";
        string baseName = SanitizeFileName(rawBase, maxLength: 80);
        string ext = Path.GetExtension(desired) ?? "";
        ext = ext.Trim();
        if (ext.Length == 0 || ext.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ext = ".m4a";
        ext = "." + ext.TrimStart('.').ToLowerInvariant();
        if (!IsSupportedAudio("x" + ext)) ext = ".m4a";
        if (baseName.Length == 0) baseName = SanitizeFileName("أغنية", maxLength: 80);
        string candidate = baseName + ext;
        for (int i = 2; i < 1000; i++)
        {
            if (string.Equals(candidate, currentFileName, StringComparison.OrdinalIgnoreCase)) return candidate;
            if (!File.Exists(Path.Combine(StationDir, candidate))) return candidate;
            candidate = $"{baseName} ({i}){ext}";
        }
        return $"{baseName} ({DateTime.Now.Ticks % 10000}){ext}";
    }

    /// <summary>Renames the audio file on disk to match a new display title.</summary>
    public static void RenameTrackFile(RadioTrack track, string newTitle)
    {
        string title = (newTitle ?? "").Trim();
        if (title.Length == 0) title = string.IsNullOrEmpty(track.Author) ? "أغنية" : track.Author;
        title = SanitizeFileName(TidyTitle(title, track.Author));
        track.Title = title;

        if (track.Status != "ready" || string.IsNullOrEmpty(track.FileName)) return;
        string oldPath = Path.Combine(StationDir, track.FileName);
        if (!File.Exists(oldPath)) return;

        string ext = Path.GetExtension(track.FileName);
        string desired = title + ext;
        if (string.Equals(Path.GetFileNameWithoutExtension(desired), Path.GetFileNameWithoutExtension(track.FileName), StringComparison.Ordinal))
        {
            // Same name modulo invalid-char cleanup — only move if the exact file name differs.
            if (string.Equals(desired, track.FileName, StringComparison.Ordinal)) return;
        }
        string targetName = PickAvailableName(desired, track.FileName);
        if (string.Equals(targetName, track.FileName, StringComparison.Ordinal)) return;
        string targetPath = Path.Combine(StationDir, targetName);
        File.Move(oldPath, targetPath, overwrite: false);
        track.FileName = targetName;
    }

    // ===== Station folder =====

    /// <summary>Keeps icon.png + station.ini in sync with the launcher's embedded brand assets.</summary>
    public static void SyncStation(Action<string>? log = null)
    {
        Directory.CreateDirectory(StationDir);
        Directory.CreateDirectory(StationsRoot);
        Directory.CreateDirectory(TmpDir);

        try
        {
            byte[] icon = LocalizationCore.Resource("logo-daleel-icon.png");
            string iconPath = Path.Combine(StationDir, "icon.png");
            bool write = true;
            if (File.Exists(iconPath))
            {
                try
                {
                    byte[] existing = File.ReadAllBytes(iconPath);
                    write = existing.Length != icon.Length || !existing.AsSpan().SequenceEqual(icon);
                }
                catch { write = true; }
            }
            if (write) File.WriteAllBytes(iconPath, icon);
        }
        catch (Exception ex)
        {
            log?.Invoke("تعذر كتابة أيقونة المحطة: " + ex.Message);
        }

        var prefs = LoadSettings();
        string ini =
            "name = " + StationDisplayName + "\n" +
            "shuffle = " + BoolIni(prefs.Shuffle) + "\n" +
            "volume = " + prefs.Volume.ToString("0.00", CultureInfo.InvariantCulture) + "\n" +
            "exterior_volume = " + prefs.ExteriorVolume.ToString("0.00", CultureInfo.InvariantCulture) + "\n" +
            "radio_clock = " + BoolIni(prefs.RadioClock) + "\n" +
            "order = 1\n";
        string iniPath = Path.Combine(StationDir, "station.ini");
        try
        {
            string existing = File.Exists(iniPath) ? File.ReadAllText(iniPath, Encoding.UTF8) : "";
            if (!string.Equals(existing, ini, StringComparison.Ordinal))
                File.WriteAllText(iniPath, ini, new UTF8Encoding(false));
        }
        catch { }
    }

    // ===== Mod installation =====

    private static string BoolIni(bool value) => value ? "true" : "false";

    private static string BuildModIni(string stationsDir)
    {
        var prefs = LoadSettings();
        var sb = new StringBuilder();
        sb.AppendLine("# GTA VI Local Multi-Station Radio Configuration — installed by Daleel Hub");
        sb.AppendLine("# Stations live in the Daleel Hub data folder so VODKA and Suspect share one library.");
        sb.AppendLine();
        sb.AppendLine("[general]");
        sb.AppendLine("stations_dir = " + stationsDir);
        sb.AppendLine("shuffle = " + BoolIni(prefs.Shuffle));
        sb.AppendLine("radio_clock = " + BoolIni(prefs.RadioClock));
        sb.AppendLine("remember_position = true");
        sb.AppendLine("album_art = true");
        sb.AppendLine("show_hud = " + BoolIni(prefs.ShowHud));
        sb.AppendLine("hud_x = 0.50");
        sb.AppendLine("hud_y = 0.285");
        sb.AppendLine("wheel_order = alphabetical");
        sb.AppendLine();
        sb.AppendLine("[audio]");
        sb.AppendLine("volume = " + prefs.Volume.ToString("0.00", CultureInfo.InvariantCulture));
        sb.AppendLine("exterior_volume = " + prefs.ExteriorVolume.ToString("0.00", CultureInfo.InvariantCulture));
        sb.AppendLine("normalize_lufs = true");
        sb.AppendLine("target_lufs = -14.0");
        sb.AppendLine();
        sb.AppendLine("[controls]");
        sb.AppendLine("next_key = End");
        sb.AppendLine("prev_key = Home");
        sb.AppendLine("pause_key = Pause");
        sb.AppendLine("vol_up_key = =");
        sb.AppendLine("vol_down_key = -");
        sb.AppendLine("rescan_key = F9");
        sb.AppendLine("controller_wheel_skip = true");
        sb.AppendLine();
        sb.AppendLine("[streaming]");
        sb.AppendLine("enabled = false");
        sb.AppendLine("mode = auto");
        return sb.ToString();
    }

    private static void InstallModInto(string launcherName, string modsDir, Action<string>? log)
    {
        Directory.CreateDirectory(modsDir);
        File.WriteAllBytes(Path.Combine(modsDir, ModAsiName), LocalizationCore.Resource("local_radio.asi"));
        File.WriteAllText(Path.Combine(modsDir, ModIniName), BuildModIni(StationDir), new UTF8Encoding(false));

        // Pre-create an empty mods\stations so local_radio.asi's ensure_default_files() never seeds
        // the sample "My Radio" folder next to the .asi.
        string dummy = Path.Combine(modsDir, "stations");
        Directory.CreateDirectory(dummy);
        try
        {
            string sample = Path.Combine(dummy, "My Radio");
            if (Directory.Exists(sample))
            {
                bool hasAudio = Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories).Any(IsSupportedAudio);
                bool onlySeed = !hasAudio && Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories)
                    .All(f => string.Equals(Path.GetFileName(f), "PUT_MUSIC_HERE.txt", StringComparison.OrdinalIgnoreCase));
                if (onlySeed) Directory.Delete(sample, recursive: true);
            }
        }
        catch { }

        log?.Invoke($"تم تثبيت مود الراديو في {launcherName}: {Path.Combine(modsDir, ModAsiName)}");
        log?.Invoke($"  stations_dir = {StationDir}");
    }

    /// <summary>Installs SyncStation + the mod into every available launcher. Returns the launcher names written.</summary>
    public static List<string> InstallMod(Settings cfg, Action<string>? log = null)
    {
        SyncStation(log);
        var targets = new List<string>();

        if (IsVodkaReady(cfg.VodkaDir))
        {
            InstallModInto("VODKA", Path.Combine(cfg.VodkaDir.Trim(), "mods"), log);
            targets.Add("VODKA");
        }
        if (IsSuspectReady(cfg.SuspectDir))
        {
            InstallModInto("Suspect", Path.Combine(cfg.SuspectDir.Trim(), "mods"), log);
            targets.Add("Suspect");
        }

        if (targets.Count == 0)
            throw new InvalidOperationException("لم يتم العثور على VODKA أو Suspect مثبّت على الجهاز — حدد مسار أحدهما أولاً.");

        log?.Invoke("تم تثبيت الراديو. شغّل اللعبة من اللانشر وستجد محطة «راديو دَليل» في عجلة الراديو.");
        return targets;
    }

    /// <summary>Persists radio preferences and applies them to station.ini and every installed mod ini.</summary>
    public static void ApplySettings(Settings cfg, RadioSettings prefs)
    {
        SaveSettings(prefs);
        SyncStation();

        var candidates = new[] { cfg.VodkaDir, cfg.SuspectDir };
        foreach (string? dir in candidates)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            string iniPath = Path.Combine(dir.Trim(), "mods", ModIniName);
            if (!File.Exists(iniPath)) continue;
            try
            {
                var lines = File.ReadAllLines(iniPath, Encoding.UTF8);
                string section = "";
                string volume = prefs.Volume.ToString("0.00", CultureInfo.InvariantCulture);
                string exterior = prefs.ExteriorVolume.ToString("0.00", CultureInfo.InvariantCulture);
                bool foundExterior = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                    {
                        section = trimmed.Substring(1, trimmed.Length - 2).Trim().ToLowerInvariant();
                        continue;
                    }
                    if (trimmed.Length == 0 || trimmed.StartsWith('#') || trimmed.StartsWith(';')) continue;
                    int eq = trimmed.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = trimmed.Substring(0, eq).Trim().ToLowerInvariant();
                    string? value = key switch
                    {
                        "stations_dir" when section == "general" => StationDir,
                        "shuffle" when section == "general" => BoolIni(prefs.Shuffle),
                        "radio_clock" when section == "general" => BoolIni(prefs.RadioClock),
                        "show_hud" when section == "general" => BoolIni(prefs.ShowHud),
                        "volume" when section == "audio" => volume,
                        "exterior_volume" when section == "audio" => exterior,
                        _ => null,
                    };
                    if (value != null)
                    {
                        if (key == "exterior_volume") foundExterior = true;
                        lines[i] = key + " = " + value;
                    }
                }
                if (!foundExterior)
                {
                    var patched = new List<string>(lines.Length + 2);
                    bool inAudio = false;
                    foreach (string line in lines)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                        {
                            if (inAudio) patched.Add("exterior_volume = " + exterior);
                            inAudio = string.Equals(trimmed.Substring(1, trimmed.Length - 2).Trim(), "audio", StringComparison.OrdinalIgnoreCase);
                        }
                        patched.Add(line);
                    }
                    if (inAudio) patched.Add("exterior_volume = " + exterior);
                    lines = patched.ToArray();
                }
                File.WriteAllLines(iniPath, lines, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public static bool IsVodkaReady(string? vodkaDir) =>
        !string.IsNullOrWhiteSpace(vodkaDir) && File.Exists(Path.Combine(vodkaDir.Trim(), "vodka.exe"));

    public static bool IsSuspectReady(string? suspectDir) =>
        !string.IsNullOrWhiteSpace(suspectDir) && LocalizationCore.IsSuspectDir(suspectDir.Trim());

    public static bool IsModInstalledIn(string? launcherDir)
    {
        if (string.IsNullOrWhiteSpace(launcherDir)) return false;
        string mods = Path.Combine(launcherDir.Trim(), "mods");
        if (!File.Exists(Path.Combine(mods, ModAsiName))) return false;
        if (!File.Exists(Path.Combine(mods, ModIniName))) return false;
        if (!Directory.Exists(Path.Combine(mods, "stations"))) return false;
        try
        {
            string ini = File.ReadAllText(Path.Combine(mods, ModIniName), Encoding.UTF8);
            return ini.IndexOf("stations_dir", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch { return false; }
    }

    public static RadioInstallState GetInstallState(Settings cfg) => new(
        IsVodkaReady(cfg.VodkaDir),
        IsSuspectReady(cfg.SuspectDir),
        IsModInstalledIn(cfg.VodkaDir),
        IsModInstalledIn(cfg.SuspectDir));

    // ===== CLI =====

    private static void CliOut(List<string> lines, string line)
    {
        lines.Add(line);
        try { Console.WriteLine(line); } catch { }
    }

    public static int RunCli(string[] args)
    {
        var output = new List<string>();
        var lib = LoadLibrary();
        int code = 0;
        try
        {
            SyncStation(m => CliOut(output, m));
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                switch (a)
                {
                    case "--radio-add" when i + 1 < args.Length:
                    {
                        string raw = args[++i];
                        string link = NormalizeLink(raw);
                        if (link.Length == 0)
                        {
                            CliOut(output, "ERROR رابط غير صالح: " + raw);
                            code = 1;
                            break;
                        }
                        string ytId = ExtractYouTubeId(link);
                        string id = MakeId(link, ytId);
                        var existing = lib.Tracks.FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)
                                                                   || string.Equals(NormalizeLink(t.Url), link, StringComparison.OrdinalIgnoreCase));
                        RadioTrack track;
                        if (existing != null)
                        {
                            track = existing;
                            CliOut(output, "SKIP موجود مسبقاً: " + (track.Title.Length > 0 ? track.Title : link));
                        }
                        else
                        {
                            track = new RadioTrack
                            {
                                Id = id,
                                Url = link,
                                Title = "",
                                Author = "",
                                Status = "pending",
                                AddedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                            };
                            lib.Tracks.Add(track);
                            SaveLibrary(lib);
                        }

                        if (track.Status != "ready" || string.IsNullOrEmpty(track.FileName) || !File.Exists(Path.Combine(StationDir, track.FileName)))
                        {
                            if (string.IsNullOrWhiteSpace(track.Title))
                            {
                                var (title, author) = FetchTitleAsync(link).GetAwaiter().GetResult();
                                track.Author = author;
                                track.Title = title.Length > 0 ? title : (ytId.Length == 11 ? "أغنية يوتيوب " + ytId : "أغنية");
                                SaveLibrary(lib);
                            }
                            CliOut(output, $"ADD {link} | {track.Title} | {track.Author}");
                            DownloadTrackAsync(track, m => CliOut(output, "  " + m)).GetAwaiter().GetResult();
                            SaveLibrary(lib);
                            CliOut(output, $"OK {track.Status} | {track.Title} | {track.FileName} | {track.SizeBytes}");
                        }
                        break;
                    }
                    case "--radio-install":
                    {
                        var cfg = LocalizationCore.LoadSettings();
                        for (int j = 1; j < args.Length; j++)
                        {
                            if (args[j].Equals("--vodka", StringComparison.OrdinalIgnoreCase) && j + 1 < args.Length) cfg.VodkaDir = args[j + 1];
                            if (args[j].Equals("--suspect", StringComparison.OrdinalIgnoreCase) && j + 1 < args.Length) cfg.SuspectDir = args[j + 1];
                        }
                        LocalizationCore.AutoDetect(cfg, out _, out _, out _);
                        var targets = InstallMod(cfg, m => CliOut(output, m));
                        CliOut(output, "INSTALLED " + string.Join(", ", targets));
                        break;
                    }
                    case "--radio-list":
                    {
                        CliOut(output, $"STATION {StationDir}");
                        CliOut(output, $"TRACKS {lib.Tracks.Count}");
                        for (int n = 0; n < lib.Tracks.Count; n++)
                        {
                            var t = lib.Tracks[n];
                            CliOut(output, $"{n + 1}. [{t.Status}] {t.Title} | {t.Author} | {t.FileName} | {t.SizeBytes} | {t.Url} | {t.Error}");
                        }
                        break;
                    }
                    case "--radio-tidy":
                    {
                        foreach (RadioTrack t in lib.Tracks)
                            CliOut(output, $"CHECK [{t.Status}] '{t.Title}' -> '{TidyTitle(t.Title, t.Author)}'");
                        int tidied = TidyLibraryTitles(lib);
                        CliOut(output, $"TIDY {tidied}");
                        break;
                    }
                    case "--radio-rename" when i + 2 < args.Length:
                    {
                        int idx = int.Parse(args[++i], CultureInfo.InvariantCulture) - 1;
                        string newTitle = args[++i];
                        if (idx < 0 || idx >= lib.Tracks.Count) { CliOut(output, "ERROR رقم أغنية غير صحيح"); code = 1; break; }
                        var t = lib.Tracks[idx];
                        RenameTrackFile(t, newTitle);
                        SaveLibrary(lib);
                        CliOut(output, $"RENAMED {t.Title} | {t.FileName}");
                        break;
                    }
                    case "--radio-remove" when i + 1 < args.Length:
                    {
                        int idx = int.Parse(args[++i], CultureInfo.InvariantCulture) - 1;
                        if (idx < 0 || idx >= lib.Tracks.Count) { CliOut(output, "ERROR رقم أغنية غير صحيح"); code = 1; break; }
                        var t = lib.Tracks[idx];
                        try
                        {
                            if (!string.IsNullOrEmpty(t.FileName))
                            {
                                string p = Path.Combine(StationDir, t.FileName);
                                if (File.Exists(p)) File.Delete(p);
                            }
                        }
                        catch { }
                        lib.Tracks.RemoveAt(idx);
                        SaveLibrary(lib);
                        CliOut(output, $"REMOVED {t.Title}");
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CliOut(output, "ERROR " + ex.Message);
            code = 1;
        }
        finally
        {
            string? outFile = Environment.GetEnvironmentVariable("GTA6_RADIO_TEST_OUT");
            if (!string.IsNullOrEmpty(outFile))
            {
                try { File.WriteAllLines(outFile, output, new UTF8Encoding(false)); } catch { }
            }
        }
        return code;
    }
}
