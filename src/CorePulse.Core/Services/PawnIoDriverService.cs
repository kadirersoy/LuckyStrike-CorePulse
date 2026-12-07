using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Win32;

namespace CorePulse.Core.Services;

public static class PawnIoDriverService
{
    private const string ServiceRegistryPath = @"SYSTEM\CurrentControlSet\Services\PawnIO";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest";
    private const string FallbackSetupUrl = "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe";

    private static readonly HttpClient ApiHttp = CreateHttpClient(TimeSpan.FromSeconds(15));
    private static readonly HttpClient DownloadHttp = CreateHttpClient(TimeSpan.FromMinutes(5));

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CorePulse-App");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static bool IsInstalled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ServiceRegistryPath, writable: false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<(bool Success, string Message)> InstallLatestAsync(
        bool isEnglish,
        Action<string>? onProgress = null,
        CancellationToken ct = default)
    {
        string tempSetupPath = Path.Combine(Path.GetTempPath(), "CorePulse_PawnIO_setup.exe");

        try
        {
            if (IsInstalled())
            {
                return (true, isEnglish
                    ? "PawnIO driver is already installed."
                    : "PawnIO sürücüsü zaten kurulu.");
            }

            onProgress?.Invoke(isEnglish ? "Fetching PawnIO release..." : "PawnIO sürümü sorgulanıyor...");
            string downloadUrl = await ResolveSetupDownloadUrlAsync(ct).ConfigureAwait(false);

            onProgress?.Invoke(isEnglish ? "Downloading PawnIO installer..." : "PawnIO kurulum dosyası indiriliyor...");
            using (var resp = await DownloadHttp.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fileStream = new FileStream(tempSetupPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
                await netStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
            }

            onProgress?.Invoke(isEnglish ? "Installing PawnIO driver..." : "PawnIO sürücüsü kuruluyor...");
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = tempSetupPath,
                    Arguments = "-install -silent",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                }
            };

            if (!proc.Start())
            {
                return (false, isEnglish
                    ? "Failed to launch PawnIO installer."
                    : "PawnIO kurulumu başlatılamadı.");
            }

            using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            waitCts.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (false, isEnglish
                    ? "PawnIO installation timed out."
                    : "PawnIO kurulumu zaman aşımına uğradı.");
            }

            if (proc.ExitCode == 0 || IsInstalled())
            {
                return (true, isEnglish
                    ? "PawnIO driver installed successfully."
                    : "PawnIO sürücüsü başarıyla kuruldu.");
            }

            return (false, isEnglish
                ? $"PawnIO installer exited with code {proc.ExitCode}."
                : $"PawnIO kurulumu hata koduyla tamamlandı: {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, isEnglish
                ? $"PawnIO installation failed: {ex.Message}"
                : $"PawnIO kurulumu başarısız: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(tempSetupPath))
                    File.Delete(tempSetupPath);
            }
            catch { }
        }
    }

    private static async Task<string> ResolveSetupDownloadUrlAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await ApiHttp.GetAsync(LatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return FallbackSetupUrl;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                    string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name) &&
                        !string.IsNullOrWhiteSpace(url) &&
                        name.Equals("PawnIO_setup.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        return url;
                    }
                }
            }
        }
        catch { }

        return FallbackSetupUrl;
    }
}
