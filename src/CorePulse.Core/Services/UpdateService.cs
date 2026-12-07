using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Win32;

namespace CorePulse.Core.Services;

public sealed record UpdateCheckResult(
    bool Success,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string ReleaseNotes,
    string? MsiDownloadUrl,
    string? MsiFileName,
    string? PortableDownloadUrl,
    string? PortableFileName,
    string? ErrorMessage);

public static class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/kadirersoy/LuckyStrike-CorePulse/releases/latest";
    private const string RegistryKeyPath = @"Software\LuckyStrike\CorePulse";

    private static readonly HttpClient ApiHttp = CreateHttpClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadHttp = CreateHttpClient(TimeSpan.FromMinutes(10));

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CorePulse", "1.4"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static bool IsMsiInstalled()
    {
        try
        {
            string exePath = Environment.ProcessPath ?? string.Empty;
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(exePath) && !string.IsNullOrWhiteSpace(progFiles))
            {
                string msiInstallDir = Path.Combine(progFiles, "CorePulse");
                if (exePath.StartsWith(msiInstallDir, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, writable: false);
            bool hasInstalledReg = key?.GetValue("installed")?.ToString() == "1";
            return hasInstalledReg &&
                   !string.IsNullOrWhiteSpace(exePath) &&
                   !string.IsNullOrWhiteSpace(progFiles) &&
                   exePath.StartsWith(progFiles, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<UpdateCheckResult> CheckLatestReleaseAsync(Version currentVersion, CancellationToken ct = default)
    {
        var normCurrent = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
        string curText = normCurrent.ToString(3);

        try
        {
            using var resp = await ApiHttp.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagProp) ? (tagProp.GetString() ?? "") : "";
            string cleanTag = tagName.TrimStart('v', 'V').Trim();
            string htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? (urlProp.GetString() ?? "https://github.com/kadirersoy/LuckyStrike-CorePulse/releases/latest") : "";
            string body = root.TryGetProperty("body", out var bodyProp) ? (bodyProp.GetString() ?? "") : "";

            string? msiUrl = null, msiName = null;
            string? portableUrl = null, portableName = null;

            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                    string dlUrl = asset.TryGetProperty("browser_download_url", out var dlProp) ? (dlProp.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(dlUrl)) continue;

                    if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                    {
                        msiName = name;
                        msiUrl = dlUrl;
                    }
                    else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                             name.Contains("Portable", StringComparison.OrdinalIgnoreCase))
                    {
                        portableName = name;
                        portableUrl = dlUrl;
                    }
                }
            }

            bool updateAvailable = false;
            if (Version.TryParse(cleanTag, out var parsedLatest))
            {
                var normLatest = new Version(parsedLatest.Major, parsedLatest.Minor, Math.Max(0, parsedLatest.Build));
                updateAvailable = normLatest > normCurrent;
                cleanTag = normLatest.ToString(3);
            }

            return new UpdateCheckResult(
                Success: true,
                UpdateAvailable: updateAvailable,
                CurrentVersion: curText,
                LatestVersion: string.IsNullOrWhiteSpace(cleanTag) ? curText : cleanTag,
                ReleaseUrl: htmlUrl,
                ReleaseNotes: body,
                MsiDownloadUrl: msiUrl,
                MsiFileName: msiName,
                PortableDownloadUrl: portableUrl,
                PortableFileName: portableName,
                ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                Success: false,
                UpdateAvailable: false,
                CurrentVersion: curText,
                LatestVersion: curText,
                ReleaseUrl: "https://github.com/kadirersoy/LuckyStrike-CorePulse/releases/latest",
                ReleaseNotes: string.Empty,
                MsiDownloadUrl: null,
                MsiFileName: null,
                PortableDownloadUrl: null,
                PortableFileName: null,
                ErrorMessage: ex.Message);
        }
    }

    public static async Task DownloadFileAsync(string url, string destinationPath, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        string tempPath = destinationPath + ".downloading";
        try
        {
            using var resp = await DownloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long totalBytes = resp.Content.Headers.ContentLength ?? -1L;
            await using var contentStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var fileStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;
                while ((bytesRead = await contentStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
                    totalRead += bytesRead;
                    if (totalBytes > 0)
                    {
                        progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes, 0, 100));
                    }
                }
            }

            if (File.Exists(destinationPath))
                File.Delete(destinationPath);
            File.Move(tempPath, destinationPath);
            progress?.Report(100);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }
}
