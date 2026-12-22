using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

public sealed partial class MainWindow : Window, IShellHost
{
    private readonly bool _isAdmin = Cleaner.IsAdministrator();
    private readonly AppSettings _settings = Settings.Load();
    private bool _busy, _updating, _loading = true;

    public MainWindow()
    {
        InitializeComponent();
        Shell.Attach(this, this, Say("footer.version", ("version", AppInfo.DisplayVersion)), height: 680);
        AppWindow.Closing += (_, args) => { if (_busy && !_updating) args.Cancel = true; };
        StartupSwitch.IsOn = _settings.RunAtStartup;
        _loading = false;
        Shell.Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        Shell.Loaded -= OnLoaded;
        _ = MeasureAsync();
        _ = Shell.CheckUpdateAsync();
        // חזרה לחלון: הגדלים אולי השתנו בינתיים
        Activated += async (_, a) => { if (a.WindowActivationState != WindowActivationState.Deactivated) await MeasureAsync(); };
    }

    /// <summary>שורת אזהרה בצבע בולט, עם המילה "אזהרה" כדי שלא נסמוך על הצבע בלבד.</summary>
    internal static TextBlock WarningText(string warning)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CautionCaptionStyle"] };
        block.Text = Say("warning", ("text", warning));
        return block;
    }

    private long _tempBytes;
    private int _tempFiles;
    private bool _measuring, _showTempTotal = true;

    /// <summary>סורק ברקע את גודל תיקיות ה-Temp, בלי למחוק ובלי חיווי טעינה; מעדכן רק את הטקסט.</summary>
    private async Task MeasureAsync()
    {
        if (_measuring || _busy) return;
        _measuring = true;
        try
        {
            var targets = Cleaner.Targets.Where(Cleaner.IsTemp).ToList();
            var sizes = await Task.Run(() => targets.Select(Cleaner.MeasureTarget).ToList());
            _tempBytes = sizes.Sum(s => s?.Bytes ?? 0);
            _tempFiles = sizes.Sum(s => s?.Files ?? 0);
            UpdateTempTotal();
        }
        finally { _measuring = false; }
    }

    private void UpdateTempTotal()
    {
        if (!_showTempTotal) return;
        TempCaption.Text = Say("temp.total", ("size", Cleaner.FormatSize(_tempBytes)), ("files", $"{_tempFiles:N0}"));
    }

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = StartupSwitch.IsOn;
        string? problem = null;
        if (on && !Elevation.IsInstalledLocation())
            problem = Say("startup.installedOnly");
        else if (!Startup.Set(on))
            problem = Say("startup.denied");

        if (problem is null)
        {
            _settings.RunAtStartup = on;
            Settings.Save(_settings);
            return;
        }
        Shell.ShowProblem(Say("startup.failed"), problem);
        _loading = true; StartupSwitch.IsOn = !on; _loading = false;
    }

    /// <summary>ניקוי Temp בלחיצה אחת, בלי אישור: מוחקים רק קבצים שהתוכנות יוצרות מחדש.</summary>
    private async void Temp_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var chosen = Cleaner.Targets.Where(Cleaner.IsTemp).ToList();
        if (chosen.Count == 0) return;
        var result = await Run(TempButton, TempRing, TempIcon, p => Cleaner.CleanTargets(chosen, p));
        TempCaption.Text = Summary(result);
        _showTempTotal = false;
        await MeasureAsync();
    }

    /// <summary>ניקוי רחב: חלונית בחירה (עם אזהרות), ואחריה אישור סופי עם רשימת מה שיימחק.</summary>
    private async void Hard_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        List<CleanupTarget> chosen;
        Shell.Asking = true;
        try
        {
            chosen = await new BroadCleanDialog(Shell).PickAsync();
            if (chosen.Count == 0 || !await ConfirmItems(Say("delete.ask"), chosen, Say("delete"))) return;
        }
        finally { Shell.Asking = false; }
        var result = await Run(HardButton, HardRing, HardIcon, p => Cleaner.CleanTargets(chosen, p));
        HardCaption.Text = Summary(result);
        await MeasureAsync();
    }

    /// <summary>מריץ ניקוי ברקע; מקום הפקד מתחלף לטבעת ואחר כך לסימן וי לרגע.</summary>
    private async Task<CleanResult> Run(Button button, ProgressRing ring, FontIcon icon, Func<IProgress<double>, CleanResult> work)
    {
        _busy = true;
        Shell.Problem.IsOpen = false;
        TempButton.IsEnabled = HardButton.IsEnabled = false;
        button.Visibility = Visibility.Collapsed;
        ring.IsActive = true;
        CleanBar.Value = 0;
        CleanPercent.Text = Say("counting");
        CleanProgress.Visibility = Visibility.Visible;
        var progress = new Progress<double>(p =>
        {
            CleanBar.Value = p;
            CleanPercent.Text = $"\u200F{p:P0}";
        });
        try { return await Task.Run(() => work(progress)); }
        finally
        {
            CleanProgress.Visibility = Visibility.Collapsed;
            ring.IsActive = false;
            icon.Visibility = Visibility.Visible;
            _busy = false;
            _ = RestoreLater(button, icon);
        }
    }

    // ---- מה שהמסך המשותף צריך לדעת על טמפו

    LogFile IShellHost.Log => AppInfo.Log;
    MenuChoices IShellHost.Choices => new(_settings.AutoUpdate, _settings.Beta, _settings.DebugUntil, _settings.AutoTried);
    bool IShellHost.Busy => _busy;

    bool IShellHost.Save(MenuChoices choices)
    {
        (_settings.AutoUpdate, _settings.Beta, _settings.DebugUntil, _settings.AutoTried) = (choices.AutoUpdate, choices.Beta, choices.DebugUntil, choices.AutoTried);
        Settings.Save(_settings);
        return true;
    }

    async Task IShellHost.RefreshAsync()
    {
        _showTempTotal = true;
        await Task.WhenAll(MeasureAsync(), Shell.CheckUpdateAsync());
    }

    async Task<AppRelease?> IShellHost.FindUpdateAsync(CancellationToken token)
    {
#if !DEBUG
        if (!_isAdmin) return null;
#endif
        AppInfo.Updates.Beta = _settings.Beta;
        return await Task.Run(() => { InstallerUpdate.Clean(AppInfo.Identity); return AppInfo.Updates.CheckAsync(token); }, token);
    }

    void IShellHost.OnUpdating(bool started)
    {
        _busy = _updating = started;
        TempButton.IsEnabled = HardButton.IsEnabled = !started;
    }

    Task IShellHost.InstallUpdateAsync(IProgress<double> progress, CancellationToken token) =>
        InstallerUpdate.UpdateAsync(AppInfo.Updates, AppInfo.Identity, progress, token);

    string IShellHost.CreateReport() => FaultReport.Create(Settings.DataDir, AppInfo.Identity, AppInfo.Log,
    [
        ("Administrator", _isAdmin), ("Installed", Elevation.IsInstalledLocation()), ("Clean at startup", _settings.RunAtStartup),
        ("Automatic update", _settings.AutoUpdate), ("Trial versions", _settings.Beta), ("Language", Texts.Current.Language),
    ]);

    // ---- ניקוי

    private async Task RestoreLater(Button button, FontIcon icon)
    {
        await Task.Delay(1500);
        icon.Visibility = Visibility.Collapsed;
        button.Visibility = Visibility.Visible;
        TempButton.IsEnabled = HardButton.IsEnabled = true;
    }

    private static string Summary(CleanResult result)
    {
        var text = Say("done", ("size", Cleaner.FormatSize(result.BytesFreed)), ("files", $"{result.FilesDeleted:N0}"));
        AppInfo.Log.Write($"ניקוי: {result}");
        if (result.SkippedBytes > 0)
            text = Say("done.busy", ("done", text), ("size", Cleaner.FormatSize(result.SkippedBytes)), ("files", $"{result.Skipped:N0}"));
        else if (result.Skipped > 0)
            text = Say("done.skipped", ("done", text), ("count", $"{result.Skipped:N0}"));
        return text;
    }

    /// <summary>אישור מחיקה: הפריטים לפי קטגוריה, עם אזהרה אחת לקטגוריה. ברירת המחדל "ביטול".</summary>
    private async Task<bool> ConfirmItems(string title, IEnumerable<CleanupTarget> items, string action)
    {
        var panel = new StackPanel { Spacing = 12 };
        foreach (var (name, warning, group) in CleanCategory.Group(items))
        {
            var block = new StackPanel { Spacing = 2 };
            block.Children.Add(new TextBlock { Text = name, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
            foreach (var item in group.Where(i => i.Title != name))
                block.Children.Add(new TextBlock { Text = "• " + item.Title, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrEmpty(warning)) block.Children.Add(WarningText(warning));
            panel.Children.Add(block);
        }
        var bar = new DialogBar(Say("kit.cancel"), action);
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 380 });
        content.Children.Add(bar.Panel);
        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot, FlowDirection = FlowDirection.RightToLeft, RequestedTheme = Shell.ActualTheme,
            Title = title, Content = content,
        };
        return await bar.ShowAsync(dialog);
    }
}
