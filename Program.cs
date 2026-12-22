using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Tempo;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Use();
        // הפעלה בהדלקת המחשב: מנקה בשקט ויוצא, בלי חלון
        if (args.Contains("--auto"))
        {
            // רק תיקיות ה-Temp: שום דבר שמשתמש עלול להצטער עליו.
            // רץ בהרשאות מנהל (משימה מתוזמנת), לכן רק מהרשימה המובנית ולא מהקובץ שהמשתמש יכול לערוך
            Cleaner.CleanTargets(TargetStore.LoadBuiltIn().Where(Cleaner.IsTemp).ToList());
            return;
        }

        // יצירה או מחיקה של המשימה המתוזמנת (בהרשאות מנהל, אחרי אישור המשתמש)
        if (args.Contains("--set-startup"))
        {
            Environment.ExitCode = Elevation.RunStartupHelper(args);
            return;
        }

        // הפעלה בלי הרשאות מנהל (קיצור ישיר, הצמדה לשורת המשימות, פתיחה ישירה של הקובץ):
        // מעבירים למשימה המתוזמנת שהמתקין יצר. היא רצה בהרשאות גבוהות בלי חלון אישור, כמו תוכנת מחשב רגילה
        if (!Cleaner.IsAdministrator() && !args.Contains("--multi") && RunsFromProgramFiles() && StartViaTask()) return;

        // מופע יחיד. --multi (לבדיקות בלבד) מאפשר עותק נוסף
        using var instance = new Mutex(false, "Local\\Tempo.Portable");
        bool ownsInstance;
        try { ownsInstance = args.Contains("--multi") || instance.WaitOne(0); }
        catch (AbandonedMutexException) { ownsInstance = true; }
        if (!ownsInstance) return;
        TargetStore.RemoveLegacyFile();
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(parameters =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>רק עותק מותקן ב-Program Files מועבר למשימה (היא מצביעה אליו); בפיתוח מריצים ישירות.</summary>
    private static bool RunsFromProgramFiles()
    {
        var path = Environment.ProcessPath;
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return !string.IsNullOrEmpty(path) && path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>מפעיל את המשימה TempoApp. false אם אין משימה, ואז התוכנה מבקשת הרשאות בעצמה.</summary>
    private static bool StartViaTask()
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/Run /TN TempoApp")
            { CreateNoWindow = true, UseShellExecute = false });
            if (process is null) return false;
            process.WaitForExit(15000);
            if (process.ExitCode == 0) return true;
        }
        catch (Exception) { }

        // אין משימה (למשל התקנה ישנה): פותחים את עצמנו מחדש עם בקשת הרשאות רגילה
        try
        {
            using var elevated = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            return elevated is not null;
        }
        catch (Exception) { return true; } // המשתמש סירב לבקשה: יוצאים בשקט
    }
}
