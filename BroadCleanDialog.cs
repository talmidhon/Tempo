using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.IO;
using Microsoft.UI.Xaml.Media;

namespace Tempo;

/// <summary>
/// חלונית הניקוי הרחב: הפריטים מחולקים לקטגוריות, עם אזהרה אחת לכל קטגוריה. שום פריט לא מסומן מראש,
/// והגדלים נסרקים לבד כשהחלונית נפתחת (בלי למחוק). בתחתית מופיע סיכום של מה שיתפנה.
/// מחזירה את הפריטים שנבחרו.
/// </summary>
internal sealed class BroadCleanDialog
{
    private readonly FrameworkElement _root;
    private readonly List<(CleanupTarget Target, CheckBox Box, TextBlock Size)> _rows = new();
    private readonly Dictionary<string, long> _bytes = new();
    private readonly List<(Border Card, string Name, List<CheckBox> Boxes, List<CleanupTarget> Items, StackPanel Content)> _cards = new();
    // גובה מינימלי בזמן הסריקה, כדי שהחלונית לא תגדל בכל פעם שבלוק נוסף
    private readonly ScrollViewer _scroll = new() { MaxHeight = 380, MinHeight = 380 };
    private readonly StackPanel _pending = new() { Orientation = Orientation.Horizontal, Spacing = 10 };
    private readonly TextBlock _pendingText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] };
    private readonly List<string> _pendingNames = new();
    private readonly Border _oldWindows = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _summary;
    private StackPanel _list = new();

    public BroadCleanDialog(FrameworkElement root)
    {
        _root = root;
        // הסיכום תופס מקום תמיד (רק שקוף כשאין בחירה), כדי שהחלונית לא תקפוץ בסימון הפריט הראשון
        _summary = new TextBlock { Style = Res<Style>("BodyStrongTextBlockStyle"), Text = " ", Opacity = 0 };
    }

    public async Task<List<CleanupTarget>> PickAsync()
    {
        var list = new StackPanel { Spacing = 12 };
        _list = list;
        foreach (var (name, warning, items) in CleanCategory.Group(Cleaner.Targets.Where(t => !Cleaner.IsTemp(t))))
        {
            var card = new StackPanel { Spacing = 8 };
            var boxes = new List<CheckBox>();
            card.Children.Add(new TextBlock { Text = name, Style = Res<Style>("BodyStrongTextBlockStyle") });
            foreach (var target in items)
            {
                // שם הפריט מימין והגודל שלו באותה שורה משמאל, ומתחתיהם התיאור
                var size = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Style = Res<Style>("CaptionTextBlockStyle"), Foreground = Res<Brush>("TextFillColorSecondaryBrush") };
                var header = new Grid { ColumnSpacing = 12 };
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                header.Children.Add(new TextBlock { Text = target.Title, TextWrapping = TextWrapping.Wrap });
                Grid.SetColumn(size, 1);
                header.Children.Add(size);

                var text = new StackPanel { Spacing = 2 };
                text.Children.Add(header);
                if (!string.IsNullOrWhiteSpace(target.Description))
                    text.Children.Add(new TextBlock { Text = target.Description, TextWrapping = TextWrapping.Wrap, Style = Res<Style>("CaptionTextBlockStyle"), Foreground = Res<Brush>("TextFillColorSecondaryBrush") });
                var box = new CheckBox { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                card.Children.Add(box);
                boxes.Add(box);
                _rows.Add((target, box, size));
            }
            var border = new Border
            {
                Child = card, Padding = new Thickness(16, 12, 16, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Background = Res<Brush>("LayerOnAcrylicFillColorDefaultBrush"), BorderBrush = Res<Brush>("CardStrokeColorDefaultBrush"),
                // הבלוק נסתר עד שהבדיקה שלו מסתיימת, ואז עולה בהדרגה (ראו Reveal)
                Visibility = Visibility.Collapsed, Opacity = 0, RenderTransform = new Microsoft.UI.Xaml.Media.TranslateTransform { Y = 8 },
            };
            _cards.Add((border, name, boxes, items, card));
        }
        list.Children.Add(BuildOldWindowsNote());

        var bar = new DialogBar(Say("kit.cancel"), Say("clean"));
        bar.Action.IsEnabled = false;
        // רוחב קבוע, כדי שהחלונית לא תשנה גודל בזמן שהבלוקים נוספים
        var panel = new StackPanel { Spacing = 8, MinWidth = 486 };
        _scroll.Content = list;
        // בתחתית: מה שעדיין נבדק, עם טבעת
        _pending.Children.Add(new ProgressRing { IsActive = true, Width = 18, Height = 18 });
        _pending.Children.Add(_pendingText);
        panel.Children.Add(_scroll);
        panel.Children.Add(_pending);
        panel.Children.Add(_summary);
        panel.Children.Add(bar.Panel);

        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot, FlowDirection = FlowDirection.RightToLeft, RequestedTheme = _root.ActualTheme,
            Title = Say("broad.title"), Content = panel,
        };
        foreach (var row in _rows)
        {
            row.Box.Checked += (_, _) => Update(bar);
            row.Box.Unchecked += (_, _) => Update(bar);
        }

        _ = MeasureAsync(bar);
        var accepted = await bar.ShowAsync(dialog);
        return accepted ? _rows.Where(r => r.Box.IsChecked == true).Select(r => r.Target).ToList() : new();
    }

    /// <summary>סורק ברקע, בלי למחוק; הגדלים מופיעים ליד כל פריט כשהם מוכנים.</summary>
    private async Task MeasureAsync(DialogBar bar)
    {
        // TEMPO_TEST_OLDWIN: לבדיקות בלבד, מצביע על תיקייה שתוצג כאילו היא Windows.old
        var oldPath = Environment.GetEnvironmentVariable("TEMPO_TEST_OLDWIN") ?? Environment.ExpandEnvironmentVariables(@"%SystemDrive%\Windows.old");
        var oldTask = Task.Run(() => Directory.Exists(oldPath) ? Cleaner.Measure(oldPath).Bytes : -1L);
        _pendingNames.AddRange(_cards.Select(c => c.Name));
        ShowPending();
        // כל קטגוריה נבדקת במקביל, ובלוק שלה מופיע ברגע שהבדיקה שלו אמיתית הסתיימה. אין שום המתנה מלאכותית
        await Task.WhenAll(_cards.Select(async (card, i) =>
        {
            var rows = _rows.Where(r => card.Items.Contains(r.Target)).ToList();
            var result = await Task.Run(() => rows.Select(r => (r, Cleaner.MeasureTarget(r.Target))).ToList());
            // TEMPO_TEST_SLOW: לבדיקות בלבד, מאריך את הבדיקה של כל קטגוריה שנייה
            if (i % 2 == 1 && int.TryParse(Environment.GetEnvironmentVariable("TEMPO_TEST_SLOW"), out var slow) && slow > 0) await Task.Delay(slow);
            Apply(card, result);
            _pendingNames.Remove(card.Name);
            ShowPending();
            Update(bar);
        }));
        var oldBytes = await oldTask;
        if (oldBytes >= 0)
        {
            _oldWindows.Visibility = Visibility.Visible;
            ((TextBlock)((StackPanel)_oldWindows.Child).Children[0]).Text =
                Say("broad.old", ("size", Cleaner.FormatSize(oldBytes)));
        }
        _scroll.MinHeight = 0;
        Update(bar);
    }

    /// <summary>מציג בבלוק את התוצאות של הבדיקה שלו; בלוק בלי פריטים לא מופיע בכלל.</summary>
    private void Apply((Border Card, string Name, List<CheckBox> Boxes, List<CleanupTarget> Items, StackPanel Content) card,
        List<((CleanupTarget Target, CheckBox Box, TextBlock Size) Row, (int Files, long Bytes)? Size)> result)
    {
        foreach (var (row, size) in result)
        {
            // פריט שלא קיים במחשב הזה, או שהוא ריק, לא מוצג
            if (size is null or { Files: 0, Bytes: 0 }) row.Box.Visibility = Visibility.Collapsed;
            // תו כיווניות בתחילת הטקסט, כדי שהשורה תיקרא מימין לשמאל ולא תתהפך בגלל הגודל הלועזי
            row.Size.Text = size is { } s ? "\u200F" + Say("size.files", ("size", Cleaner.FormatSize(s.Bytes)), ("files", $"{s.Files:N0}")) : Say("size.missing");
            _bytes[row.Target.Id] = size?.Bytes ?? 0;
        }
        var shown = card.Items.Where((_, i) => card.Boxes[i].Visibility == Visibility.Visible).ToList();
        if (shown.Count == 0) return;
        var warning = CleanCategory.WarningFor(card.Name, shown);
        if (!string.IsNullOrEmpty(warning)) card.Content.Children.Insert(1, MainWindow.WarningText(warning));
        // בלוקים רק מתווספים לסוף הרשימה (לפני ההערה על Windows.old), כך שמה שכבר מוצג לא זז
        card.Card.Visibility = Visibility.Visible;
        _list.Children.Insert(_list.Children.Count - 1, card.Card);
        Reveal(card.Card, 0);
    }

    /// <summary>שורת המצב שבתחתית: מה שעדיין נבדק. נעלמת כשהכול הסתיים.</summary>
    private void ShowPending()
    {
        // השורה תופסת מקום גם כשהיא ריקה, כדי שהחלונית לא תתכווץ בסוף הבדיקה
        _pending.Opacity = _pendingNames.Count > 0 ? 1 : 0;
        _pendingText.Text = Say("broad.checking", ("names", string.Join(", ", _pendingNames)));
    }

    /// <summary>מעלה שורה בהדרגה: מתבהרת ועולה מעט למקומה, פחות מרבע שנייה. לא מעכבת שום בדיקה.</summary>
    private static void Reveal(UIElement line, int delayMs)
    {
        var ease = new Microsoft.UI.Xaml.Media.Animation.CubicEase { EasingMode = Microsoft.UI.Xaml.Media.Animation.EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(220));
        var begin = TimeSpan.FromMilliseconds(delayMs);
        var fade = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { From = 0, To = 1, BeginTime = begin, Duration = duration, EasingFunction = ease };
        var rise = new Microsoft.UI.Xaml.Media.Animation.DoubleAnimation { From = 8, To = 0, BeginTime = begin, Duration = duration, EasingFunction = ease };
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(fade, line);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(fade, "Opacity");
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(rise, line.RenderTransform);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(rise, "Y");
        var board = new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        board.Children.Add(fade);
        board.Children.Add(rise);
        board.Begin();
    }

    /// <summary>הפניה לניקוי הרשמי כש-Windows.old קיימת: מחיקה שלה דורשת יותר מקבצים, ולכן לא מוחקים אותה בעצמנו.</summary>
    private Border BuildOldWindowsNote()
    {
        var row = new StackPanel { Spacing = 4 };
        row.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Style = Res<Style>("CaptionTextBlockStyle") });
        var open = new HyperlinkButton { Content = Say("broad.old.open"), Padding = new Thickness(0) };
        open.Click += async (_, _) => await global::Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:storagesense"));
        row.Children.Add(open);
        _oldWindows.Child = row;
        _oldWindows.Padding = new Thickness(16, 12, 16, 12);
        _oldWindows.CornerRadius = new CornerRadius(8);
        _oldWindows.BorderThickness = new Thickness(1);
        _oldWindows.BorderBrush = Res<Brush>("CardStrokeColorDefaultBrush");
        _oldWindows.Background = Res<Brush>("LayerOnAcrylicFillColorDefaultBrush");
        return _oldWindows;
    }

    /// <summary>מעדכן את הסיכום שבתחתית ואת כפתור "נקה" לפי מה שמסומן.</summary>
    private void Update(DialogBar bar)
    {
        var chosen = _rows.Where(r => r.Box.IsChecked == true).ToList();
        bar.Action.IsEnabled = chosen.Count > 0;
        _summary.Opacity = chosen.Count > 0 ? 1 : 0;
        if (chosen.Count > 0)
            _summary.Text = Say("broad.total", ("size", Cleaner.FormatSize(chosen.Sum(r => _bytes.GetValueOrDefault(r.Target.Id)))));
    }

    private static T Res<T>(string key) => (T)Application.Current.Resources[key];
}
