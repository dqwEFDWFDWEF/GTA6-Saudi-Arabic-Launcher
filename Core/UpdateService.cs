using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DaleelHub.Core;

public sealed class UpdateInfo
{
    public bool Available { get; init; }
    public Version Current { get; init; } = new(0, 0);
    public Version Latest { get; init; } = new(0, 0);
    public string ReleaseName { get; init; } = "";
    public string Tag { get; init; } = "";
    public string? DownloadUrl { get; init; }
    public string? Digest { get; init; }
    public long SizeBytes { get; init; }
    public string? AssetName { get; init; }
    public string? Error { get; init; }
    public bool Failed => !string.IsNullOrEmpty(Error);
}

public static class UpdateService
{
    public const string DefaultRepoUrl = "https://github.com/dqwEFDWFDWEF/GTA6-Saudi-Arabic-Launcher";
    // The repo is public: no token is needed to read releases. Older builds embedded a
    // token that GitHub revoked when the repo went public; never send it (or a stored
    // copy of it) because an invalid Authorization header turns public reads into 401.
    public const string RevokedLegacyToken = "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";

    public static string EffectiveToken(string? storedToken)
    {
        string t = (storedToken ?? "").Trim();
        if (t.Length == 0 || string.Equals(t, RevokedLegacyToken, StringComparison.Ordinal))
            return "";
        return t;
    }

    private static readonly Regex RepoRegex = new(
        @"^(?:https?://)?(?:www\.)?github\.com/(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+)(?:/.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ShortRegex = new(
        @"^(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+)$",
        RegexOptions.Compiled);

    public static string CurrentVersionLabel =>
        NormalizeVersion(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(2, 0, 0));

    public static Version CurrentVersion =>
        ParseVersion(CurrentVersionLabel) ?? new Version(2, 0, 0);

    private static string NormalizeVersion(Version v) =>
        $"{v.Major}.{Math.Max(0, v.Minor)}.{Math.Max(0, Math.Max(0, v.Build))}";

    /// <summary>Accepts "owner/repo", "https://github.com/owner/repo", or ".../releases/latest".</summary>
    public static bool TryParseRepo(string? input, out string owner, out string repo)
    {
        owner = "";
        repo = "";
        string s = (input ?? "").Trim().TrimEnd('/');
        if (s.Length == 0) return false;
        var m = RepoRegex.Match(s);
        if (!m.Success) m = ShortRegex.Match(s);
        if (!m.Success) return false;
        owner = m.Groups["owner"].Value;
        repo = m.Groups["repo"].Value;
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            repo = repo[..^4];
        return owner.Length > 0 && repo.Length > 0;
    }

    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        string s = tag.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) s = s[..cut];
        if (Version.TryParse(s, out var v)) return v;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int major))
            return new Version(major, 0, 0);
        return null;
    }

    private static HttpClient MakeClient(string? token = null)
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("DaleelHub/" + CurrentVersionLabel);
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(token))
        {
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            c.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        }
        return c;
    }

    public static async Task<UpdateInfo> CheckForUpdateAsync(
        string repoUrl,
        Version? currentOverride = null,
        string? token = null,
        CancellationToken ct = default)
    {
        var current = currentOverride ?? CurrentVersion;
        if (!TryParseRepo(repoUrl, out string owner, out string repo))
            return new UpdateInfo { Current = current, Error = "رابط GitHub غير صالح. استخدم شكل https://github.com/owner/repo" };

        try
        {
            string effective = EffectiveToken(token);
            using var http = MakeClient(effective);
            string api = $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
            using var resp = await http.GetAsync(api, ct).ConfigureAwait(false);
            string? body = null;
            if ((resp.StatusCode == System.Net.HttpStatusCode.Unauthorized
                 || resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                && effective.Length > 0)
            {
                // A stale token must not break update checks on a public repo.
                using var anon = MakeClient(null);
                using var retry = await anon.GetAsync(api, ct).ConfigureAwait(false);
                if (!retry.IsSuccessStatusCode)
                    return new UpdateInfo { Current = current, Error = $"GitHub رجع خطأ {(int)retry.StatusCode}." };
                body = await retry.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            else if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                string hint = effective.Length == 0
                    ? " إذا كان المستودع خاصاً أضف توكن GitHub."
                    : " تأكد أن التوكن يملك صلاحية قراءة المستودع.";
                return new UpdateInfo { Current = current, Error = $"ما لقيت أي إصدار منشور في {owner}/{repo}.{hint}" };
            }
            else if (!resp.IsSuccessStatusCode)
            {
                return new UpdateInfo { Current = current, Error = $"GitHub رجع خطأ {(int)resp.StatusCode}." };
            }
            body ??= await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "") : "";
            string name = root.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
            string htmlUrl = root.TryGetProperty("html_url", out var h) ? (h.GetString() ?? "") : "";
            var latest = ParseVersion(tag) ?? ParseVersion(name);
            if (latest == null)
                return new UpdateInfo { Current = current, Tag = tag, Error = $"تعذر قراءة رقم الإصدار من الوسم \"{tag}\"." };

            string? dl = null, digest = null, assetName = null;
            long size = 0;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                JsonElement? exe = null, zip = null;
                foreach (var a in assets.EnumerateArray())
                {
                    string an = a.TryGetProperty("name", out var anp) ? (anp.GetString() ?? "") : "";
                    if (an.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        // The release also ships a setup wizard; self-update only swaps the portable launcher exe.
                        bool isSetup = an.Contains("setup", StringComparison.OrdinalIgnoreCase)
                                       || an.Contains("installer", StringComparison.OrdinalIgnoreCase);
                        if (!isSetup) exe ??= a;
                    }
                    else if (an.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { zip ??= a; }
                }
                var pick = exe ?? zip;
                if (pick.HasValue)
                {
                    var a = pick.Value;
                    assetName = a.GetProperty("name").GetString();
                    dl = a.GetProperty("browser_download_url").GetString();
                    if (a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
                        digest = dg.GetString();
                    if (a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long parsed)) size = parsed;
                }

                // GitHub may omit the digest on older uploads; fall back to a checksum asset if published.
                if (string.IsNullOrWhiteSpace(digest))
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        string an = a.TryGetProperty("name", out var cp) ? (cp.GetString() ?? "") : "";
                        bool isChecksum = an.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)
                                          || an.Contains("sha256", StringComparison.OrdinalIgnoreCase)
                                          || an.Contains("checksum", StringComparison.OrdinalIgnoreCase);
                        if (!isChecksum) continue;
                        string? curl = a.TryGetProperty("browser_download_url", out var cu) ? cu.GetString() : null;
                        if (string.IsNullOrEmpty(curl)) continue;
                        try
                        {
                            string txt = await http.GetStringAsync(curl, ct).ConfigureAwait(false);
                            digest = ParseChecksum(txt, assetName);
                            if (!string.IsNullOrWhiteSpace(digest)) break;
                        }
                        catch { }
                    }
                }
            }

            bool newer = latest > current;
            return new UpdateInfo
            {
                Available = newer,
                Current = current,
                Latest = latest,
                ReleaseName = string.IsNullOrWhiteSpace(name) ? tag : name,
                Tag = tag,
                DownloadUrl = dl,
                Digest = digest,
                SizeBytes = size,
                AssetName = assetName,
            };
        }
        catch (TaskCanceledException)
        {
            return new UpdateInfo { Current = current, Error = "انتهت مهلة الاتصال بـ GitHub." };
        }
        catch (Exception e)
        {
            return new UpdateInfo { Current = current, Error = $"تعذر التحقق من التحديث: {e.Message}" };
        }
    }

    /// <summary>Reads a SHA-256 from checksum text ("hash  file", "file: hash", or a bare 64-hex hash).</summary>
    public static string? ParseChecksum(string text, string? assetName)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length < 64) continue;
            var m = Regex.Match(line, @"[0-9a-fA-F]{64}");
            if (!m.Success) continue;
            if (string.IsNullOrEmpty(assetName) || line.Contains(assetName, StringComparison.OrdinalIgnoreCase))
                return "sha256:" + m.Value.ToLowerInvariant();
        }
        var bare = Regex.Match(text.Trim().TrimStart('\uFEFF'), @"^([0-9a-fA-F]{64})$");
        return bare.Success ? "sha256:" + bare.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static async Task<string> DownloadUpdateAsync(
        UpdateInfo info,
        string? token = null,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(info.DownloadUrl))
            throw new InvalidOperationException("الإصدار الجديد ما فيه ملف تحديث (.exe أو .zip) مناسب.");
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "DaleelHubUpdate"));
        string dir = Path.Combine(Path.GetTempPath(), "DaleelHubUpdate", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dir);
        string fileName = Path.GetFileName(new Uri(info.DownloadUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "update.bin";
        string dest = Path.Combine(dir, fileName);

        string effective = EffectiveToken(token);
        using (var http = MakeClient(effective))
        using (var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            HttpResponseMessage finalResp = resp;
            HttpResponseMessage? anonResp = null;
            try
            {
                if ((resp.StatusCode == System.Net.HttpStatusCode.Unauthorized
                     || resp.StatusCode == System.Net.HttpStatusCode.Forbidden)
                    && effective.Length > 0)
                {
                    // Public release assets download fine anonymously; a stale token must not block it.
                    var anon = MakeClient(null);
                    anonResp = await anon.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    finalResp = anonResp;
                    if (!anonResp.IsSuccessStatusCode)
                    {
                        anon.Dispose();
                        anonResp.Dispose();
                        anonResp = null;
                        resp.EnsureSuccessStatusCode();
                    }
                }
                else if (!resp.IsSuccessStatusCode)
                {
                    resp.EnsureSuccessStatusCode();
                }
                long total = finalResp.Content.Headers.ContentLength ?? info.SizeBytes;
                await using var src = await finalResp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                byte[] buf = new byte[1 << 16];
                long read = 0;
                int n;
                while ((n = await src.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    if (total > 0) progress?.Report(Math.Clamp(read / (double)total, 0, 1));
                }
            }
            finally
            {
                anonResp?.Dispose();
            }
        }

        string actual = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(dest, ct).ConfigureAwait(false))).ToLowerInvariant();
        if (!string.IsNullOrEmpty(info.Digest) && info.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            string want = info.Digest[7..].Trim().ToLowerInvariant();
            if (!string.Equals(want, actual, StringComparison.Ordinal))
            {
                try { File.Delete(dest); } catch { }
                throw new InvalidOperationException("ملف التحديث لا يطابق البصمة (SHA-256) المنشورة على GitHub.");
            }
        }
        return dest;
    }

    /// <summary>Finds the new launcher exe (extracts zips) and returns its path.</summary>
    public static string ResolveExecutable(string downloadedPath)
    {
        string ext = Path.GetExtension(downloadedPath);
        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            string outDir = Path.Combine(Path.GetDirectoryName(downloadedPath)!, "extracted");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
            ZipFile.ExtractToDirectory(downloadedPath, outDir);
            string[] candidates = Directory.GetFiles(outDir, "*.exe", SearchOption.AllDirectories);
            string? pick = Array.Find(candidates, c => (Path.GetFileName(c).Contains("DaleelHub", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(c).Contains("GTA6-Saudi-Arabic-Launcher", StringComparison.OrdinalIgnoreCase)))
                          ?? Array.Find(candidates, c => true);
            if (pick == null) throw new InvalidOperationException("ملف الـ zip ما يحتوي على exe صالح للانشر.");
            return pick;
        }

        using (var fs = File.OpenRead(downloadedPath))
        {
            int b0 = fs.ReadByte();
            int b1 = fs.ReadByte();
            if (b0 != 'M' || b1 != 'Z')
                throw new InvalidOperationException("الملف المنزّل ليس ملف تنفيذي صالح (MZ).");
        }
        return downloadedPath;
    }

    /// <summary>Launches a detached helper that waits for this process to exit, swaps the exe, restarts it.</summary>
    public static void LaunchInstallerAndExit(string newExePath, string? restartArgs = null)
    {
        string current = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DaleelHub.exe");
        if (string.Equals(Path.GetFullPath(current), Path.GetFullPath(newExePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("ملف التحديث هو نفسه الملف الحالي.");
        int pid = Environment.ProcessId;
        string work = Path.GetDirectoryName(newExePath)!;
        string cmdPath = Path.Combine(work, "apply_update.cmd");
        string script =
            "@echo off\r\n" +
            ":wait\r\n" +
            $"tasklist /FI \"PID eq {pid}\" /NH 2>nul | find \"{pid}\" >nul\r\n" +
            "if not errorlevel 1 (\r\n" +
            "  timeout /t 1 /nobreak >nul\r\n" +
            "  goto wait\r\n" +
            ")\r\n" +
            $"copy /Y \"{newExePath}\" \"{current}\" >nul\r\n" +
            "if errorlevel 1 exit /b 1\r\n" +
            $"start \"\" \"{current}\" {restartArgs ?? ""}\r\n" +
            "del \"%~f0\" >nul 2>nul\r\n";
        File.WriteAllText(cmdPath, script, new System.Text.ASCIIEncoding());
        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{cmdPath}\"\"",
            WindowStyle = ProcessWindowStyle.Hidden,
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }
}
