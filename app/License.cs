using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace VideoDownloader;

public sealed class LicenseState
{
    public string Code { get; set; } = "";
    public string Token { get; set; } = "";
    public string Plan { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime LastValidated { get; set; }
}

public sealed class LicenseResult
{
    public bool Ok { get; set; }
    public string? Error { get; set; }
    public string? Token { get; set; }
    public string? Plan { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool OfflineGrace { get; set; }
}

public static class LicenseManager
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string ExeDir => AppContext.BaseDirectory;
    private static string LicensePath => Path.Combine(ExeDir, "license.dat");

    public static string ServerUrl
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("VD_SERVER_URL");
            if (!string.IsNullOrWhiteSpace(env)) return env.Trim().TrimEnd('/');
            try
            {
                var cfg = Path.Combine(ExeDir, "config.txt");
                if (File.Exists(cfg))
                {
                    foreach (var line in File.ReadAllLines(cfg))
                    {
                        var t = line.Trim();
                        if (t.StartsWith("server_url=", StringComparison.OrdinalIgnoreCase))
                            return t["server_url=".Length..].Trim().TrimEnd('/');
                    }
                }
            }
            catch { }
            return "https://YOUR-WORKER.workers.dev";
        }
    }

    public static (string Id, string Name) Device()
    {
        var name = Environment.MachineName;
        string raw = "";
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            raw = key?.GetValue("MachineGuid") as string ?? "";
        }
        catch { }
        if (string.IsNullOrEmpty(raw))
            raw = name + "|" + Environment.UserName;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("videodownloader:" + raw));
        return (Convert.ToHexString(hash).ToLowerInvariant(), name);
    }

    public static LicenseState? Load()
    {
        try
        {
            if (!File.Exists(LicensePath)) return null;
            return JsonSerializer.Deserialize<LicenseState>(File.ReadAllText(LicensePath));
        }
        catch { return null; }
    }

    private static void Save(LicenseState st)
    {
        try { File.WriteAllText(LicensePath, JsonSerializer.Serialize(st, new JsonSerializerOptions { WriteIndented = true })); }
        catch { }
    }

    private static async Task<LicenseResult> CallAsync(string path, string code)
    {
        var (deviceId, deviceName) = Device();
        try
        {
            using var resp = await Http.PostAsJsonAsync(ServerUrl + path, new
            {
                code,
                device_id = deviceId,
                device_name = deviceName
            });
            var result = await resp.Content.ReadFromJsonAsync<LicenseResult>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return result ?? new LicenseResult { Ok = false, Error = "Invalid server response." };
        }
        catch (Exception ex)
        {
            return new LicenseResult { Ok = false, Error = "server_unreachable: " + ex.Message };
        }
    }

    public static async Task<LicenseResult> ActivateAsync(string code)
    {
        code = code.Trim().ToUpperInvariant();
        var result = await CallAsync("/api/activate", code);
        if (result.Ok && result.ExpiresAt.HasValue)
        {
            Save(new LicenseState
            {
                Code = code,
                Token = result.Token ?? "",
                Plan = result.Plan ?? "",
                ExpiresAt = result.ExpiresAt.Value,
                LastValidated = DateTime.UtcNow
            });
        }
        return result;
    }

    public static async Task<LicenseResult> ValidateSavedAsync()
    {
        var st = Load();
        if (st == null || string.IsNullOrEmpty(st.Code))
            return new LicenseResult { Ok = false, Error = "not_activated" };

        var result = await CallAsync("/api/validate", st.Code);
        if (result.Ok && result.ExpiresAt.HasValue)
        {
            st.Token = result.Token ?? st.Token;
            st.Plan = result.Plan ?? st.Plan;
            st.ExpiresAt = result.ExpiresAt.Value;
            st.LastValidated = DateTime.UtcNow;
            Save(st);
            return result;
        }
        if (result.Error != null && result.Error.StartsWith("server_unreachable"))
        {
            // 3-day offline grace, never past expiry.
            if (DateTime.UtcNow < st.ExpiresAt && DateTime.UtcNow - st.LastValidated < TimeSpan.FromHours(72))
            {
                return new LicenseResult
                {
                    Ok = true,
                    OfflineGrace = true,
                    Plan = st.Plan,
                    ExpiresAt = st.ExpiresAt
                };
            }
        }
        return result;
    }

    public static string PlanLabel(string? plan) => plan switch
    {
        "1day" => "1 Day Test",
        "6months" => "6 Months",
        "1year" => "1 Year",
        _ => plan ?? ""
    };
}
