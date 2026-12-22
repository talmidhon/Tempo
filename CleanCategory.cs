namespace Tempo;

/// <summary>
/// קטגוריות של הניקוי הרחב. אזהרה אחת לכל קטגוריה במקום אזהרה לכל פריט.
/// האזהרה מורכבת ממשפט כללי של הקטגוריה ומהערות של הפריטים שמוצגים בפועל, כך שאין אזהרה על פריט שלא קיים.
/// פריט שלא שייך לאף קטגוריה נכנס לקטגוריה משלו עם האזהרה של עצמו.
/// </summary>
internal sealed record CleanCategory(string Name, string Warning, string[] Ids)
{
    private static readonly string Crash = Say("note.crash");
    private static readonly string Update = Say("note.update");

    public static readonly CleanCategory[] All =
    {
        new(Say("category.browsers"), Say("category.browsers.warning"),
            new[] { "inet_cache", "hard_chrome_cache", "hard_edge_cache", "browsers_other" }),
        new(Say("category.reports"), "",
            new[] { "crash_dumps", "wer_reports", "win_memory_dumps", "win_defender_history" }),
        new(Say("category.updates"), "",
            new[] { "hard_wu_download", "win_delivery_opt", "win_install_bt", "win_install_ws", "hard_office_cache" }),
        new(Say("category.search"), Say("category.search.warning"),
            new[] { "hard_search_temp", "hard_thumbnails" }),
        new(Say("category.graphics"), Say("category.graphics.warning"),
            new[] { "gfx_dx_shader", "gfx_nvidia_dx", "gfx_nvidia_gl", "gfx_amd", "gfx_intel" }),
        new(Say("category.apps"), Say("category.apps.warning"),
            new[] { "app_discord", "app_vscode", "app_adobe_media" }),
        new(Say("category.dev"), Say("category.dev.warning"),
            new[] { "dev_nuget", "dev_npm", "dev_pip", "dev_gradle", "dev_maven", "dev_go", "dev_yarn", "dev_cargo" }),
        new(Say("category.bin"), Say("category.bin.warning"),
            new[] { "recycle_bin" }),
    };

    /// <summary>משפט אזהרה שמתאים לפריט מסוים בלבד. מופיע רק כשהפריט מוצג.</summary>
    private static readonly Dictionary<string, string> Notes = new()
    {
        ["crash_dumps"] = Crash,
        ["wer_reports"] = Crash,
        ["win_memory_dumps"] = Crash,
        ["win_defender_history"] = Say("note.defender"),
        ["hard_wu_download"] = Update,
        ["win_delivery_opt"] = Update,
        ["win_install_bt"] = Update,
        ["win_install_ws"] = Update,
        ["hard_office_cache"] = Say("note.office"),
        ["dev_maven"] = Say("note.maven"),
    };

    /// <summary>האזהרה של קטגוריה, לפי הפריטים שמוצגים בה: המשפט הכללי ואחריו הערות הפריטים, בלי כפילויות.</summary>
    public static string WarningFor(string categoryName, IEnumerable<CleanupTarget> items)
    {
        var category = All.FirstOrDefault(c => c.Name == categoryName);
        if (category is null) return items.Select(t => t.Warning).FirstOrDefault(w => !string.IsNullOrEmpty(w)) ?? "";
        var sentences = new[] { category.Warning }
            .Concat(items.Select(t => Notes.GetValueOrDefault(t.Id) ?? ""))
            .Where(s => !string.IsNullOrEmpty(s))
            .Distinct();
        return string.Join(" ", sentences);
    }

    /// <summary>מקבץ פריטים לפי קטגוריה, בסדר הקטגוריות. פריטים לא מוכרים בסוף, כל אחד עם האזהרה שלו.</summary>
    public static List<(string Name, string Warning, List<CleanupTarget> Items)> Group(IEnumerable<CleanupTarget> targets)
    {
        var list = targets.ToList();
        var groups = new List<(string, string, List<CleanupTarget>)>();
        foreach (var c in All)
        {
            var items = list.Where(t => c.Ids.Contains(t.Id)).ToList();
            if (items.Count > 0) groups.Add((c.Name, WarningFor(c.Name, items), items));
        }
        foreach (var t in list.Where(t => !All.Any(c => c.Ids.Contains(t.Id))))
            groups.Add((t.Title, t.Warning, new List<CleanupTarget> { t }));
        return groups;
    }
}
