using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tempo;

/// <summary>מידע על גרסה שפורסמה, מקובץ version.json.</summary>
internal sealed record AppRelease(
    [property: JsonPropertyName("latest_version")] string? Version,
    [property: JsonPropertyName("download_url")] string? DownloadUrl,
    [property: JsonPropertyName("sha256")] string? Sha256,
    [property: JsonPropertyName("message")] string? Message,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("whats_new")] string? WhatsNew,
    [property: JsonPropertyName("is_critical")] bool IsCritical);

/// <summary>
/// בדיקת עדכון והורדה. המקור הראשי הוא GitHub, ואם הוא חסום או נכשל – GitLab.
/// מקבלים רק https ורק את המאגר של המפתח, מאמתים SHA-256 לקובץ שהורד, ולא מציעים גרסה שאינה חדשה יותר.
/// בכל כישלון נשארים בגרסה הנוכחית.
/// </summary>
internal static class AppUpdates
{
    private const string Owner = "talmidhon", Repo = "Tempo", FileName = "Tempo_Setup.exe";
    private const string GitHubHost = "github.com", GitLabHost = "gitlab.com";

    private static readonly Uri[] Feeds =
#if DEBUG
        Environment.GetEnvironmentVariable("TEMPO_TEST_FEED") is { Length: > 0 } test ? new[] { new Uri(test) } :
#endif
        new Uri[]
        {
            new($"https://raw.githubusercontent.com/{Owner}/{Repo}/main/version.json"),
            new($"https://gitlab.com/{Owner}/{Repo}/-/raw/main/version.gitlab.json"),
        };

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Tempo-Updater");
        return http;
    }

    /// <summary>הגרסה שרצה, בארבעה מספרים (כך שגרסה פנימית 1.0.1.2 חדשה מ-1.0.1).</summary>
    public static Version Current => Normalize(typeof(AppUpdates).Assembly.GetName().Version ?? new Version(0, 0, 0, 0));

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>null אם אין גרסה חדשה (או שלא הצלחנו לבדוק).</summary>
    public static async Task<AppRelease?> CheckAsync(CancellationToken token)
    {
        foreach (var feed in Feeds)
        {
            try { return await CheckOnceAsync(feed, token); }
            catch (Exception) when (!token.IsCancellationRequested) { /* המקור הזה לא זמין: מנסים את הבא */ }
        }
        return null;
    }

    private static async Task<AppRelease?> CheckOnceAsync(Uri feed, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, feed);
        request.Headers.CacheControl = new() { NoCache = true };
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { } final && feed.Host != "localhost" && (final.Scheme != "https" || final.Host != feed.Host || final.AbsolutePath != feed.AbsolutePath))
            throw new InvalidDataException("מקור מידע העדכון הפנה לכתובת אחרת.");

        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var bounded = new MemoryStream();
        var buffer = new byte[4096];
        int read;
        while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
        {
            if (bounded.Length + read > 64 * 1024) throw new InvalidDataException("מידע הגרסה גדול מהצפוי.");
            bounded.Write(buffer, 0, read);
        }
        var release = JsonSerializer.Deserialize(bounded.ToArray(), TempoJsonContext.Default.AppRelease) ?? throw new InvalidDataException("מידע העדכון חסר.");

        // גרסה שאינה חדשה יותר פשוט לא מוצעת
        if (Version.TryParse(release.Version?.TrimStart('v'), out var offered) && Normalize(offered) <= Current) return null;
        Validate(release, feed.Host);
        return release;
    }

    /// <summary>הקישור והאימות חייבים להתאים בדיוק למאגר ההפצה של המפתח.</summary>
    private static void Validate(AppRelease release, string feedHost)
    {
#if DEBUG
        if (feedHost == "localhost") { if (release.Sha256 is not { Length: 64 }) throw new InvalidDataException("מידע גרסה או אימות חסר."); return; }
#endif
        if (!Version.TryParse(release.Version?.TrimStart('v'), out _) || release.Sha256 is not { Length: 64 } sha || !sha.All(Uri.IsHexDigit))
            throw new InvalidDataException("מידע גרסה או אימות חסר.");
        var version = release.Version!.TrimStart('v');
        var (host, path) = feedHost == GitLabHost
            ? (GitLabHost, $"/{Owner}/{Repo}/-/raw/bin-{version}/{FileName}")
            : (GitHubHost, $"/{Owner}/{Repo}/releases/download/v{version}/{FileName}");
        if (!Uri.TryCreate(release.DownloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != host
            || uri.AbsolutePath != path || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
            throw new InvalidDataException("קישור העדכון אינו שייך למאגר ההפצה.");
    }

    /// <summary>
    /// מוריד לתיקייה שרק מנהל יכול לשנות (התוכנה רצה כמנהל, והמתקין שיורד ירוץ כמנהל),
    /// מאמת SHA-256 ומחזיר את נתיב הקובץ. קובץ שלא עבר אימות נמחק.
    /// </summary>
    public static async Task<string> DownloadAsync(AppRelease release, IProgress<double> progress, CancellationToken token)
    {
        var host = new Uri(release.DownloadUrl!).Host;
        Validate(release, host);
        var directory = CreateSecureDirectory();
        var path = Path.Combine(directory, FileName);
        try
        {
            using var headers = CancellationTokenSource.CreateLinkedTokenSource(token);
            headers.CancelAfter(TimeSpan.FromSeconds(90));
            using var response = await Http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, headers.Token);
            response.EnsureSuccessStatusCode();
            if (host != "localhost" && response.RequestMessage?.RequestUri is { } final && (final.Scheme != "https"
                || !(host == GitLabHost ? final.Host == GitLabHost : final.Host == GitHubHost || final.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("השרת הפנה למקור לא מאושר.");

            var total = response.Content.Headers.ContentLength;
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, true))
            {
                var buffer = new byte[128 * 1024];
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(90));
                    var read = await input.ReadAsync(buffer, stall.Token);
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    if (output.Length > 512L * 1024 * 1024) throw new InvalidDataException("הקובץ גדול מהצפוי.");
                    if (total > 0) progress.Report((double)output.Length / total.Value);
                }
            }

            await using var check = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(check, token));
            if (!string.Equals(hash, release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("אימות הקובץ נכשל. הגרסה הנוכחית נשמרה.");
            return path;
        }
        catch
        {
            // קובץ חלקי לעולם לא נראה כקובץ מאומת
            try { Directory.Delete(directory, true); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>מפעיל את המתקין בשקט; הוא סוגר את התוכנה, מחליף קבצים ופותח אותה מחדש.</summary>
    public static void LaunchInstaller(string path) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "/SILENT /NORESTART /CLOSEAPPLICATIONS /relaunch=1") { UseShellExecute = true });

    private static string CreateSecureDirectory()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tempo");
        var path = Path.Combine(root, "update-" + Guid.NewGuid().ToString("N"));
        if (!Cleaner.IsAdministrator())
            return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Tempo-update-" + Guid.NewGuid().ToString("N"))).FullName;

        // תיקייה חדשה שרק מנהלים ו-SYSTEM יכולים לכתוב אליה, כדי שאף אחד לא יחליף את הקובץ בין האימות להפעלה
        Directory.CreateDirectory(root);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.CreateDirectory(path);
        return path;
    }
}
