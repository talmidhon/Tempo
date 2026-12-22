using System.IO;
using System.Text.Json.Serialization;

namespace Tempo;

/// <summary>
/// רשימת המקורות לניקוי מובנית בתוכנה. התוכנה רצה כמנהל, ולכן אין קובץ הגדרות שאפשר לערוך.
/// הפריטים ששמם user_temp ו-windows_temp הם ניקוי ה-Temp; כל השאר מופיעים בחלונית "ניקוי רחב".
/// </summary>
public static class TargetStore
{
    private sealed class TargetDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "folder";
        [JsonPropertyName("level")] public string Level { get; set; } = "basic";
        [JsonPropertyName("path")] public string Path { get; set; } = "";
        [JsonPropertyName("requiresAdmin")] public bool RequiresAdmin { get; set; }
        [JsonPropertyName("defaultOn")] public bool DefaultOn { get; set; }
        [JsonPropertyName("pattern")] public string Pattern { get; set; } = "*";
        [JsonPropertyName("stopServices")] public List<string>? StopServices { get; set; }
    }

    /// <summary>
    /// רשימת ברירת המחדל שמובנית בתוכנה, בלי לקרוא את הקובץ. הניקוי שרץ כמנהל משתמש רק בה,
    /// כדי שעריכה של targets.json (שכל משתמש יכול לשנות) לא תוכל להפנות מחיקה בהרשאות גבוהות.
    /// </summary>
    public static List<CleanupTarget> LoadBuiltIn() => Defaults().Select(ToTarget).OfType<CleanupTarget>().ToList();

    /// <summary>מוחק את targets.json שנשאר מגרסאות קודמות; כבר אין בו שימוש.</summary>
    public static void RemoveLegacyFile()
    {
        try { File.Delete(System.IO.Path.Combine(Settings.DataDir, "targets.json")); } catch (Exception) { }
    }

    /// <summary>תיאור ואזהרה קיימים רק לחלק מהפריטים.</summary>
    private static string Optional(string key) => Say(key) is var text && text == key ? "" : text;

    private static CleanupTarget? ToTarget(TargetDto d)
    {
        if (string.IsNullOrWhiteSpace(d.Id)) return null;
        string title = Say($"target.{d.Id}"), about = Optional($"target.{d.Id}.about"), warning = Optional($"target.{d.Id}.warning");
        string level = d.Level == "hard" ? "hard" : "basic";

        if (d.Type == "recycle")
        {
            return new CleanupTarget(d.Id, title, about, null, false, d.DefaultOn, level, Warning: warning);
        }

        if (string.IsNullOrWhiteSpace(d.Path)) return null;

        string expanded = Environment.ExpandEnvironmentVariables(d.Path);

        // הגנה: לא מאפשרים לרוקן שורש של כונן (למשל C:\) גם אם נכתב בקובץ בטעות
        string? root = System.IO.Path.GetPathRoot(expanded);
        if (string.Equals(root?.TrimEnd('\\'), expanded.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return null;

        string pattern = string.IsNullOrWhiteSpace(d.Pattern) ? "*" : d.Pattern;
        var services = d.StopServices?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        return new CleanupTarget(d.Id, title, about, expanded, d.RequiresAdmin, d.DefaultOn, level,
            pattern, services, warning);
    }

    private static List<TargetDto> Defaults() => new()
    {
        new() { Id = "user_temp", Path = "%TEMP%", DefaultOn = true },
        new() { Id = "windows_temp", Path = @"%WINDIR%\Temp", RequiresAdmin = true, DefaultOn = true },
        // ניקוי רחב: מופיע בכרטיס נפרד עם אזהרה, וכל פריט נבחר ידנית
        new() { Id = "inet_cache", Path = @"%LOCALAPPDATA%\Microsoft\Windows\INetCache" },
        new() { Id = "crash_dumps", Path = @"%LOCALAPPDATA%\CrashDumps" },
        new() { Id = "wer_reports", Path = @"%ProgramData%\Microsoft\Windows\WER", RequiresAdmin = true },
        new() { Id = "recycle_bin", Type = "recycle" },

        // ניקוי קשיח: מופיע רק בחלון "ניקוי קשיח", וכל פריט נבחר ידנית
        new() { Id = "hard_search_temp", Path = @"%ProgramData%\Microsoft\Search\Data\Temp", RequiresAdmin = true, Level = "hard" },
        new() { Id = "hard_chrome_cache", Path = @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache|%LOCALAPPDATA%\Google\Chrome\User Data\*\Code Cache|%LOCALAPPDATA%\Google\Chrome\User Data\*\GPUCache", Level = "hard" },
        new() { Id = "hard_edge_cache", Path = @"%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Cache|%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Code Cache|%LOCALAPPDATA%\Microsoft\Edge\User Data\*\GPUCache", Level = "hard" },
        new() { Id = "browsers_other", Path = @"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Cache|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Code Cache|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\GPUCache|%LOCALAPPDATA%\Vivaldi\User Data\*\Cache|%LOCALAPPDATA%\Vivaldi\User Data\*\Code Cache|%LOCALAPPDATA%\Vivaldi\User Data\*\GPUCache|%LOCALAPPDATA%\Opera Software\Opera Stable\Cache|%LOCALAPPDATA%\Opera Software\Opera GX Stable\Cache", Level = "hard" },
        new() { Id = "hard_office_cache", Path = @"%SystemDrive%\MSOCache", RequiresAdmin = true, Level = "hard" },
        new() { Id = "hard_wu_download", Path = @"%WINDIR%\SoftwareDistribution\Download", RequiresAdmin = true, Level = "hard", StopServices = new List<string> { "wuauserv", "bits" } },
        new() { Id = "hard_thumbnails", Path = @"%LOCALAPPDATA%\Microsoft\Windows\Explorer", Pattern = "thumbcache_*.db", Level = "hard" },

        // כלי פיתוח: יורדים מחדש בבנייה הבאה
        new() { Id = "dev_nuget", Path = @"%USERPROFILE%\.nuget\packages", Level = "hard" },
        new() { Id = "dev_npm", Path = @"%LOCALAPPDATA%\npm-cache", Level = "hard" },
        new() { Id = "dev_pip", Path = @"%LOCALAPPDATA%\pip\Cache", Level = "hard" },
        new() { Id = "dev_gradle", Path = @"%USERPROFILE%\.gradle\caches", Level = "hard" },
        new() { Id = "dev_maven", Path = @"%USERPROFILE%\.m2\repository", Level = "hard" },
        new() { Id = "dev_go", Path = @"%LOCALAPPDATA%\go-build", Level = "hard" },
        new() { Id = "dev_yarn", Path = @"%LOCALAPPDATA%\Yarn\Cache", Level = "hard" },
        new() { Id = "dev_cargo", Path = @"%USERPROFILE%\.cargo\registry\cache|%USERPROFILE%\.cargo\registry\src", Level = "hard" },

        // גרפיקה ומשחקים
        new() { Id = "gfx_dx_shader", Path = @"%LOCALAPPDATA%\D3DSCache", Level = "hard" },
        new() { Id = "gfx_nvidia_dx", Path = @"%LOCALAPPDATA%\NVIDIA\DXCache", Level = "hard" },
        new() { Id = "gfx_nvidia_gl", Path = @"%LOCALAPPDATA%\NVIDIA\GLCache", Level = "hard" },
        new() { Id = "gfx_amd", Path = @"%LOCALAPPDATA%\AMD\DxCache|%LOCALAPPDATA%\AMD\DxcCache|%LOCALAPPDATA%\AMD\VkCache|%LOCALAPPDATA%\AMD\GLCache", Level = "hard" },
        new() { Id = "gfx_intel", Path = @"%LOCALAPPDATA%\Intel\ShaderCache", Level = "hard" },

        // תוכנות
        new() { Id = "app_discord", Path = @"%APPDATA%\discord\Cache", Level = "hard" },
        new() { Id = "app_vscode", Path = @"%APPDATA%\Code\Cache|%APPDATA%\Code\CachedData", Level = "hard" },
        new() { Id = "app_adobe_media", Path = @"%APPDATA%\Adobe\Common\Media Cache Files", Level = "hard" },

        // Windows
        new() { Id = "win_delivery_opt", Path = @"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_install_bt", Path = @"%SystemDrive%\$WINDOWS.~BT", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_install_ws", Path = @"%SystemDrive%\$WINDOWS.~WS", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_defender_history", Path = @"%ProgramData%\Microsoft\Windows Defender\Scans\History", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_memory_dumps", Path = @"%WINDIR%\Minidump|%WINDIR%\MEMORY.DMP|%WINDIR%\LiveKernelReports", RequiresAdmin = true, Level = "hard" },
    };

}
