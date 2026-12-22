using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Tempo;

/// <summary>פריט ניקוי אחד: תיקייה שמותר לרוקן, או סל המחזור (Path = null).</summary>
public sealed record CleanupTarget(
    string Id,
    string Title,
    string Description,
    string? Path,
    bool RequiresAdmin,
    bool DefaultOn,
    string Level = "basic",
    string Pattern = "*",
    IReadOnlyList<string>? StopServices = null,
    string Warning = "");

/// <summary>סיכום של הרצת ניקוי.</summary>
public sealed record CleanResult(long BytesFreed, int FilesDeleted, int Skipped, long SkippedBytes = 0);

public static class Cleaner
{
    /// <summary>
    /// המקורות לניקוי: הרשימה המובנית בלבד. התוכנה רצה כמנהל, ולכן לא קוראים קובץ בתיקיית המשתמש שניתן לעריכה.
    /// </summary>
    public static IReadOnlyList<CleanupTarget> Targets { get; } = TargetStore.LoadBuiltIn();

    /// <summary>תיקיות ה-Temp בלבד: הניקוי הבטוח, שגם רץ בהדלקת המחשב.</summary>
    public static bool IsTemp(CleanupTarget target) => target.Id is "user_temp" or "windows_temp";

    /// <summary>מנקה את כל הפריטים שנבחרו. רץ מחוץ לממשק.</summary>
    public static CleanResult CleanTargets(IEnumerable<CleanupTarget> targets, IProgress<double>? progress = null)
    {
        bool isAdmin = IsAdministrator();
        long bytes = 0, skippedBytes = 0;
        int deleted = 0, skipped = 0;

        var list = targets.ToList();

        // התקדמות: סופרים מראש כמה קבצים יש בכל פריט, ומדווחים לפי הקבצים שטופלו מתוך הסך
        var weights = new long[list.Count];
        long total = 0, done = 0, reported = -1;
        if (progress is not null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                weights[i] = Math.Max(1, MeasureTarget(list[i])?.Files ?? 0);
                total += weights[i];
            }
            progress.Report(0);
        }
        void Step()
        {
            if (progress is null) return;
            long percent = Math.Min(100, done * 100 / total);
            if (percent == reported) return;
            reported = percent;
            progress.Report(percent / 100.0);
        }
        long before = 0;

        for (int index = 0; index < list.Count; index++)
        {
            var target = list[index];
            before += weights[index];
            try
            {
                if (target.Path is null)
                {
                    if (!EmptyRecycleBin()) skipped++;
                    continue;
                }

                if (target.RequiresAdmin && !isAdmin)
                {
                    skipped++;
                    continue;
                }
                CleanOne(target);
            }
            finally
            {
                // גם פריט שדולג או נספר פחות מהצפוי מקדם את הפס עד סוף חלקו
                done = Math.Max(done, before);
                Step();
            }
        }

        if (progress is not null) progress.Report(1);
        return new CleanResult(bytes, deleted, skipped, skippedBytes);

        void CleanOne(CleanupTarget target)
        {
            // שירותים שצריך לעצור לפני הניקוי (למשל עדכוני Windows); מפעילים אותם שוב בסוף
            var stopped = new List<string>();
            try
            {
                if (target.StopServices is { Count: > 0 })
                {
                    foreach (var service in target.StopServices)
                        if (RunSc("stop", service)) stopped.Add(service);
                }

                var r = CleanPaths(target.Path!, target.Pattern, () => { done++; Step(); });
                bytes += r.BytesFreed;
                deleted += r.FilesDeleted;
                skipped += r.Skipped;
                skippedBytes += r.SkippedBytes;
            }
            finally
            {
                for (int i = stopped.Count - 1; i >= 0; i--)
                    RunSc("start", stopped[i]);
            }
        }
    }

    /// <summary>
    /// מרחיב מפרט מיקומים לנתיבים קיימים. אפשר כמה מיקומים מופרדים ב-"|", ובמקטע של תיקייה אפשר "*"
    /// (למשל "...\User Data\*\Cache" לכל הפרופילים של דפדפן). מיקום שלא קיים לא מוחזר.
    /// </summary>
    public static List<string> ResolvePaths(string spec)
    {
        var result = new List<string>();
        foreach (var part in spec.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!part.Contains('*'))
            {
                if (Directory.Exists(part) || File.Exists(part)) result.Add(part);
                continue;
            }
            var segments = part.Split('\\');
            ExpandGlob(segments[0] + "\\", segments, 1, result);
        }
        return result;
    }

    private static void ExpandGlob(string basePath, string[] segments, int index, List<string> result)
    {
        if (index >= segments.Length)
        {
            if (Directory.Exists(basePath) || File.Exists(basePath)) result.Add(basePath);
            return;
        }
        var segment = segments[index];
        if (!segment.Contains('*'))
        {
            ExpandGlob(System.IO.Path.Combine(basePath, segment), segments, index + 1, result);
            return;
        }
        foreach (var dir in SafeDirectories(basePath, segment))
            ExpandGlob(dir, segments, index + 1, result);
    }

    private static List<string> SafeDirectories(string basePath, string pattern)
    {
        try
        {
            return Directory.Exists(basePath)
                ? Directory.EnumerateDirectories(basePath, pattern)
                    .Where(d => !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)).ToList()
                : new List<string>();
        }
        catch (Exception)
        {
            return new List<string>();
        }
    }

    /// <summary>מנקה את כל המיקומים של פריט (ראו ResolvePaths).</summary>
    private static CleanResult CleanPaths(string spec, string pattern, Action? onFile = null)
    {
        long bytes = 0, skippedBytes = 0;
        int deleted = 0, skipped = 0;
        foreach (var path in ResolvePaths(spec))
        {
            var r = CleanFolder(path, pattern, onFile);
            bytes += r.BytesFreed; deleted += r.FilesDeleted; skipped += r.Skipped; skippedBytes += r.SkippedBytes;
        }
        return new CleanResult(bytes, deleted, skipped, skippedBytes);
    }

    /// <summary>
    /// מוחק קבצים בתוך התיקייה, ואז תת־תיקיות ריקות. התיקייה עצמה נשארת.
    /// קובץ שנעלם או שאין הרשאה לו – מדלגים עליו בלי לעצור. אם הנתיב הוא קובץ בודד, מוחק אותו.
    /// </summary>
    public static CleanResult CleanFolder(string root, string pattern = "*", Action? onFile = null)
    {
        if (File.Exists(root))
        {
            long size = 0;
            try
            {
                var single = new FileInfo(root);
                size = single.Length;
                single.Attributes = FileAttributes.Normal;
                single.Delete();
                return new CleanResult(size, 1, 0);
            }
            catch (Exception)
            {
                return new CleanResult(0, 0, 1, size);
            }
        }
        if (!Directory.Exists(root)) return new CleanResult(0, 0, 0);

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        long bytes = 0, skippedBytes = 0;
        int deleted = 0, skipped = 0;

        var files = new List<string>();
        try
        {
            files.AddRange(Directory.EnumerateFiles(root, pattern, options));
        }
        catch (Exception)
        {
            skipped++;
        }

        foreach (var file in files)
        {
            long size = 0;
            try
            {
                var info = new FileInfo(file);
                size = info.Length;
                info.Attributes = FileAttributes.Normal;
                info.Delete();
                bytes += size;
                deleted++;
            }
            catch (Exception)
            {
                skipped++;
                skippedBytes += size;
            }
            onFile?.Invoke();
        }

        var dirs = new List<string>();
        try
        {
            dirs.AddRange(Directory.EnumerateDirectories(root, "*", options));
        }
        catch (Exception)
        {
            skipped++;
        }

        // מוחקים תיקיות רק כשמנקים את כל הקבצים. כשיש סינון (למשל thumbcache_*), לא נוגעים בתיקיות
        if (pattern != "*") dirs.Clear();

        // מהעמוקה לשטחית, כדי שתיקייה תימחק אחרי התיקיות שבתוכה
        foreach (var dir in dirs.OrderByDescending(d => d.Length))
        {
            try
            {
                Directory.Delete(dir, false);
            }
            catch (Exception)
            {
                // תיקייה לא ריקה או נעולה – מדלגים
            }
        }

        return new CleanResult(bytes, deleted, skipped, skippedBytes);
    }

    /// <summary>
    /// בודק כמה קבצים ומקום יימחקו מהתיקייה, בלי למחוק כלום.
    /// </summary>
    public static (int Files, long Bytes) Measure(string root, string pattern = "*")
    {
        if (File.Exists(root))
        {
            try { return (1, new FileInfo(root).Length); } catch (Exception) { return (0, 0); }
        }
        if (!Directory.Exists(root)) return (0, 0);

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        int files = 0;
        long bytes = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(root, pattern, options))
            {
                try
                {
                    bytes += new FileInfo(file).Length;
                    files++;
                }
                catch (Exception)
                {
                    // קובץ שנעלם בזמן הספירה – מדלגים
                }
            }
        }
        catch (Exception)
        {
            // תיקייה שלא ניתנת לקריאה – מחזירים מה שנספר
        }

        return (files, bytes);
    }

    /// <summary>מפעיל או עוצר שירות של Windows דרך sc.exe. מחזיר true אם הצליח.</summary>
    private static bool RunSc(string verb, string service)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("sc.exe", $"{verb} {service}")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (process is null) return false;
            process.WaitForExit(30000);
            return process.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool IsAdministrator()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SHERB_NOCONFIRMATION = 0x1;
    private const uint SHERB_NOPROGRESSUI = 0x2;
    private const uint SHERB_NOSOUND = 0x4;

    /// <summary>מרוקן את סל המחזור. מחזיר false רק בכשל אמיתי (סל ריק נחשב הצלחה).</summary>
    public static bool EmptyRecycleBin()
    {
        int hr = SHEmptyRecycleBin(IntPtr.Zero, null,
            SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        // S_OK = 0, S_FALSE = 1 (הסל כבר ריק)
        return hr == 0 || hr == 1;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "", "KB", "MB", "GB" };
        double size = bytes;
        int i = 0;
        while (size >= 1024 && i < units.Length - 1)
        {
            size /= 1024;
            i++;
        }
        // בידוד משמאל לימין, כדי שבטקסט עברי יוצג "5.1 GB" ולא "GB 5.1"
        return i == 0 ? Say("size.bytes", ("count", bytes)) : $"\u200E{size:0.0} {units[i]}\u200F";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo { public int Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? root, ref RecycleBinInfo info);

    /// <summary>גודל סל המחזור בכל הכוננים, בלי למחוק.</summary>
    public static (int Files, long Bytes) MeasureRecycleBin()
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBinW(null, ref info) == 0 ? ((int)info.Items, info.Bytes) : (0, 0);
    }

    /// <summary>גודל פריט לפני ניקוי, בלי למחוק. null אם התיקייה לא קיימת.</summary>
    public static (int Files, long Bytes)? MeasureTarget(CleanupTarget target)
    {
        if (target.Path is null) return MeasureRecycleBin();
        var paths = ResolvePaths(target.Path);
        if (paths.Count == 0) return null;
        int files = 0;
        long bytes = 0;
        foreach (var path in paths)
        {
            var m = Measure(path, target.Pattern);
            files += m.Files; bytes += m.Bytes;
        }
        return (files, bytes);
    }
}
