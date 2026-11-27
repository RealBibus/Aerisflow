using System;
using System.Collections.Generic;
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
using System.Windows;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace Aerisflow.Updating;

public static class UpdateConfig
{
    public const string GitHubOwner = "RealBibus";
    public const string GitHubRepo = "Aerisflow";
    public const string PublicKeySpki =
    "MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEArJVKkF0ORm77x3LQiseMrzTEyuVQygh4N9f0O84uqm2YuYgSyHdoaifZqFKu9xHNZB2K83mz2YrCF/KOJZUdCwrkhakT1zuK+iSUBVIJGkHXkLbNj7ksJg0HSJ3o/6hd17rX6dK90cTGlPx0FRxKGbNuJ/wBDnN5ooWA8fxANv32rkrOLEc4/O7Y/13XK1py6SEuxN9CrRd47gSyFXQelKcgnBi58q/9HhsQCqRZdnYqrUhlEr4Dmm8pTBKgac6c7zioPp1wle7hFL5pIDcQBgCEo7IWaq/Q3YOSSP1k+zRneeTtp/RrQUpzTNt0XisrOIF2mqGEhdkWdbgQMoOL5BFlnItWZ0WyhxkAnn2uVh8tfreYRgS1TmmNyk/MsUnMMUqxN4DZ88V6XYofbnSwe6/P2u1YsbFMbeAWpny/T9uO+5tfCrjAjoZhF9H7a2yfzDMcbWeuWxilJsjLBvtRNmS+PDUpREBR4UFw+wlxdyBFCCJUa+2HIoXl50AMpoBlAgMBAAE=";
    public const string AppExeName = "Aerisflow.exe";

    // Program Files is required for UIAccess, so everything the app writes must
    // live in the per-user data folder instead of next to the binaries.
    public static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Aerisflow");
    public static string CurrentPath => Path.Combine(DataDir, "current.json");
    public static string StageRoot => Path.Combine(DataDir, "updates");
    public static string UpdateRequestPath => Path.Combine(DataDir, "apply-update.json");

    public static string RootDir
    {
        get
        {
            string baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            string parent = Directory.GetParent(baseDir)?.FullName ?? baseDir;
            if (File.Exists(Path.Combine(parent, "Launcher.exe"))) return parent;
            if (Directory.GetDirectories(parent, "app-*").Length > 0) return parent;
            return baseDir;
        }
    }
}

public sealed class ManifestFile
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("asset")] public string Asset { get; set; } = "";
}

public sealed class UpdateManifest
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("channel")] public string Channel { get; set; } = "stable";
    [JsonPropertyName("rollout_percent")] public int RolloutPercent { get; set; } = 100;
    [JsonPropertyName("release_notes")] public string ReleaseNotes { get; set; } = "";
    [JsonPropertyName("entry")] public string Entry { get; set; } = "Aerisflow.exe";
    [JsonPropertyName("files")] public List<ManifestFile> Files { get; set; } = new();
}

public sealed class CurrentState
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("dir")] public string Dir { get; set; } = "";
    [JsonPropertyName("previous")] public string? Previous { get; set; }
}

public sealed class UpdateInfo
{
    public UpdateManifest Manifest { get; init; } = new();
    public IReadOnlyDictionary<string, string> AssetUrls { get; init; } = new Dictionary<string, string>();
    public string ReleaseUrl { get; init; } = "";
    public byte[] ManifestBytes { get; init; } = Array.Empty<byte>();
    public byte[] SignatureBytes { get; init; } = Array.Empty<byte>();
}

public static class UpdateCrypto
{
    public static bool VerifyManifest(byte[] data, byte[] sig)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdateConfig.PublicKeySpki), out _);
            return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch { return false; }
    }

    public static string Sha256File(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    public static int DeviceBucket(string deviceId)
    {
        using var sha = SHA256.Create();
        byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(deviceId));
        return (int)(BitConverter.ToUInt32(h, 0) % 100);
    }
}

public sealed class UpdateService
{
    private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

    public string Channel { get; set; } = "stable";
    public string Root => UpdateConfig.RootDir;
    public string CurrentAppDir => Path.Combine(Root, ReadCurrent()?.Dir ?? "");
    public string CurrentVersion => ReadCurrent()?.Version ?? "";

    public UpdateService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Aerisflow-Updater");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public string DeviceId()
    {
        string p = Path.Combine(UpdateConfig.DataDir, "device.json");
        try
        {
            if (File.Exists(p))
            {
                string? id = JsonSerializer.Deserialize<DeviceDoc>(File.ReadAllText(p))?.id;
                if (!string.IsNullOrWhiteSpace(id)) return id;
            }
            string fresh = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(UpdateConfig.DataDir);
            File.WriteAllText(p, JsonSerializer.Serialize(new DeviceDoc { id = fresh }));
            return fresh;
        }
        catch
        {
            return Environment.MachineName + Environment.UserName;
        }
    }

    private sealed class DeviceDoc { public string id { get; set; } = ""; }

    public CurrentState? ReadCurrent()
    {
        string p = UpdateConfig.CurrentPath;
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<CurrentState>(File.ReadAllText(p)); }
        catch { return null; }
    }

    public void WriteCurrent(CurrentState s)
    {
        Directory.CreateDirectory(UpdateConfig.DataDir);
        string p = UpdateConfig.CurrentPath;
        string tmp = p + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s));
        File.Move(tmp, p, true);
    }

    public async Task<UpdateInfo?> CheckAsync()
    {
        var releases = await GetReleasesAsync();
        if (releases == null || releases.Count == 0) return null;

        var release = releases
        .Where(r => !r.draft && (Channel == "beta" ? r.prerelease : !r.prerelease))
        .OrderByDescending(r => r.tag_name, new VersionOrder())
        .FirstOrDefault();
        if (release == null) return null;

        var assets = release.assets.ToDictionary(a => a.name, a => a.browser_download_url);
        if (!assets.TryGetValue("manifest.json", out var mUrl) || !assets.TryGetValue("manifest.sig", out var sUrl))
        return null;

        byte[] mBytes = await _http.GetByteArrayAsync(mUrl);
        byte[] sBytes = await _http.GetByteArrayAsync(sUrl);
        if (!UpdateCrypto.VerifyManifest(mBytes, sBytes)) return null;

        var manifest = JsonSerializer.Deserialize<UpdateManifest>(mBytes);
        if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version)) return null;

        var cur = ReadCurrent();
        if (cur != null && CompareVersion(manifest.Version, cur.Version) <= 0) return null;

        int bucket = UpdateCrypto.DeviceBucket(DeviceId());
        if (Channel != "beta" && bucket >= manifest.RolloutPercent) return null;

        string notes = PlainNotes(release.body);
        manifest.ReleaseNotes = string.IsNullOrWhiteSpace(notes) ? PlainNotes(manifest.ReleaseNotes) : notes;

        return new UpdateInfo
        {
            Manifest = manifest,
            AssetUrls = assets,
            ReleaseUrl = release.html_url,
            ManifestBytes = mBytes,
            SignatureBytes = sBytes,
        };
    }

    private async Task<List<ReleaseDoc>?> GetReleasesAsync()
    {
        try
        {
            string url = $"https://api.github.com/repos/{UpdateConfig.GitHubOwner}/{UpdateConfig.GitHubRepo}/releases?per_page=20";
            using var resp = await _http.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return null;
            return JsonSerializer.Deserialize<List<ReleaseDoc>>(await resp.Content.ReadAsStringAsync());
        }
        catch { return null; }
    }

    public static string PlainNotes(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        string text = markdown.Replace("\r", "");
        text = Regex.Replace(text, @"<!--.*?-->", "", RegexOptions.Singleline);
        text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", "");
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, @"^[ \t]*#{1,6}[ \t]*", "", RegexOptions.Multiline);
        text = Regex.Replace(text, @"^[ \t]*[-*+][ \t]+", "• ", RegexOptions.Multiline);
        text = text.Replace("**", "").Replace("__", "").Replace("`", "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n");
        return text.Trim();
    }

    private sealed class ReleaseDoc
    {
        public bool prerelease { get; set; }
        public bool draft { get; set; }
        public string tag_name { get; set; } = "";
        public string body { get; set; } = "";
        public string html_url { get; set; } = "";
        public List<AssetDoc> assets { get; set; } = new();
    }

    private sealed class AssetDoc
    {
        public string name { get; set; } = "";
        public string browser_download_url { get; set; } = "";
    }

    private sealed class VersionOrder : IComparer<string>
    {
        public int Compare(string? a, string? b) => CompareVersion(a ?? "", b ?? "");
    }

    public static int CompareVersion(string a, string b)
    {
        int[] pa = Parts(a);
        int[] pb = Parts(b);
        for (int i = 0; i < pa.Length; i++)
        {
            if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
        }
        return 0;
    }

    private static int[] Parts(string version)
    {
        var numbers = new int[4];
        if (string.IsNullOrWhiteSpace(version)) return numbers;
        string text = version.Trim().TrimStart('v', 'V');
        int cut = text.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) text = text.Substring(0, cut);
        string[] parts = text.Split('.');
        for (int i = 0; i < numbers.Length && i < parts.Length; i++) int.TryParse(parts[i], out numbers[i]);
        return numbers;
    }

    public async Task<string> StageAsync(UpdateInfo info, IProgress<double>? progress = null)
    {
        Directory.CreateDirectory(UpdateConfig.StageRoot);
        string target = Path.Combine(UpdateConfig.StageRoot, "app-" + info.Manifest.Version);
        string marker = Path.Combine(target, "staged.ok");
        if (File.Exists(marker) && File.Exists(Path.Combine(target, info.Manifest.Entry))
            && File.Exists(Path.Combine(target, "manifest.json"))
            && File.Exists(Path.Combine(target, "manifest.sig"))) return target;

        if (Directory.Exists(target))
        {
            try { Directory.Delete(target, true); } catch { }
        }
        Directory.CreateDirectory(target);
        if (info.ManifestBytes.Length > 0) File.WriteAllBytes(Path.Combine(target, "manifest.json"), info.ManifestBytes);
        if (info.SignatureBytes.Length > 0) File.WriteAllBytes(Path.Combine(target, "manifest.sig"), info.SignatureBytes);

        string source = CurrentAppDir;
        int done = 0;
        foreach (var f in info.Manifest.Files)
        {
            string dst = Path.Combine(target, f.Path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            string src = Path.Combine(source, f.Path.Replace('/', Path.DirectorySeparatorChar));

            if (File.Exists(src) && UpdateCrypto.Sha256File(src) == f.Sha256)
            {
                File.Copy(src, dst, true);
            }
            else
            {
                if (!info.AssetUrls.TryGetValue(f.Asset, out var url))
                throw new InvalidOperationException("asset missing: " + f.Asset);
                string tmp = dst + ".dl";
                await using (var fs = File.Create(tmp))
                await using (var stream = await _http.GetStreamAsync(url))
                await stream.CopyToAsync(fs);
                if (UpdateCrypto.Sha256File(tmp) != f.Sha256)
                {
                    File.Delete(tmp);
                    throw new InvalidOperationException("hash mismatch: " + f.Path);
                }
                File.Move(tmp, dst, true);
            }

            done++;
            progress?.Report((double)done / Math.Max(1, info.Manifest.Files.Count));
        }

        if (!File.Exists(Path.Combine(target, info.Manifest.Entry)))
        throw new InvalidOperationException("entry missing after staging: " + info.Manifest.Entry);

        File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
        return target;
    }

    public void ApplyStaged(string stagedDir)
    {
        string name = Path.GetFileName(stagedDir.TrimEnd(Path.DirectorySeparatorChar));
        if (!name.StartsWith("app-", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("not a staged version: " + stagedDir);

        // Staging happens in per-user storage; the running copy is moved into
        // the Program Files tree that UIAccess trusts. The installer grants the
        // current user write access to that folder for exactly this purpose.
        string target = Path.Combine(Root, name);
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(stagedDir, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(stagedDir, file);
            if (relative is "staged.ok" or "manifest.json" or "manifest.sig") continue;
            string dst = Path.Combine(target, relative);
            string? parent = Path.GetDirectoryName(dst);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, dst, true);
        }
        if (!File.Exists(Path.Combine(target, UpdateConfig.AppExeName)))
        throw new InvalidOperationException("entry missing after apply: " + UpdateConfig.AppExeName);

        var cur = ReadCurrent();
        WriteCurrent(new CurrentState
        {
            Version = name.Substring(4),
            Dir = name,
            Previous = cur?.Dir,
        });
    }

    public void MarkHealthy()
    {
        try
        {
            string dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            File.WriteAllText(Path.Combine(dir, "healthy.ok"), DateTime.UtcNow.ToString("O"));
        }
        catch { }
    }
}

public static class UpdateManager
{
    public static UpdateService Service { get; } = new UpdateService();

    public static event Action<UpdateInfo>? UpdateAvailable;
    public static event Action<double>? StageProgress;
    public static event Action? StageCompleted;
    public static event Action? FadeOutRequested;

    public static UpdateInfo? Pending { get; private set; }
    public static string? StagedDir { get; private set; }
    public static bool Deferred { get; private set; }
    public static bool IsStaged => StagedDir != null;

    /// <summary>False when the user turned automatic updates off. Manual checks still work.</summary>
    public static bool AutoCheckEnabled { get; private set; } = true;

    /// <summary>True when the current download was started by the app, false when the user asked for it.</summary>
    public static bool LastCheckWasAutomatic { get; private set; }

    private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static bool _initialCheckQueued;

    public static bool UpdatesEnabled =>
        File.Exists(UpdateConfig.CurrentPath) && File.Exists(Path.Combine(UpdateConfig.RootDir, "Launcher.exe"));

    public static void Attach(Application app)
    {
        var settings = AppSettings.Load();
        Service.Channel = settings.Channel;
        Service.MarkHealthy();
        ApplyAutoStart(settings.AutoStart);

        SystemEvents.SessionEnding += (s, e) => ApplyStagedIfAny();
        app.Exit += (s, e) => ApplyStagedIfAny();

        if (!UpdatesEnabled) return;

        AdoptStagedOnStartup();
        CleanupOldVersions();

        AutoCheckEnabled = settings.AutoUpdate;
        if (AutoCheckEnabled) StartPolling(true);
    }

    /// <summary>
    /// Starts or stops background update checks. The choice is persisted so a
    /// disabled auto-update never downloads anything behind the user's back.
    /// </summary>
    public static void SetAutoUpdate(bool enabled)
    {
        AutoCheckEnabled = enabled;
        try
        {
            var settings = AppSettings.Load();
            settings.AutoUpdate = enabled;
            settings.Save();
        }
        catch { }

        if (!enabled)
        {
            _timer?.Stop();
            return;
        }
        StartPolling(false);
    }

    private static void StartPolling(bool startup)
    {
        if (!UpdatesEnabled || !AutoCheckEnabled) return;

        if (_timer == null)
        {
            _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(2) };
            _timer.Tick += async (s, e) =>
            {
                if (!AutoCheckEnabled) return;
                await CheckNowAsync(true);
            };
        }
        _timer.Start();

        if (startup)
        {
            if (_initialCheckQueued) return;
            _initialCheckQueued = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(20));
                    if (AutoCheckEnabled) await CheckNowAsync(true);
                }
                catch { }
            });
        }
        else
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (AutoCheckEnabled) await CheckNowAsync(true);
                }
                catch { }
            });
        }
    }

    public static async Task CheckNowAsync(bool automatic = false)
    {
        if (!UpdatesEnabled) return;
        if (!await Gate.WaitAsync(0)) return;
        LastCheckWasAutomatic = automatic;
        try
        {
            var info = await Service.CheckAsync();
            if (info == null) return;
            Pending = info;
            UpdateAvailable?.Invoke(info);
            await StageCoreAsync(info, null);
        }
        catch { }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task StagePendingAsync(IProgress<double>? p = null)
    {
        if (Pending == null) return;
        await Gate.WaitAsync();
        try
        {
            await StageCoreAsync(Pending, p);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<string> StageCoreAsync(UpdateInfo info, IProgress<double>? p)
    {
        var progress = new Progress<double>(v => { p?.Report(v); StageProgress?.Invoke(v); });
        StagedDir = await Service.StageAsync(info, progress);
        StageCompleted?.Invoke();
        return StagedDir;
    }

    public static void MarkDeferred() => Deferred = true;

    public static void ApplyStagedIfAny()
    {
        if (StagedDir == null) return;
        try { Service.ApplyStaged(StagedDir); } catch { }
        StagedDir = null;
    }

    private static void AdoptStagedOnStartup()
    {
        try
        {
            if (!Directory.Exists(UpdateConfig.StageRoot)) return;
            var cur = Service.ReadCurrent();
            if (cur == null || string.IsNullOrWhiteSpace(cur.Dir)) return;

            string? best = null;
            string bestVersion = cur.Version;
            foreach (string dir in Directory.GetDirectories(UpdateConfig.StageRoot, "app-*"))
            {
                if (!File.Exists(Path.Combine(dir, "staged.ok"))) continue;
                string version = Path.GetFileName(dir).Replace("app-", "");
                if (UpdateService.CompareVersion(version, bestVersion) <= 0) continue;
                if (!File.Exists(Path.Combine(dir, UpdateConfig.AppExeName))) continue;
                best = dir;
                bestVersion = version;
            }
            if (best != null) Service.ApplyStaged(best);
        }
        catch { }
    }

    private static void CleanupOldVersions()
    {
        try
        {
            var cur = Service.ReadCurrent();
            if (cur == null || string.IsNullOrWhiteSpace(cur.Dir)) return;

            string? keepStaged = null;
            string keepVersion = cur.Version;
            if (Directory.Exists(UpdateConfig.StageRoot))
            {
                foreach (string dir in Directory.GetDirectories(UpdateConfig.StageRoot, "app-*"))
                {
                    if (!File.Exists(Path.Combine(dir, "staged.ok"))) continue;
                    string version = Path.GetFileName(dir).Replace("app-", "");
                    if (UpdateService.CompareVersion(version, keepVersion) <= 0) continue;
                    keepStaged = Path.GetFileName(dir);
                    keepVersion = version;
                }
            }

            foreach (string dir in Directory.GetDirectories(UpdateConfig.RootDir, "app-*"))
            {
                string name = Path.GetFileName(dir);
                if (name == cur.Dir || name == cur.Previous || name == keepStaged) continue;
                try { Directory.Delete(dir, true); } catch { }
            }

            if (!Directory.Exists(UpdateConfig.StageRoot)) return;
            foreach (string dir in Directory.GetDirectories(UpdateConfig.StageRoot, "app-*"))
            {
                string name = Path.GetFileName(dir);
                if (name == keepStaged) continue;
                try { Directory.Delete(dir, true); } catch { }
            }
        }
        catch { }
    }

    public static void RestartWithUpdate()
    {
        ApplyStagedIfAny();
        RestartApp();
    }

    public static async Task RestartWithVeilAsync()
    {
        FadeOutRequested?.Invoke();
        await Task.Delay(1500);
        RestartWithUpdate();
    }

    public static void RestartApp()
    {
        string launcher = Path.Combine(UpdateConfig.RootDir, "Launcher.exe");
        string? target = null;
        if (File.Exists(launcher))
        {
            target = launcher;
        }
        else
        {
            target = Environment.ProcessPath;
            if (string.IsNullOrEmpty(target) || !File.Exists(target))
            target = Path.Combine(AppContext.BaseDirectory, UpdateConfig.AppExeName);
        }

        if (!string.IsNullOrEmpty(target) && File.Exists(target))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(target) ?? AppContext.BaseDirectory,
            });
        }
        Application.Current.Shutdown();
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedPath =
    @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string AutoStartValueName = "Aerisflow";

    public static string AutoStartTarget()
    {
        string root = UpdateConfig.RootDir;
        string launcher = Path.Combine(root, "Launcher.exe");
        if (File.Exists(launcher) && File.Exists(UpdateConfig.CurrentPath)) return launcher;

        string? process = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(process) && File.Exists(process)) return process;

        string exe = Path.Combine(AppContext.BaseDirectory, UpdateConfig.AppExeName);
        if (File.Exists(exe)) return exe;
        return Path.Combine(AppContext.BaseDirectory, "Aerisflow.exe");
    }

    public static void ApplyAutoStart(bool on)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, true))
            {
                if (key != null)
                {
                    if (on) key.SetValue(AutoStartValueName, "\"" + AutoStartTarget() + "\"", RegistryValueKind.String);
                    else key.DeleteValue(AutoStartValueName, false);
                }
            }
            using var approved = Registry.CurrentUser.OpenSubKey(StartupApprovedPath, true);
            approved?.DeleteValue(AutoStartValueName, false);
        }
        catch { }
    }
}