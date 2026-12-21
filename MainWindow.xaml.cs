using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Tempo;

public sealed partial class MainWindow : Window
{
    private readonly bool _isAdmin = Cleaner.IsAdministrator();
    private readonly AppSettings _settings = Settings.Load();
    private bool _busy, _loading = true;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "app.ico"));
        RTLHelper.Apply(this, Root);
        FooterVersion.Text = $"טמפו גרסה {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        if (Environment.GetCommandLineArgs().Contains("--theme=dark")) Root.RequestedTheme = ElementTheme.Dark;
        if (Environment.GetCommandLineArgs().Contains("--theme=light")) Root.RequestedTheme = ElementTheme.Light;
        Viewport.RequestedTheme = Root.RequestedTheme;
        // התחתית נשארת בתחתית החלון
        Viewport.SizeChanged += (_, args) => Root.MinHeight = args.NewSize.Height;
        AppWindow.Closing += (_, args) => { if (_busy) args.Cancel = true; };

        StartupSwitch.IsOn = _settings.RunAtStartup;
        _loading = false;
        Root.Loaded += Loaded;
    }

    private void Loaded(object sender, RoutedEventArgs args)
    {
        Root.Loaded -= Loaded;
        var scale = Root.XamlRoot.RasterizationScale;
        var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(Math.Min((int)(945 * scale), area.Width - 24), Math.Min((int)(640 * scale), area.Height - 24)));
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min((int)(700 * scale), area.Width - 24);
            presenter.PreferredMinimumHeight = Math.Min((int)(500 * scale), area.Height - 24);
        }
        Viewport.Focus(FocusState.Programmatic); // בלי מסגרת מיקוד על כפתור לפני שהמשתמש פעל
        Viewport.ChangeView(null, 0, null, true);
        _ = MeasureAsync();
        _ = CheckUpdateAsync();
        // חזרה לחלון: הגדלים אולי השתנו בינתיים
        Activated += async (_, a) => { if (a.WindowActivationState != WindowActivationState.Deactivated) await MeasureAsync(); };
    }

    /// <summary>שורת אזהרה בצבע בולט, עם המילה "אזהרה" כדי שלא נסמוך על הצבע בלבד.</summary>
    internal static TextBlock WarningText(string warning)
    {
        var block = (TextBlock)XamlReader.Load(
            "<TextBlock xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TextWrapping='Wrap' " +
            "Foreground='{ThemeResource AttentionBrush}' Style='{StaticResource CaptionTextBlockStyle}'/>");
        block.Text = "אזהרה: " + warning;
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
        TempCaption.Text = $"יתפנו כ-{Cleaner.FormatSize(_tempBytes)} • {_tempFiles:N0} קבצים";
    }

    private void Startup_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = StartupSwitch.IsOn;
        string? problem = null;
        if (on && !Elevation.IsInstalledLocation())
            problem = "זמין רק בתוכנה מותקנת. התקן את טמפו ופתח אותה מתפריט התחל.";
        else if (!Startup.Set(on))
            problem = "ההגדרה לא שונתה כי לא אושרו הרשאות מנהל.";

        if (problem is null)
        {
            _settings.RunAtStartup = on;
            Settings.Save(_settings);
            return;
        }
        ShowError("לא ניתן לשנות את הניקוי בהדלקה.", problem);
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
        var chosen = await new BroadCleanDialog(Root).PickAsync();
        if (chosen.Count == 0) return;
        if (!await ConfirmItems("למחוק את הפריטים שנבחרו?", chosen, "מחק")) return;
        var result = await Run(HardButton, HardRing, HardIcon, p => Cleaner.CleanTargets(chosen, p));
        HardCaption.Text = Summary(result);
        await MeasureAsync();
    }

    /// <summary>מריץ ניקוי ברקע; מקום הפקד מתחלף לטבעת ואחר כך לסימן וי לרגע.</summary>
    private async Task<CleanResult> Run(Button button, ProgressRing ring, FontIcon icon, Func<IProgress<double>, CleanResult> work)
    {
        _busy = true;
        ErrorBar.IsOpen = false;
        TempButton.IsEnabled = HardButton.IsEnabled = false;
        button.Visibility = Visibility.Collapsed;
        ring.IsActive = true;
        CleanBar.Value = 0;
        CleanPercent.Text = "סופר קבצים…";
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

    private AppRelease? _offered;

    /// <summary>בודק ברקע אם יצאה גרסה חדשה; בכישלון או בלי חיבור לא מציג כלום.</summary>
    private async Task CheckUpdateAsync()
    {
#if !DEBUG
        if (!_isAdmin) return;
#endif
        var release = await AppUpdates.CheckAsync(CancellationToken.None);
        if (release is null) return;
        _offered = release;
        UpdateBar.Title = $"יצאה גרסה חדשה: {release.Version}";
        UpdateBar.Message = string.Join("\n", new[] { release.Message, release.WhatsNew }.Where(t => !string.IsNullOrWhiteSpace(t)));
        UpdateBar.IsClosable = !release.IsCritical;
        UpdateBar.IsOpen = true;
    }

    private async void Update_Click(object sender, RoutedEventArgs args)
    {
        if (_busy || _offered is null) return;
        var release = _offered;
        var details = UpdateBar.Message;
        _busy = true;
        UpdateButton.IsEnabled = false;
        UpdateBar.IsClosable = false;
        try
        {
            var progress = new Progress<double>(p => UpdateBar.Message = $"מוריד את הגרסה החדשה… {p:P0}");
            UpdateBar.Message = "מוריד את הגרסה החדשה…";
            var path = await AppUpdates.DownloadAsync(release, progress, CancellationToken.None);
            AppUpdates.LaunchInstaller(path);
            _busy = false;
            Application.Current.Exit();
        }
        catch (Exception)
        {
            _busy = false;
            UpdateButton.IsEnabled = true;
            UpdateBar.IsClosable = !release.IsCritical;
            UpdateBar.Message = details;
            ShowError("העדכון נכשל.", "הגרסה הנוכחית נשארה כמות שהיא. נסה שוב מאוחר יותר.");
        }
    }

    private async Task RestoreLater(Button button, FontIcon icon)
    {
        await Task.Delay(1500);
        icon.Visibility = Visibility.Collapsed;
        button.Visibility = Visibility.Visible;
        TempButton.IsEnabled = HardButton.IsEnabled = true;
    }

    private static string Summary(CleanResult result)
    {
        var text = $"פונו {Cleaner.FormatSize(result.BytesFreed)} • {result.FilesDeleted:N0} קבצים";
        if (result.SkippedBytes > 0)
            text += $" • דולגו {Cleaner.FormatSize(result.SkippedBytes)} ({result.Skipped:N0} קבצים) שהיו בשימוש";
        else if (result.Skipped > 0)
            text += $" • {result.Skipped:N0} פריטים דולגו";
        return text;
    }

    private void ShowError(string title, string message)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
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
        var bar = new DialogBar("ביטול", action);
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new ScrollViewer { Content = panel, MaxHeight = 380 });
        content.Children.Add(bar.Panel);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, FlowDirection = FlowDirection.RightToLeft, RequestedTheme = Root.ActualTheme,
            Title = title, Content = content,
        };
        return await bar.ShowAsync(dialog);
    }

    private async void Github_Click(object sender, RoutedEventArgs args) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri("https://github.com/talmidhon"));
    private async void Mitmachim_Click(object sender, RoutedEventArgs args) =>
        await global::Windows.System.Launcher.LaunchUriAsync(new Uri("https://mitmachim.top/user/%D7%AA%D7%9C%D7%9E%D7%99%D7%93%D7%94%D7%95%D7%9F"));
}
