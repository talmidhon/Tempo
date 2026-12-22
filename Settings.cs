using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Tempo;

/// <summary>הגדרות של המשתמש.</summary>
public sealed class AppSettings
{
    public List<string> Selected { get; set; } = new();
    public bool RunAtStartup { get; set; }
    public bool AutoUpdate { get; set; }
    public bool Beta { get; set; }
    /// <summary>הגרסה שכבר נוסתה לבד. כל גרסה מנוסה פעם אחת.</summary>
    public string? AutoTried { get; set; }
    public DateTimeOffset? DebugUntil { get; set; }
}

public static class Settings
{
    /// <summary>תיקיית הנתונים של המשתמש. התוכנה מותקנת ב-Program Files, שם אי אפשר לכתוב בלי הרשאות מנהל.</summary>
    public static string DataDir
    {
        get
        {
#if DEBUG
            // עותק בדיקה לא נוגע בהגדרות האמיתיות. לא קיים בגרסה שמופצת.
            if (Environment.GetEnvironmentVariable("TEMPO_TEST_DATA") is { Length: > 0 } test) return Directory.CreateDirectory(test).FullName;
#endif
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tempo");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize(File.ReadAllText(FilePath), TempoJsonContext.Default.AppSettings);
                if (loaded is not null) return loaded;
            }
        }
        catch (Exception)
        {
            // קובץ פגום – חוזרים לברירות מחדל
        }

        return new AppSettings
        {
            Selected = Cleaner.Targets.Where(t => t.DefaultOn).Select(t => t.Id).ToList(),
            RunAtStartup = false,
        };
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, TempoJsonContext.Default.AppSettings));
        }
        catch (Exception)
        {
            // שמירה נכשלה – ההגדרה תקפה לסשן הנוכחי בלבד
        }
    }
}

/// <summary>
/// הפעלה בהדלקת המחשב: משימה מתוזמנת בהרשאות גבוהות (כדי לנקות גם את Temp של Windows).
/// יצירתה דורשת אישור של Windows, והיא נוצרת רק כשהתוכנה מותקנת ב-Program Files.
/// </summary>
public static class Startup
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Tempo";

    /// <summary>מחזיר false אם לא אושר או נכשל; אז ההגדרה לא משתנה.</summary>
    public static bool Set(bool enabled)
    {
        if (!Elevation.SetStartup(enabled)) return false;
        // גרסאות קודמות רשמו מפתח Run רגיל: מסירים אותו כדי שהניקוי לא ירוץ פעמיים
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, true);
        if (key?.GetValue(ValueName) is not null) key.DeleteValue(ValueName, false);
        return true;
    }
}
