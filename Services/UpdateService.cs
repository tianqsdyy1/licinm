using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace licinm.Services;

public enum UpdatePhase
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    ReadyToRestart,
    Failed
}

public sealed record UpdateStatus(UpdatePhase Phase, string Message, int Progress = 0, string? Version = null);

/// <summary>
/// 负责查询正式版、展示进度、下载并核对更新包。它只负责准备可信的单文件 EXE；
/// 退出当前进程、替换文件和启动新版由独立的 UpdateInstaller 处理。
/// 更新源是仓库的公开 Releases：只接受版本号更高的正式版，下载后必须通过 SHA-256 校验。
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string Repository = "tianqsdyy1/Lisrain";
    public const string ReleaseAssetName = "Lisrain.exe";
    private const string ReleasesApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const int CheckIntervalHours = 24;
    private const long MaxDownloadBytes = 300L * 1024 * 1024;

    private readonly AppSettings _settings;
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly System.Threading.Timer _scheduleTimer;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _scheduleGate = new();
    private UpdateStatus _current = new(UpdatePhase.Idle, "尚未检查更新");
    private UpdateRelease? _available;
    private bool _started;
    private bool _restartRaised;
    private bool _disposed;

    public UpdateService(AppSettings settings)
    {
        _settings = settings;
        _scheduleTimer = new System.Threading.Timer(_ => _ = OnScheduledCheckAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public Version CurrentVersion => Normalize(typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 0, 0));
    public UpdateStatus Current => _current;
    public bool CanDownloadPending => _available != null;
    public event Action<UpdateStatus>? StatusChanged;
    public event Action<string>? RestartRequested;

    public static DateTimeOffset NextCheckAfter(DateTimeOffset lastCheck) => lastCheck.AddHours(CheckIntervalHours);

    public void Start()
    {
        if (_started || _disposed) return;
        _started = true;
        Log.Write($"Updater started: periodic={_settings.PeriodicUpdateCheck}, automatic={_settings.AutoUpdate}, current={CurrentVersion}.");
        // 第一次清理时可能碰上尚未退出的替换助手；它的文件正被锁住，这是预期情况，不写入错误日志。
        CleanupOldDownloads(reportBusy: false);
        _ = CleanupAfterHelperExitAsync();
        ScheduleNext();
    }

    private async Task CleanupAfterHelperExitAsync()
    {
        try
        {
            // 更新后刚启动时，替换助手还在退出和自清理；稍等片刻再扫一次，才能删掉它留下的下载副本。
            await Task.Delay(TimeSpan.FromSeconds(4), _lifetime.Token);
            if (!_disposed) CleanupOldDownloads(reportBusy: true);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>开关变化后立即重排下一次检查；关闭定期检查只停计划，不会取消用户正在手动触发的检查。</summary>
    public void Configure()
    {
        if (!_started || _disposed) return;
        Log.Write($"Updater preferences: periodic={_settings.PeriodicUpdateCheck}, automatic={_settings.AutoUpdate}.");
        ScheduleNext();
    }

    private void CleanupOldDownloads(bool reportBusy)
    {
        try
        {
            // 只碰自己的更新目录，不删除当前正在运行的程序，也不遍历用户的下载文件夹。
            string folder = Storage.Prepare("Updates");
            foreach (string path in Directory.EnumerateFiles(folder, "licinm-*.exe*"))
            {
                if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(Environment.ProcessPath ?? string.Empty), StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(path); }
                catch (IOException) when (!reportBusy) { }
                catch (UnauthorizedAccessException) when (!reportBusy) { }
                catch (Exception ex) { Log.Write("Updater could not remove an old download: " + ex.Message); }
            }
        }
        catch (Exception ex)
        {
            Log.Write("Updater cleanup failed: " + ex.Message);
        }
    }

    /// <summary>
    /// 用上次检查的 UTC 时间安排下一次检查。若上次时间太旧或异常地落在未来，就当作立即到期，
    /// 避免系统时钟调整或损坏的设置让定期检查无限期停摆。
    /// 保存的是时间而不是“还剩多少秒”，进程重启或隐藏到托盘不会把 24 小时重新计时。
    /// </summary>
    private void ScheduleNext()
    {
        if (_disposed) return;
        lock (_scheduleGate)
        {
            if (_disposed) return;
            if (!_settings.PeriodicUpdateCheck)
            {
                _scheduleTimer.Change(Timeout.Infinite, Timeout.Infinite);
                Log.Write("Periodic update checks are off.");
                return;
            }
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset due = _settings.LastUpdateCheckUtc is DateTimeOffset last && last < now.AddHours(CheckIntervalHours)
                ? NextCheckAfter(last)
                : now;
            TimeSpan delay = due > now ? due - now : TimeSpan.Zero;
            _scheduleTimer.Change((long)delay.TotalMilliseconds, Timeout.Infinite);
            Log.Write($"Next periodic update check in {delay.TotalHours:F2} hours.");
        }
    }

    private async Task OnScheduledCheckAsync()
    {
        if (_disposed || !_settings.PeriodicUpdateCheck) return;
        await CheckNowAsync(false);
    }

    public async Task CheckNowAsync(bool manual)
    {
        // 计划任务和手动按钮共用同一把门：已有检查或下载时不并发发出第二个请求。
        if (_disposed || !await _operationGate.WaitAsync(0)) return;
        // 用服务器这次检查的结果决定是否升级；即使下载失败，也等到下个 24 小时周期再自动查。
        DateTimeOffset checkedAt = DateTimeOffset.UtcNow;
        try
        {
            Log.Write(manual ? "Update check requested manually." : "Update check started by the 24-hour schedule.");
            SetStatus(new UpdateStatus(UpdatePhase.Checking, "正在连接发布页检查更新…"));
            var release = await FetchLatestReleaseAsync(_lifetime.Token);
            Version latest = release.Version;
            string latestText = DisplayVersion(latest);
            if (CompareVersions(latest, CurrentVersion) <= 0)
            {
                _available = null;
                SetStatus(new UpdateStatus(UpdatePhase.UpToDate, $"已是最新版本（v{DisplayVersion(CurrentVersion)}）", Version: latestText));
                Log.Write($"Updater: current version {DisplayVersion(CurrentVersion)} is up to date; latest is {latestText}.");
                return;
            }
            _available = release;
            SetStatus(new UpdateStatus(UpdatePhase.Available,
                _settings.AutoUpdate ? $"发现新版本 v{latestText}，准备自动更新…" : $"发现新版本 v{latestText}，点击「下载并更新」",
                Version: latestText));
            Log.Write($"Updater: found newer release v{latestText}.");
            if (_settings.AutoUpdate)
                await DownloadAndApplyCoreAsync(release, _lifetime.Token);
        }
        catch (Exception ex)
        {
            _available = null;
            Log.Write("Update check failed: " + ex);
            SetStatus(new UpdateStatus(UpdatePhase.Failed, manual ? FriendlyError(ex) : "自动检查更新暂未成功，将在下一次定期检查时重试"));
        }
        finally
        {
            _settings.LastUpdateCheckUtc = checkedAt;
            SettingsStore.Save(_settings);
            _operationGate.Release();
            if (!_disposed) ScheduleNext();
        }
    }

    public async Task DownloadAndApplyAsync()
    {
        if (_disposed || _available == null || !await _operationGate.WaitAsync(0)) return;
        try
        {
            await DownloadAndApplyCoreAsync(_available, _lifetime.Token);
        }
        catch (Exception ex)
        {
            Log.Write("Update download failed: " + ex);
            SetStatus(new UpdateStatus(UpdatePhase.Failed, FriendlyError(ex), Version: DisplayVersion(_available.Version)));
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    /// 先写到 .part 临时文件，限制响应大小并核对长度与摘要，全部通过后才改名交给替换助手。
    /// 任一校验失败都只丢弃临时文件，不触碰当前安装、不要求结束正在播放的进程。
    /// </summary>
    private async Task DownloadAndApplyCoreAsync(UpdateRelease release, CancellationToken cancellationToken)
    {
        _restartRaised = false;
        SetStatus(new UpdateStatus(UpdatePhase.Downloading, $"正在下载新版本 v{release.Label}… 0%", 0, release.Label));
        Log.Write($"Updater: downloading v{release.Label} ({release.Size} bytes).");
        string folder = Storage.Prepare("Updates");
        string destination = Path.Combine(folder, $"licinm-{release.Label}.exe");
        string partial = destination + ".part";
        SafeDelete(partial);
        try
        {
            using var response = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) throw new UpdateException($"下载更新失败（HTTP {(int)response.StatusCode}）。");
            if (response.Content.Headers.ContentLength is long reported && reported != release.Size)
                throw new UpdateException("更新包大小与发布信息不一致，已取消下载。");
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
            using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            {
                byte[] buffer = new byte[128 * 1024];
                long received = 0;
                int lastPercent = -1;
                while (true)
                {
                    int read = await input.ReadAsync(buffer, cancellationToken);
                    if (read <= 0) break;
                    received += read;
                    if (received > MaxDownloadBytes || received > release.Size)
                        throw new UpdateException("更新包超出预期大小，已停止下载。");
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    int percent = (int)Math.Min(100, received * 100 / Math.Max(1, release.Size));
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        SetStatus(new UpdateStatus(UpdatePhase.Downloading, $"正在下载新版本 v{release.Label}… {percent}%", percent, release.Label));
                    }
                }
                if (received != release.Size)
                    throw new UpdateException("更新包下载不完整，已取消更新。");
            }

            string? expectedHash = await ReadExpectedHashAsync(release);
            if (string.IsNullOrEmpty(expectedHash))
            {
                SafeDelete(partial);
                throw new UpdateException("发布资源缺少 SHA-256 校验值，未安装更新。");
            }
            byte[] hash;
            // 先关闭读取句柄再改名：这个流不共享 Delete，若保持到方法末尾，Windows 会拒绝覆盖目标文件。
            await using (var downloaded = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, true))
                hash = await SHA256.HashDataAsync(downloaded, cancellationToken);
            string actualHash = Convert.ToHexString(hash).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedHash), hash))
            {
                Log.Write("Updater: SHA-256 mismatch; downloaded file discarded.");
                SafeDelete(partial);
                throw new UpdateException("更新包校验失败，下载的文件没有通过完整性检查。");
            }
            File.Move(partial, destination, true);
            Log.Write($"Updater: v{release.Label} downloaded and verified (SHA-256 {actualHash}).");
            SetStatus(new UpdateStatus(UpdatePhase.ReadyToRestart, $"新版本 v{release.Label} 已校验，正在重启完成更新…", 100, release.Label));
            if (!_restartRaised)
            {
                _restartRaised = true;
                RestartRequested?.Invoke(destination);
            }
        }
        catch
        {
            SafeDelete(partial);
            throw;
        }
    }

    /// <summary>读取 GitHub 的“最新正式发布”；草稿和预览版不会被当成自动升级目标。</summary>
    private async Task<UpdateRelease> FetchLatestReleaseAsync(CancellationToken cancellationToken)
    {
        Uri endpoint = ReleasesUri();
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.UserAgent.ParseAdd("licinm-updater/" + DisplayVersion(CurrentVersion));
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new UpdateException("没有找到发布信息（HTTP 404）。仓库需为公开状态，并至少发布一个正式版本。");
        if (!response.IsSuccessStatusCode)
            throw new UpdateException($"发布页暂时无法访问（HTTP {(int)response.StatusCode}）。");
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var root = document.RootElement;
        string? tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() : null;
        if (!TryParseVersion(tag, out Version? latest) || latest == null)
            throw new UpdateException("发布信息中的版本号无法识别。");
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            throw new UpdateException("发布信息还是一个草稿，暂不能更新。");
        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True)
            throw new UpdateException("最新发布是预览版本，暂不自动安装。");
        string? assetUrl = null, digest = null, checksumUrl = null;
        long size = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string? assetName = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.Equals(assetName, ReleaseAssetName + ".sha256", StringComparison.Ordinal))
                    checksumUrl = asset.TryGetProperty("browser_download_url", out var cu) ? cu.GetString() : null;
                if (!string.Equals(assetName, ReleaseAssetName, StringComparison.Ordinal)) continue;
                assetUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                size = asset.TryGetProperty("size", out var s) && s.TryGetInt64(out long bytes) ? bytes : 0;
                digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                // 不能在这里 break：校验文件也是同一 assets 数组里的后续条目，提前退出会拿不到兜底校验地址。
            }
        }
        if (string.IsNullOrWhiteSpace(assetUrl) || size <= 0 || size > MaxDownloadBytes)
            throw new UpdateException($"新版本 v{DisplayVersion(latest)} 没有提供有效的 {ReleaseAssetName} 单文件升级包。");
        if (!Uri.TryCreate(assetUrl, UriKind.Absolute, out Uri? downloadUrl) || !IsAllowedDownloadUri(downloadUrl))
            throw new UpdateException("更新包的下载地址不安全，已拒绝下载。");
        Uri? checksumUri = null;
        if (!string.IsNullOrWhiteSpace(checksumUrl) && Uri.TryCreate(checksumUrl, UriKind.Absolute, out Uri? checkedUri) && IsAllowedDownloadUri(checkedUri))
            checksumUri = checkedUri;
        return new UpdateRelease(latest, DisplayVersion(latest), downloadUrl, size, digest, checksumUri);
    }

    /// <summary>优先使用 Release API 返回的 digest；旧工具上传时没有 digest，则读取同版本的 .sha256 资产。</summary>
    private async Task<string?> ReadExpectedHashAsync(UpdateRelease release)
    {
        if (TryNormalizeSha256(release.Digest, out string? digestHash)) return digestHash;
        if (release.ChecksumUri == null) return null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await _http.GetAsync(release.ChecksumUri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (!response.IsSuccessStatusCode) return null;
        if (response.Content.Headers.ContentLength is long len && len > 4096) return null;
        string text = await response.Content.ReadAsStringAsync(timeout.Token);
        string? first = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return TryNormalizeSha256(first, out string? fileHash) ? fileHash : null;
    }

    private static bool TryNormalizeSha256(string? value, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(value)) return false;
        string text = value.Trim().TrimStart('*').ToLowerInvariant();
        if (text.StartsWith("sha256:", StringComparison.Ordinal)) text = text[7..];
        if (text.Length != 64 || !text.All(Uri.IsHexDigit)) return false;
        normalized = text;
        return true;
    }

    private Uri ReleasesUri()
    {
#if LICINM_TESTING
        string? testFeed = Environment.GetEnvironmentVariable("LICINM_TEST_UPDATE_FEED");
        if (Uri.TryCreate(testFeed, UriKind.Absolute, out Uri? testUri) && testUri.IsLoopback && (testUri.Scheme == Uri.UriSchemeHttp || testUri.Scheme == Uri.UriSchemeHttps))
            return testUri;
#endif
        return new Uri(ReleasesApi, UriKind.Absolute);
    }

    private static bool IsAllowedDownloadUri(Uri uri)
    {
        if (uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(uri.Host)) return true;
#if LICINM_TESTING
        if (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) return true;
#endif
        return false;
    }

    public static bool TryParseVersion(string? text, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string value = text.Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value[1..];
        int suffix = value.IndexOfAny(new[] { '-', '+' });
        if (suffix >= 0) value = value[..suffix];
        if (!Version.TryParse(value, out Version? parsed)) return false;
        if (parsed.Major < 0 || parsed.Minor < 0) return false;
        version = parsed;
        return true;
    }

    public static Version Normalize(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

    public static int CompareVersions(Version left, Version right)
    {
        var a = Normalize(left);
        var b = Normalize(right);
        int result = a.Major.CompareTo(b.Major);
        if (result != 0) return result;
        result = a.Minor.CompareTo(b.Minor);
        if (result != 0) return result;
        result = a.Build.CompareTo(b.Build);
        return result != 0 ? result : a.Revision.CompareTo(b.Revision);
    }

    public static string DisplayVersion(Version version)
    {
        var n = Normalize(version);
        return n.Revision > 0 ? $"{n.Major}.{n.Minor}.{n.Build}.{n.Revision}" : $"{n.Major}.{n.Minor}.{n.Build}";
    }

    public void ReportRestartFailure(string message)
    {
        Log.Write("Updater could not start the update helper: " + message);
        SetStatus(new UpdateStatus(UpdatePhase.Failed, "更新没有完成：" + message, Version: _available?.Label));
    }

    private static string FriendlyError(Exception ex)
    {
        if (ex is UpdateException) return ex.Message;
        if (ex is OperationCanceledException or TimeoutException) return "连接发布页超时，请检查网络后重试。";
        if (ex is HttpRequestException) return "无法连接发布页，请检查网络后重试。";
        if (ex is IOException) return "下载或校验文件时出错，请检查磁盘空间后重试。";
        return "检查更新时出错，请稍后重试。";
    }

    private void SetStatus(UpdateStatus status)
    {
        _current = status;
        try { StatusChanged?.Invoke(status); }
        catch (Exception ex) { Log.Write("Updater status handler failed: " + ex.Message); }
    }

    private static void SafeDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_scheduleGate) _scheduleTimer.Dispose();
        _lifetime.Cancel();
        _http.Dispose();
        _lifetime.Dispose();
    }

    private sealed record UpdateRelease(Version Version, string Label, Uri DownloadUrl, long Size, string? Digest, Uri? ChecksumUri);
    private sealed class UpdateException(string message) : Exception(message);
}
