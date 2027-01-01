using Microsoft.Extensions.DependencyInjection;
using System.Text;

namespace V1Island;

public partial class App : Application
{
    internal const string InstanceName = @"Local\V1Island-f6e4b7a1";
    private Mutex? instance;
    private ServiceProvider? services;
    private Wf.NotifyIcon? tray;
    private IslandWindow? island;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, InstanceName, out bool first);
        if (!first)
        {
            nint existing = Native.FindWindow(null, Native.Title);
            if (existing != 0 && !e.Args.Contains("--background")) Native.PostMessage(existing, Native.ProcessActivateMessage, 0, 0);
            Shutdown();
            return;
        }

        try
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
            services = new ServiceCollection()
                .AddSingleton<Store>(_ => new Store())
                .AddSingleton<Countdown>()
                .AddSingleton<AudioService>(_ => new AudioService())
                .AddSingleton<MediaService>()
                .AddSingleton<SystemService>()
                .AddSingleton<Extras>()
                .AddSingleton<IslandWindow>()
                .BuildServiceProvider();
            island = services.GetRequiredService<IslandWindow>();
            MainWindow = island;
            CreateTray();
            island.Start();
            if (e.Args.Contains("--settings")) island.OpenSettings();
            else if (e.Args.Contains("--dashboard")) island.Open(Page.Dashboard);
            else if (e.Args.Contains("--show")) island.Open();
        }
        catch (Exception ex)
        {
            string log = Path.Combine(Path.GetTempPath(), "V1Island-startup.txt");
            File.WriteAllText(log, ex.ToString(), Encoding.UTF8);
            MessageBox.Show($"Не удалось запустить V1 Island. Подробности в {log}", Native.Title, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void CreateTray()
    {
        if (island == null) return;
        var menu = new Wf.ContextMenuStrip
        {
            ShowImageMargin = false, Renderer = new TrayTheme(),
            BackColor = TrayTheme.ColorFor("PopupFill"), ForeColor = TrayTheme.ColorFor("Ink")
        };
        menu.Items.Add("Домой", null, (_, _) => island.Open(Page.Home));
        menu.Items.Add("Открыть большую панель", null, (_, _) => island.Open(Page.Dashboard));
        menu.Items.Add("Избранное", null, (_, _) => island.Open(Page.Favorites));
        menu.Items.Add("Снимок области", null, (_, _) => island.Screenshot());
        menu.Items.Add("Таймер сна", null, (_, _) => island.Open(Page.Sleep));
        menu.Items.Add("Нагрузка ПК", null, (_, _) => island.Open(Page.Performance));
        var settings = menu.Items.Add("Настройки", null, (_, _) => island.OpenSettings());
        var quiet = menu.Items.Add("Не беспокоить", null, (_, _) => island.ToggleDoNotDisturb());
        menu.Opening += (_, _) =>
        {
            settings.Text = island.Updates.Indicator == Visibility.Visible ? "Настройки · Доступно обновление" : "Настройки";
            quiet.Text = island.QuietMode ? "Включить уведомления" : "Не беспокоить";
            menu.BackColor = TrayTheme.ColorFor("PopupFill");
            menu.ForeColor = TrayTheme.ColorFor("Ink");
        };
        menu.Items.Add("Выход", null, (_, _) => Shutdown());
        foreach (Wf.ToolStripItem item in menu.Items) item.Padding = new Wf.Padding(12,7,12,7);
        tray = new Wf.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application, Text = Native.Title, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Wf.MouseButtons.Left) island.Open(); };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        island?.Stop();
        if (tray != null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Icon?.Dispose();
            tray.Dispose();
        }
        services?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }
}

