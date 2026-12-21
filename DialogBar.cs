using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tempo;

/// <summary>
/// שורת כפתורים קלאסית בתחתית חלונית: כפתורים בגודל רגיל, מוצמדים לשמאל. "ביטול" הוא ברירת המחדל
/// (הבולט, וקיבל את המיקוד), ו-Esc סוגר. מחליף את הכפתורים הרחבים של ContentDialog.
/// </summary>
internal sealed class DialogBar
{
    public Button Cancel { get; }
    public Button Action { get; }
    public StackPanel Panel { get; }

    public DialogBar(string cancel, string action)
    {
        Cancel = new Button { Content = cancel, MinWidth = 88, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        Action = new Button { Content = action, MinWidth = 88 };
        Panel = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 0),
            FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right,
        };
        // משמאל לימין: "נקה" ואז "ביטול" (בעברית, "ביטול" ראשון מימין)
        Panel.Children.Add(Action);
        Panel.Children.Add(Cancel);
    }

    /// <summary>מציג את החלונית; מחזיר true רק אם נלחץ כפתור הפעולה.</summary>
    public async Task<bool> ShowAsync(ContentDialog dialog)
    {
        var accepted = false;
        Action.Click += (_, _) => { accepted = true; dialog.Hide(); };
        Cancel.Click += (_, _) => dialog.Hide();
        dialog.Opened += (_, _) => Cancel.Focus(FocusState.Programmatic);
        dialog.KeyDown += (_, e) => { if (e.Key == global::Windows.System.VirtualKey.Escape) dialog.Hide(); };
        await dialog.ShowAsync();
        return accepted;
    }
}
