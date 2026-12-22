#nullable enable
using System;
using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Talmidhon.Kit;

/// <summary>עדכון לתוכנה עם מתקין (Inno Setup).</summary>
public static class InstallerUpdate
{
    public const string Arguments = "/SILENT /NORESTART /CLOSEAPPLICATIONS /relaunch=1";

    /// <summary>
    /// תיקייה חדשה להורדה. כשהתוכנה רצה כמנהל רק מנהלים יכולים לכתוב בה,
    /// כדי שתוכנה אחרת לא תחליף את הקובץ לפני שהוא רץ כמנהל.
    /// </summary>
    public static string CreateDownloadFolder(KitApp app)
    {
        var name = "update-" + Guid.NewGuid().ToString("N");
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            return Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), app.Name + "-" + name)).FullName;

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), app.Name);
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, name);
        ProtectedFolder().CreateDirectory(path);
        return path;
    }

    public static DirectorySecurity ProtectedFolder()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
            security.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    /// <summary>
    /// מאמת שוב ומפעיל. הקובץ מוחזק פתוח עד שהמתקין עלה, ולכן מה שרץ הוא מה שאומת.
    /// אחרי הקריאה התוכנה נסגרת, והמתקין פותח אותה מחדש.
    /// </summary>
    public static async Task LaunchAsync(string path, string sha256, CancellationToken token)
    {
        await using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actual = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(held, token));
        if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase)) throw new KitException("kit.file.hash");
        using var process = Process.Start(new ProcessStartInfo(path, Arguments) { UseShellExecute = true });
    }

    /// <summary>מוריד, מאמת ומפעיל את המתקין. אחרי הקריאה התוכנה נסגרת.</summary>
    public static async Task UpdateAsync(UpdateService service, KitApp app, IProgress<double>? progress, CancellationToken token)
    {
        var path = Path.Combine(CreateDownloadFolder(app), app.FileName);
        var release = await service.DownloadAsync(path, progress, token);
        token.ThrowIfCancellationRequested();
        await LaunchAsync(path, release.Sha256!, token);
    }

    /// <summary>מוחק הורדות של עדכונים קודמים. קובץ שעדיין בשימוש נשאר לפעם הבאה.</summary>
    public static void Clean(KitApp app)
    {
        foreach (var (root, pattern) in new[]
        {
            (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), app.Name), "update-*"),
            (Path.GetTempPath(), app.Name + "-update-*")
        })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var folder in Directory.GetDirectories(root, pattern))
                try { if (!File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) Directory.Delete(folder, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
