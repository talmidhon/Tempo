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
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("description")] public string Description { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "folder";
        [JsonPropertyName("level")] public string Level { get; set; } = "basic";
        [JsonPropertyName("path")] public string Path { get; set; } = "";
        [JsonPropertyName("requiresAdmin")] public bool RequiresAdmin { get; set; }
        [JsonPropertyName("defaultOn")] public bool DefaultOn { get; set; }
        [JsonPropertyName("pattern")] public string Pattern { get; set; } = "*";
        [JsonPropertyName("stopServices")] public List<string>? StopServices { get; set; }
        [JsonPropertyName("warning")] public string Warning { get; set; } = "";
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

    private static CleanupTarget? ToTarget(TargetDto d)
    {
        if (string.IsNullOrWhiteSpace(d.Id) || string.IsNullOrWhiteSpace(d.Title)) return null;
        string level = d.Level == "hard" ? "hard" : "basic";

        if (d.Type == "recycle")
        {
            return new CleanupTarget(d.Id, d.Title, d.Description, null, false, d.DefaultOn, level, Warning: d.Warning);
        }

        if (string.IsNullOrWhiteSpace(d.Path)) return null;

        string expanded = Environment.ExpandEnvironmentVariables(d.Path);

        // הגנה: לא מאפשרים לרוקן שורש של כונן (למשל C:\) גם אם נכתב בקובץ בטעות
        string? root = System.IO.Path.GetPathRoot(expanded);
        if (string.Equals(root?.TrimEnd('\\'), expanded.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return null;

        string pattern = string.IsNullOrWhiteSpace(d.Pattern) ? "*" : d.Pattern;
        var services = d.StopServices?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        return new CleanupTarget(d.Id, d.Title, d.Description, expanded, d.RequiresAdmin, d.DefaultOn, level,
            pattern, services, d.Warning);
    }

    private static List<TargetDto> Defaults() => new()
    {
        new() { Id = "user_temp", Title = "קבצים זמניים של המשתמש", Description = "תיקיית Temp של החשבון שלך", Path = "%TEMP%", DefaultOn = true },
        new() { Id = "windows_temp", Title = "קבצים זמניים של Windows", Description = "", Path = @"%WINDIR%\Temp", RequiresAdmin = true, DefaultOn = true },
        // ניקוי רחב: מופיע בכרטיס נפרד עם אזהרה, וכל פריט נבחר ידנית
        new() { Id = "inet_cache", Title = "מטמון אינטרנט של Windows", Description = "קבצי אינטרנט זמניים שנשמרו במחשב", Path = @"%LOCALAPPDATA%\Microsoft\Windows\INetCache", Warning = "אתרים ותוכנות ייטענו לאט יותר בפעם הבאה" },
        new() { Id = "crash_dumps", Title = "דוחות קריסה", Description = "קבצי דיווח מתוכניות שנסגרו בכשל", Path = @"%LOCALAPPDATA%\CrashDumps", Warning = "יימחק מידע שעוזר לברר למה תוכנה קרסה" },
        new() { Id = "wer_reports", Title = "דוחות שגיאות של Windows", Description = "", Path = @"%ProgramData%\Microsoft\Windows\WER", RequiresAdmin = true, Warning = "יימחק מידע שעוזר לברר למה תוכנה קרסה" },
        new() { Id = "recycle_bin", Title = "סל המחזור", Description = "מרוקן את הסל בכל הכוננים", Type = "recycle", Warning = "מחיקה סופית: אי אפשר לשחזר קבצים מהסל" },

        // ניקוי קשיח: מופיע רק בחלון "ניקוי קשיח", וכל פריט נבחר ידנית
        new() { Id = "hard_search_temp", Title = "קבצים זמניים של חיפוש Windows", Description = "", Path = @"%ProgramData%\Microsoft\Search\Data\Temp", RequiresAdmin = true, Level = "hard", Warning = "החיפוש ב-Windows עלול להיות איטי לזמן קצר" },
        new() { Id = "hard_chrome_cache", Title = "מטמון Chrome", Description = "בכל הפרופילים", Path = @"%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache|%LOCALAPPDATA%\Google\Chrome\User Data\*\Code Cache|%LOCALAPPDATA%\Google\Chrome\User Data\*\GPUCache", Level = "hard" },
        new() { Id = "hard_edge_cache", Title = "מטמון Edge", Description = "בכל הפרופילים", Path = @"%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Cache|%LOCALAPPDATA%\Microsoft\Edge\User Data\*\Code Cache|%LOCALAPPDATA%\Microsoft\Edge\User Data\*\GPUCache", Level = "hard" },
        new() { Id = "browsers_other", Title = "דפדפנים נוספים", Description = "Firefox, Brave, Opera ו-Vivaldi", Path = @"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Cache|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\Code Cache|%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\*\GPUCache|%LOCALAPPDATA%\Vivaldi\User Data\*\Cache|%LOCALAPPDATA%\Vivaldi\User Data\*\Code Cache|%LOCALAPPDATA%\Vivaldi\User Data\*\GPUCache|%LOCALAPPDATA%\Opera Software\Opera Stable\Cache|%LOCALAPPDATA%\Opera Software\Opera GX Stable\Cache", Level = "hard" },
        new() { Id = "hard_office_cache", Title = "מטמון התקנת Office", Description = "", Path = @"%SystemDrive%\MSOCache", RequiresAdmin = true, Level = "hard", Warning = "עלול לשבור תיקון או התקנה מחדש של Office, ויידרש מקור ההתקנה המקורי" },
        new() { Id = "hard_wu_download", Title = "הורדות עדכוני Windows", Description = "שירותי העדכונים ייעצרו לרגע ויופעלו שוב", Path = @"%WINDIR%\SoftwareDistribution\Download", RequiresAdmin = true, Level = "hard", StopServices = new List<string> { "wuauserv", "bits" }, Warning = "אל תנקה באמצע עדכון. עדכון שהורד חלקית יורד מחדש" },
        new() { Id = "hard_thumbnails", Title = "תמונות ממוזערות של Explorer", Description = "קבצים בשימוש ידולגו", Path = @"%LOCALAPPDATA%\Microsoft\Windows\Explorer", Pattern = "thumbcache_*.db", Level = "hard", Warning = "התמונות הממוזערות ייבנו מחדש, ותיקיות עם תמונות ייפתחו לאט בפעם הראשונה" },

        // כלי פיתוח: יורדים מחדש בבנייה הבאה
        new() { Id = "dev_nuget", Title = "מטמון NuGet", Description = "חבילות של פרויקטי .NET", Path = @"%USERPROFILE%\.nuget\packages", Level = "hard" },
        new() { Id = "dev_npm", Title = "מטמון npm", Description = "חבילות של Node.js", Path = @"%LOCALAPPDATA%\npm-cache", Level = "hard" },
        new() { Id = "dev_pip", Title = "מטמון pip", Description = "חבילות של Python", Path = @"%LOCALAPPDATA%\pip\Cache", Level = "hard" },
        new() { Id = "dev_gradle", Title = "מטמון Gradle", Description = "חבילות של פרויקטי Java ו-Android", Path = @"%USERPROFILE%\.gradle\caches", Level = "hard" },
        new() { Id = "dev_maven", Title = "מטמון Maven", Description = "חבילות של פרויקטי Java", Path = @"%USERPROFILE%\.m2\repository", Level = "hard" },
        new() { Id = "dev_go", Title = "מטמון Go", Description = "קבצי בנייה של Go", Path = @"%LOCALAPPDATA%\go-build", Level = "hard" },
        new() { Id = "dev_yarn", Title = "מטמון Yarn", Description = "חבילות של Node.js", Path = @"%LOCALAPPDATA%\Yarn\Cache", Level = "hard" },
        new() { Id = "dev_cargo", Title = "מטמון Cargo", Description = "חבילות של Rust", Path = @"%USERPROFILE%\.cargo\registry\cache|%USERPROFILE%\.cargo\registry\src", Level = "hard" },

        // גרפיקה ומשחקים
        new() { Id = "gfx_dx_shader", Title = "מטמון DirectX Shader", Description = "מאיצים טעינה של משחקים ותוכנות", Path = @"%LOCALAPPDATA%\D3DSCache", Level = "hard" },
        new() { Id = "gfx_nvidia_dx", Title = "מטמון NVIDIA DirectX", Description = "", Path = @"%LOCALAPPDATA%\NVIDIA\DXCache", Level = "hard" },
        new() { Id = "gfx_nvidia_gl", Title = "מטמון NVIDIA OpenGL", Description = "", Path = @"%LOCALAPPDATA%\NVIDIA\GLCache", Level = "hard" },
        new() { Id = "gfx_amd", Title = "מטמון AMD", Description = "", Path = @"%LOCALAPPDATA%\AMD\DxCache|%LOCALAPPDATA%\AMD\DxcCache|%LOCALAPPDATA%\AMD\VkCache|%LOCALAPPDATA%\AMD\GLCache", Level = "hard" },
        new() { Id = "gfx_intel", Title = "מטמון Intel", Description = "", Path = @"%LOCALAPPDATA%\Intel\ShaderCache", Level = "hard" },

        // תוכנות
        new() { Id = "app_discord", Title = "מטמון Discord", Description = "תמונות וקבצים שנשמרו מהשיחות", Path = @"%APPDATA%\discord\Cache", Level = "hard" },
        new() { Id = "app_vscode", Title = "מטמון VS Code", Description = "ההגדרות והתוספים נשארים", Path = @"%APPDATA%\Code\Cache|%APPDATA%\Code\CachedData", Level = "hard" },
        new() { Id = "app_adobe_media", Title = "מטמון מדיה של Adobe", Description = "קבצי תצוגה מקדימה של Premiere ו-After Effects", Path = @"%APPDATA%\Adobe\Common\Media Cache Files", Level = "hard" },

        // Windows
        new() { Id = "win_delivery_opt", Title = "מטמון Delivery Optimization", Description = "עדכונים שהורדו כדי לשתף עם מחשבים אחרים", Path = @"%WINDIR%\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_install_bt", Title = "קבצי התקנה זמניים של Windows", Description = "נשארים אחרי שדרוג גדול", Path = @"%SystemDrive%\$WINDOWS.~BT", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_install_ws", Title = "קבצי הורדה של שדרוג Windows", Description = "", Path = @"%SystemDrive%\$WINDOWS.~WS", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_defender_history", Title = "היסטוריית סריקות של Defender", Description = "", Path = @"%ProgramData%\Microsoft\Windows Defender\Scans\History", RequiresAdmin = true, Level = "hard" },
        new() { Id = "win_memory_dumps", Title = "קבצי זיכרון אחרי קריסת מערכת", Description = "נוצרים אחרי מסך כחול ויכולים להגיע לגיגה-בייטים", Path = @"%WINDIR%\Minidump|%WINDIR%\MEMORY.DMP|%WINDIR%\LiveKernelReports", RequiresAdmin = true, Level = "hard" },
    };

}
