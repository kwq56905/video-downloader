using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoDownloader;

public enum DownloadStatus { Queued, Downloading, Paused, Completed, Failed, Cancelled }

public sealed class DownloadItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Url { get; set; } = "";
    public string FileName { get; set; } = "video.mp4";
    public string SaveFolder { get; set; } = "";
    public string Category { get; set; } = "Video";
    public long TotalBytes { get; set; }
    public long DownloadedBytes { get; set; }
    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public string? Error { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public double SpeedBytesPerSec { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public CancellationTokenSource? Cts { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PauseRequested { get; set; }

    public string FullPath => Path.Combine(SaveFolder, FileName);
    public string PartPath => FullPath + ".part";
    public double Percent => TotalBytes > 0 ? Math.Min(100, DownloadedBytes * 100.0 / TotalBytes) : 0;
}

public static class DownloadStore
{
    private static string StorePath => Path.Combine(LicenseManager.ExeDir, "downloads.json");

    public static List<DownloadItem> Load()
    {
        try
        {
            if (!File.Exists(StorePath)) return new();
            var items = JsonSerializer.Deserialize<List<DownloadItem>>(File.ReadAllText(StorePath)) ?? new();
            foreach (var item in items)
            {
                if (item.Status == DownloadStatus.Downloading || item.Status == DownloadStatus.Queued)
                    item.Status = DownloadStatus.Paused;
                if (File.Exists(item.PartPath))
                    item.DownloadedBytes = new FileInfo(item.PartPath).Length;
            }
            return items;
        }
        catch { return new(); }
    }

    public static void Save(List<DownloadItem> items)
    {
        try
        {
            File.WriteAllText(StorePath,
                JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

public static class MediaScanner
{
    private static readonly string[] MediaExts =
        { ".mp4", ".webm", ".mov", ".m4v", ".mkv", ".avi", ".mp3", ".m4a", ".ogg", ".wav", ".m3u8" };

    private static readonly Regex MediaRegex = new(
        @"https?://[^\s""'<>\\]+?\.(?:mp4|webm|mov|m4v|mkv|avi|mp3|m4a|ogg|wav|m3u8)(?:\?[^\s""'<>\\]*)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TitleRegex = new(
        @"<title[^>]*>(.*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    public static bool IsDirectMedia(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        return MediaExts.Contains(ext);
    }

    public static string CategoryFor(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".webm" or ".mov" or ".m4v" or ".mkv" or ".avi" or ".ts" => "Video",
            ".mp3" or ".m4a" or ".ogg" or ".wav" or ".flac" => "Audio",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Compressed",
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" => "Documents",
            ".exe" or ".msi" => "Programs",
            _ => "Other"
        };
    }

    public static string FileNameFromUrl(string url, string? title = null)
    {
        string name = "";
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            name = Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath));
        var ext = Path.GetExtension(name);
        if (string.IsNullOrEmpty(ext)) ext = ".mp4";
        if (!string.IsNullOrWhiteSpace(title))
            name = SafeName(title) + ext;
        else if (string.IsNullOrWhiteSpace(name))
            name = "video" + ext;
        return SafeName(Path.GetFileNameWithoutExtension(name)) + ext.ToLowerInvariant();
    }

    public static string SafeName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, ' ');
        name = Regex.Replace(name, @"\s+", " ").Trim();
        if (name.Length > 90) name = name[..90].Trim();
        return string.IsNullOrEmpty(name) ? "video" : name;
    }

    public static async Task<(string Title, List<string> Links)> ScanPageAsync(HttpClient http, string pageUrl, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, pageUrl);
        req.Headers.UserAgent.ParseAdd(DownloadEngine.UserAgent);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var contentType = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (contentType.StartsWith("video/") || contentType.StartsWith("audio/"))
            return ("video", new List<string> { pageUrl });

        var text = await resp.Content.ReadAsStringAsync(ct);
        var title = "";
        var m = TitleRegex.Match(text);
        if (m.Success) title = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();

        text = text.Replace("\\/", "/").Replace("\\u0026", "&");
        text = WebUtility.HtmlDecode(text);

        var links = new List<string>();
        var seen = new HashSet<string>();
        foreach (Match match in MediaRegex.Matches(text))
        {
            var link = match.Value.TrimEnd('.', ',', ')', ';', ']');
            if (seen.Add(link)) links.Add(link);
        }
        return (title, links);
    }
}

public sealed class DownloadEngine
{
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All
    })
    { Timeout = Timeout.InfiniteTimeSpan };

    public async Task DownloadAsync(DownloadItem item, CancellationToken ct)
    {
        Directory.CreateDirectory(item.SaveFolder);
        if (item.Url.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            await DownloadHlsAsync(item, ct);
            return;
        }

        long existing = File.Exists(item.PartPath) ? new FileInfo(item.PartPath).Length : 0;
        item.DownloadedBytes = existing;

        using var req = new HttpRequestMessage(HttpMethod.Get, item.Url);
        req.Headers.UserAgent.ParseAdd(UserAgent);
        if (existing > 0)
            req.Headers.Range = new RangeHeaderValue(existing, null);

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        if (existing > 0 && resp.StatusCode == HttpStatusCode.OK)
        {
            // Server ignored Range: restart from zero.
            existing = 0;
            item.DownloadedBytes = 0;
            if (File.Exists(item.PartPath)) File.Delete(item.PartPath);
        }
        else
        {
            resp.EnsureSuccessStatusCode();
        }

        if (resp.Content.Headers.ContentLength.HasValue)
            item.TotalBytes = existing + resp.Content.Headers.ContentLength.Value;

        await using var input = await resp.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(item.PartPath,
            existing > 0 ? FileMode.Append : FileMode.Create,
            FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        var lastTime = DateTime.UtcNow;
        long lastBytes = item.DownloadedBytes;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            item.DownloadedBytes += read;
            var now = DateTime.UtcNow;
            var elapsed = (now - lastTime).TotalSeconds;
            if (elapsed >= 0.5)
            {
                item.SpeedBytesPerSec = (item.DownloadedBytes - lastBytes) / elapsed;
                lastTime = now;
                lastBytes = item.DownloadedBytes;
            }
        }
        await output.FlushAsync(ct);
        output.Close();

        if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
        File.Move(item.PartPath, item.FullPath);
        if (item.TotalBytes == 0) item.TotalBytes = item.DownloadedBytes;
    }

    private async Task DownloadHlsAsync(DownloadItem item, CancellationToken ct)
    {
        var segments = await GetHlsSegmentsAsync(item.Url, 0, ct);
        if (segments.Count == 0)
            throw new InvalidOperationException("No video segments found in playlist.");

        item.FileName = Path.ChangeExtension(item.FileName, ".ts");
        item.Category = "Video";
        await using var output = new FileStream(item.PartPath, FileMode.Create,
            FileAccess.Write, FileShare.None, 81920, useAsync: true);

        item.TotalBytes = segments.Count;
        item.DownloadedBytes = 0;
        foreach (var segment in segments)
        {
            ct.ThrowIfCancellationRequested();
            using var req = new HttpRequestMessage(HttpMethod.Get, segment);
            req.Headers.UserAgent.ParseAdd(UserAgent);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await resp.Content.CopyToAsync(output, ct);
            item.DownloadedBytes++;
        }
        await output.FlushAsync(ct);
        output.Close();
        if (File.Exists(item.FullPath)) File.Delete(item.FullPath);
        File.Move(item.PartPath, item.FullPath);
    }

    private async Task<List<string>> GetHlsSegmentsAsync(string playlistUrl, int depth, CancellationToken ct)
    {
        if (depth > 3) throw new InvalidOperationException("Playlist nested too deeply.");
        using var req = new HttpRequestMessage(HttpMethod.Get, playlistUrl);
        req.Headers.UserAgent.ParseAdd(UserAgent);
        using var resp = await Http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (text.Contains("#EXT-X-KEY") && !text.Contains("METHOD=NONE"))
            throw new InvalidOperationException("This stream is encrypted/DRM-protected and cannot be downloaded.");

        var baseUri = new Uri(playlistUrl);
        var lines = text.Split('\n').Select(l => l.Trim()).ToArray();

        // Master playlist: highest bandwidth variant.
        string? bestVariant = null;
        long bestBandwidth = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("#EXT-X-STREAM-INF")) continue;
            long bw = 0;
            var m = Regex.Match(lines[i], @"BANDWIDTH=(\d+)");
            if (m.Success) long.TryParse(m.Groups[1].Value, out bw);
            for (int j = i + 1; j < lines.Length; j++)
            {
                if (lines[j].Length == 0 || lines[j].StartsWith("#")) continue;
                if (bw > bestBandwidth)
                {
                    bestBandwidth = bw;
                    bestVariant = new Uri(baseUri, lines[j]).ToString();
                }
                break;
            }
        }
        if (bestVariant != null)
            return await GetHlsSegmentsAsync(bestVariant, depth + 1, ct);

        return lines
            .Where(l => l.Length > 0 && !l.StartsWith("#"))
            .Select(l => new Uri(baseUri, l).ToString())
            .ToList();
    }
}
