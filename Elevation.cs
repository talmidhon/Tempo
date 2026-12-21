using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Tempo;

/// <summary>
/// הפעלה בהדלקה: משימה מתוזמנת בהרשאות גבוהות, ובדיקה שהתוכנה מותקנת בתיקייה מוגנת.
/// </summary>
internal static class Elevation
{
    /// <summary>true כשהתוכנה רצה מתוך Program Files (או Program Files x86): תיקייה שרק מנהל יכול לשנות.</summary>
    public static bool IsInstalledLocation()
    {
        var exeDir = Path.GetFullPath(AppContext.BaseDirectory);
        return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Where(p => p.Length > 0)
            .Any(p => exeDir.StartsWith(Path.GetFullPath(p).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>מפעיל או מכבה את הניקוי בהדלקה. דורש אישור של Windows. מחזיר false אם לא אושר או נכשל.</summary>
    public static bool SetStartup(bool enabled)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath ?? "", $"--set-startup {(enabled ? "on" : "off")}")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null) return false;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private const string TaskName = "Tempo";

    /// <summary>
    /// הצד המוגבה של ההפעלה בהדלקה: משימה מתוזמנת בהרשאות גבוהות שמריצה את התוכנה עם --auto בכל כניסה.
    /// נוצרת רק כשהתוכנה בתיקייה מוגנת, אחרת כל תוכנה רגילה יכלה להחליף את הקובץ ולקבל הרשאות מנהל.
    /// </summary>
    public static int RunStartupHelper(string[] args)
    {
        var on = Value(args, "--set-startup") == "on";
        if (!on) return Schtasks($"/Delete /TN {TaskName} /F") is 0 or 1 ? 0 : 1;

        var exe = Environment.ProcessPath ?? "";
        if (!IsInstalledLocation() || !File.Exists(exe)) return 2;

        var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        string Esc(string s) => System.Security.SecurityElement.Escape(s) ?? "";
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{Esc(user)}</UserId><Delay>PT30S</Delay></LogonTrigger></Triggers>
              <Principals><Principal id="A"><UserId>{Esc(user)}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <ExecutionTimeLimit>PT10M</ExecutionTimeLimit>
              </Settings>
              <Actions Context="A"><Exec><Command>{Esc(exe)}</Command><Arguments>--auto</Arguments></Exec></Actions>
            </Task>
            """;
        var file = Path.Combine(Path.GetTempPath(), $"tempo-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            return Schtasks($"/Create /TN {TaskName} /XML \"{file}\" /F");
        }
        finally { try { File.Delete(file); } catch (Exception) { /* קובץ זמני */ } }
    }

    private static int Schtasks(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("schtasks.exe", arguments) { CreateNoWindow = true, UseShellExecute = false });
        p?.WaitForExit();
        return p?.ExitCode ?? 1;
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
