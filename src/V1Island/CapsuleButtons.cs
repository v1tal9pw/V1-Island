using System.Windows.Automation;
using System.Windows.Shapes;

namespace V1Island;

internal sealed record CapsuleItem(string Label, string Icon, Page? Destination = null, QuickAction? Quick = null)
{
    internal string Id => Destination?.ToString() ?? Quick?.ToString() ?? "Settings";

    internal static readonly CapsuleItem[] Options =
    [
        new("Микрофон", Glyph.Mic, Quick: QuickAction.Microphone),
        new("Снимок области", Glyph.Camera, Quick: QuickAction.Capture),
        new("Не беспокоить", "\uE708", Quick: QuickAction.Quiet),
        new("Настройки звука Windows", Glyph.Volume, Quick: QuickAction.Sound),
        new("Плеер", Glyph.Music, Page.Player),
        new("Микшер", "\uE9E9", Page.Audio),
        new("Буфер обмена", "\uE77F", Page.Buffer),
        new("Избранное", "\uE734", Page.Favorites),
        new("Таймер сна", "\uE823", Page.Sleep),
        new("Нагрузка ПК", Glyph.Monitor, Page.Performance),
        new("Таймер", Glyph.Timer, Page.Timer),
        new("Заметки", Glyph.Note, Page.Notes),
        new("Домой", Glyph.Home, Page.Home),
        new("Большая панель", Glyph.Grid, Page.Dashboard),
        new("OBS Studio", "\uE714", Page.Studio),
        new("Настройки", Glyph.Settings)
    ];
}

internal sealed partial class IslandWindow
{
    private const int CapsuleButtonSpace = 34;
    private readonly List<Action<bool?>> microphoneIndicators = [];

    private Button MicrophoneButton(bool withLabel = false)
    {
        var button = Ui.Button(withLabel ? "Выключить / включить микрофон" : "Заглушить / включить микрофон",
            () => audio.ToggleMute(true));
        var icon = Ui.Icon(Glyph.Mic);
        var slash = new Line
        {
            X1 = 1, Y1 = 1, X2 = 17, Y2 = 17, Stroke = Brushes.White, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        var mark = new Grid { Width = 18, Height = 18, Children = { icon, slash } };
        var caption = Ui.Text("", 12);
        var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark } };
        if (withLabel) content.Children.Add(caption.WithMargin(new Thickness(6, 0, 0, 0)));
        button.Content = content;
        ToolTipService.SetShowOnDisabled(button, true);
        bool? last = null;
        bool initialized = false;
        void Update(bool? muted)
        {
            if (initialized && muted == last) return;
            initialized = true;
            last = muted;
            string state = muted switch
            {
                true => "Микрофон выключен",
                false => "Микрофон включён",
                null => "Микрофон недоступен"
            };
            button.IsEnabled = muted.HasValue;
            button.ToolTip = muted switch
            {
                true => "Микрофон выключен · Нажмите, чтобы включить",
                false => "Микрофон включён · Нажмите, чтобы выключить",
                null => state
            };
            AutomationProperties.SetItemStatus(button, state);
            AutomationProperties.SetHelpText(button, (string)button.ToolTip);
            caption.Text = state;
            slash.Visibility = muted == true ? Visibility.Visible : Visibility.Collapsed;
            icon.Foreground = muted.HasValue ? Ui.Ink : Ui.Muted;
            if (muted == true) button.Background = Ui.Solid(245, 188, 46, 63);
            else button.ClearValue(Control.BackgroundProperty);
        }
        microphoneIndicators.Add(Update);
        Update(audio.MicMuted);
        return button;
    }

    private Button CapsuleButton(CapsuleItem item)
    {
        var button = item.Quick is { } quick ? QuickButton(quick) :
            Ui.Button(item.Label, () =>
            {
                if (item.Destination is { } target) Open(target);
                else OpenSettings();
            });
        if (item.Quick != QuickAction.Microphone)
        {
            button.Content = Ui.Icon(item.Icon);
            button.ToolTip = item.Quick == QuickAction.Quiet && prefs.DoNotDisturb ? "Включить уведомления" : item.Label;
        }
        button.Padding = new Thickness(0);
        button.Width = 30;
        button.Margin = new Thickness(0, 0, CapsuleButtonSpace - 30, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        return button;
    }
}

internal sealed partial class SettingsWindow
{
    private Border CapsuleButtons()
    {
        var choices = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        var files = Ui.Check("Файлы", prefs.ShowCapsuleFiles, enabled =>
        {
            prefs.ShowCapsuleFiles = enabled;
            preview.Refresh(rebuild: true);
            SaveSoon();
        });
        files.Margin = new Thickness(0, 3, 10, 3);
        choices.Children.Add(files);
        foreach (var item in CapsuleItem.Options)
        {
            var check = Ui.Check(item.Label, prefs.CapsuleButtons.Contains(item.Id), enabled =>
            {
                if (enabled) prefs.CapsuleButtons.Add(item.Id);
                else prefs.CapsuleButtons.Remove(item.Id);
                preview.Refresh(rebuild: true);
                SaveSoon();
            });
            check.Margin = new Thickness(0, 3, 10, 3);
            choices.Children.Add(check);
        }
        return Ui.Card(Ui.Stack(Ui.Text("Кнопки капсулы", 15, true),
            Paragraph("«Файлы» всегда справа, когда кнопка включена. Остальные кнопки идут в порядке выбора. Чтобы переместить кнопку в конец, снимите галочку и поставьте её снова."),
            choices));
    }
}
