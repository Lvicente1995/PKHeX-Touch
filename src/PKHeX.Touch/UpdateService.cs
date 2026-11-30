using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PKHeX.Touch;
public sealed record UpdateResult(string Message, Uri? OfficialPage, Uri? ApkPage);
public static partial class UpdateService
{
    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    static UpdateService() { Client.DefaultRequestHeaders.UserAgent.ParseAdd("PKHeX-Touch/0.1"); Client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json"); }
    static string Meta(string key) => typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == key)?.Value ?? "";
    public static string CoreRelease => Meta("CoreRelease");
    public static string PortRelease => Meta("PortRelease");
    static Version Parse(string text) => Version.TryParse(text.TrimStart('v'), out var v) ? v : throw new FormatException("Unknown release version.");
    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")]
    private static partial Regex RepositoryPattern();
    public static async Task<UpdateResult> CheckAsync()
    {
        using var upstream = JsonDocument.Parse(await Client.GetStringAsync("https://api.github.com/repos/kwsch/PKHeX/releases/latest"));
        string latest = upstream.RootElement.GetProperty("tag_name").GetString()!;
        var official = new Uri("https://github.com/kwsch/PKHeX/releases/tag/" + Uri.EscapeDataString(latest));
        var newer = Parse(latest) > Parse(CoreRelease);
        var message = newer ? $"Official Core {latest} is available (installed {CoreRelease})." : $"Official Core {CoreRelease} is current.";
        string repo = Meta("UpdateRepository");
        if (!RepositoryPattern().IsMatch(repo)) return new(message + " Android release channel not configured.", official, null);
        // A public repository without a stable release returns 404. Keep the
        // upstream result and official release link available in this case.
        try
        {
            return await CheckAndroidAsync(repo, message, official);
        }
        catch (HttpRequestException e)
        {
            if (e.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new(message + " No stable Android release is published yet.", official, null);
            return new(message + " Android release check failed: " + e.Message, official, null);
        }
        catch (OperationCanceledException)
        {
            return new(message + " Android release check timed out.", official, null);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            return new(message + " Android release metadata could not be read.", official, null);
        }
    }

    static async Task<UpdateResult> CheckAndroidAsync(string repo, string message, Uri official)
    {
        using var release = JsonDocument.Parse(await Client.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest"));
        var tag = release.RootElement.GetProperty("tag_name").GetString()!;
        // Release format: v0.1.0-core26.10.18-b1234 (b = Android versionCode).
        var match = Regex.Match(tag, @"^v(\d+\.\d+\.\d+)-core(\d+\.\d+\.\d+)-b(\d+)$");
        if (!match.Success) return new(message + " No recognized Android release.", official, null);
        var port = Parse(match.Groups[1].Value); var core = Parse(match.Groups[2].Value);
        if (port < Parse(PortRelease) || core < Parse(CoreRelease) || (port == Parse(PortRelease) && core == Parse(CoreRelease)))
            return new(message + " No newer compatible Android release.", official, null);
        foreach (var asset in release.RootElement.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != "PKHeX-Touch-arm64.apk") continue;
            // Construct from the configured repo, known tag and asset name, not arbitrary API URLs.
            var apk = new Uri($"https://github.com/{repo}/releases/download/{Uri.EscapeDataString(tag)}/PKHeX-Touch-arm64.apk");
            return new(message + $" Android {port} / Core {core} is available.", official, apk);
        }
        return new(message + " No signed Android APK published yet.", official, null);
    }
}
