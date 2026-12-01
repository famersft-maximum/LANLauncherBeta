using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace LANLauncher;

/// <summary>Вкладка «Гейминг»: режим перед игрой, проверка пинга, мышь, быстрые ссылки и статистика.</summary>
public sealed class GamingPage : UserControl
{
    private static readonly (string Name, string Host)[] PingTargets =
    {
        ("Cloudflare", "1.1.1.1"),
        ("Google", "8.8.8.8"),
        ("Steam", "steamcommunity.com"),
        ("Faceit", "faceit.com")
    };

    private readonly TextBlock _boostStatus = UiKit.Text("", 13, FontWeights.Normal, "TextSoft", new Thickness(0, 4, 0, 0));
    private readonly TextBlock _pingResult = UiKit.Text("", 13, FontWeights.Normal, "TextSoft", new Thickness(0, 4, 0, 0));
    private readonly TextBlock _mouseStatus = UiKit.Text("", 12, FontWeights.Normal, "TextMuted", new Thickness(0, 4, 0, 0));
    private readonly TextBox _pingHost = new() { Text = "", MinWidth = 220, Margin = new Thickness(0, 0, 10, 10), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel _statsHost = new();
    private bool _pinging;

    public GamingPage()
    {
        Content = UiKit.Page("Гейминг", "Всё, что помогает играть быстрее и комфортнее.", out var body);
        var settings = App.Settings;

        // ----- Режим перед игрой -----
        var boost = new StackPanel();
        boost.Children.Add(UiKit.Section("РЕЖИМ ПЕРЕД ИГРОЙ"));
        boost.Children.Add(UiKit.Text("Одним нажатием подготавливает Windows к игре. Ничего не удаляется: план питания можно вернуть кнопкой ниже.", 13, FontWeights.Normal, "TextMuted", new Thickness(0, 0, 0, 16)));

        boost.Children.Add(UiKit.ToggleRow("План питания «Высокая производительность»", "Процессор и видеокарта не снижают частоту.", settings.BoostPower, on => Save(() => settings.BoostPower = on), out _));
        boost.Children.Add(UiKit.ToggleRow("Освободить оперативную память", "Сжимает рабочие наборы фоновых программ.", settings.BoostMemory, on => Save(() => settings.BoostMemory = on), out _));
        boost.Children.Add(UiKit.ToggleRow("Сбросить кэш DNS", "Помогает, если игры долго подключаются к серверам.", settings.BoostDns, on => Save(() => settings.BoostDns = on), out _));
        boost.Children.Add(UiKit.ToggleRow("Закрыть лишние программы", "Список ниже. Несохранённые данные в них потеряются.", settings.BoostKillApps, on => Save(() => settings.BoostKillApps = on), out _));

        var killBox = new TextBox { Text = settings.BoostKillList, Margin = new Thickness(0, 0, 0, 14), VerticalContentAlignment = VerticalAlignment.Center };
        killBox.TextChanged += (_, _) => Save(() => settings.BoostKillList = killBox.Text.Trim());
        boost.Children.Add(UiKit.Text("Процессы через запятую (без .exe)", 12, FontWeights.Normal, "TextMuted", new Thickness(2, 0, 0, 6)));
        boost.Children.Add(killBox);

        boost.Children.Add(UiKit.ToggleRow("Включать автоматически при запуске игры из лаунчера", "А когда игра закроется, план питания вернётся сам.", settings.BoostAuto, on => Save(() => settings.BoostAuto = on), out _));

        var boostButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        boostButtons.Children.Add(UiKit.ActionButton("Включить сейчас", async (_, _) =>
        {
            _boostStatus.Text = "Применяю…";
            _boostStatus.Text = await GameBoost.ApplyAsync();
        }, accent: true));
        boostButtons.Children.Add(UiKit.ActionButton("Вернуть как было", async (_, _) => _boostStatus.Text = await GameBoost.RestoreAsync()));
        boost.Children.Add(boostButtons);
        boost.Children.Add(_boostStatus);
        body.Children.Add(UiKit.Card(boost));

        // ----- Пинг -----
        var ping = new StackPanel();
        ping.Children.Add(UiKit.Section("ПРОВЕРКА СЕТИ"));
        ping.Children.Add(UiKit.Text("Пинг до популярных серверов и до своего адреса (например, IP игрового сервера).", 13, FontWeights.Normal, "TextMuted", new Thickness(0, 0, 0, 14)));

        var pingRow = new WrapPanel();
        pingRow.Children.Add(_pingHost);
        pingRow.Children.Add(UiKit.ActionButton("Проверить", async (_, _) => await RunPingAsync(), accent: true));
        ping.Children.Add(UiKit.Text("Свой адрес (необязательно)", 12, FontWeights.Normal, "TextMuted", new Thickness(2, 0, 0, 6)));
        ping.Children.Add(pingRow);
        ping.Children.Add(_pingResult);
        body.Children.Add(UiKit.Card(ping));

        // ----- Мышь -----
        var mouse = new StackPanel();
        mouse.Children.Add(UiKit.Section("МЫШЬ"));
        mouse.Children.Add(UiKit.ToggleRow("Отключить ускорение указателя", "Курсор двигается ровно за рукой — нужно в шутерах. Применяется сразу.", false,
            on => _mouseStatus.Text = GameBoost.SetMouseAcceleration(!on)
                ? (on ? "Ускорение отключено." : "Ускорение включено (как по умолчанию в Windows).")
                : "Не удалось изменить настройку мыши.", out _));
        mouse.Children.Add(_mouseStatus);
        body.Children.Add(UiKit.Card(mouse));

        // ----- Быстрые ссылки -----
        var links = new StackPanel();
        links.Children.Add(UiKit.Section("БЫСТРЫЙ ДОСТУП"));
        var linkButtons = new WrapPanel();
        linkButtons.Children.Add(UiKit.ActionButton("Графика Windows", (_, _) => Open("ms-settings:display-advanced-graphics")));
        linkButtons.Children.Add(UiKit.ActionButton("Игровой режим", (_, _) => Open("ms-settings:gaming-gamemode")));
        linkButtons.Children.Add(UiKit.ActionButton("Дисплей и частота", (_, _) => Open("ms-settings:display")));
        linkButtons.Children.Add(UiKit.ActionButton("Диспетчер задач", (_, _) => Open("taskmgr")));
        linkButtons.Children.Add(UiKit.ActionButton("Монитор ресурсов", (_, _) => Open("resmon")));
        linkButtons.Children.Add(UiKit.ActionButton("Мышь", (_, _) => Open("main.cpl")));
        linkButtons.Children.Add(UiKit.ActionButton("Звук", (_, _) => Open("mmsys.cpl")));
        links.Children.Add(linkButtons);
        body.Children.Add(UiKit.Card(links));

        // ----- Статистика -----
        var stats = new StackPanel();
        stats.Children.Add(UiKit.Section("МОЯ СТАТИСТИКА"));
        stats.Children.Add(_statsHost);
        body.Children.Add(UiKit.Card(stats));

        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) RefreshStats();
        };
    }

    private static void Save(Action change)
    {
        change();
        App.Settings.Save();
    }

    private static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Gaming.Open " + target, ex); }
    }

    private void RefreshStats()
    {
        _statsHost.Children.Clear();
        var library = (Application.Current.MainWindow as MainWindow)?.CurrentLibrary;
        if (library == null || library.Games.Count == 0)
        {
            _statsHost.Children.Add(UiKit.Text("Пока нет игр в библиотеке.", 13, FontWeights.Normal, "TextMuted"));
            return;
        }

        var total = TimeSpan.FromSeconds(library.Games.Sum(g => g.PlaySeconds));
        _statsHost.Children.Add(UiKit.Text($"Всего наиграно: {(int)total.TotalHours} ч {total.Minutes} мин · игр в библиотеке: {library.Games.Count}", 14, FontWeights.SemiBold, "TextMain", new Thickness(0, 0, 0, 12)));

        var top = library.Games.Where(g => g.PlaySeconds > 0).OrderByDescending(g => g.PlaySeconds).Take(5).ToList();
        if (top.Count == 0)
        {
            _statsHost.Children.Add(UiKit.Text("Запусти игру из лаунчера, и здесь появится время.", 13, FontWeights.Normal, "TextMuted"));
            return;
        }

        var maxSeconds = top[0].PlaySeconds;
        foreach (var game in top)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

            var name = UiKit.Text(game.Name, 13, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            name.Margin = new Thickness(0, 0, 12, 0);

            var bar = new ProgressBar { Minimum = 0, Maximum = maxSeconds, Value = game.PlaySeconds, Height = 8, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(bar, 1);

            var time = UiKit.Text(game.PlayTimeText, 12, FontWeights.Normal, "TextMuted");
            time.HorizontalAlignment = HorizontalAlignment.Right;
            time.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(time, 2);

            row.Children.Add(name);
            row.Children.Add(bar);
            row.Children.Add(time);
            _statsHost.Children.Add(row);
        }
    }

    private async Task RunPingAsync()
    {
        if (_pinging) return;
        _pinging = true;
        _pingResult.Text = "Проверяю…";

        try
        {
            var targets = PingTargets.ToList();
            var custom = _pingHost.Text.Trim();
            if (custom.Length > 0) targets.Insert(0, ("Свой адрес", custom));

            var builder = new StringBuilder();
            foreach (var (name, host) in targets)
            {
                var line = await MeasureAsync(host);
                builder.AppendLine($"{name} ({host}): {line}");
                _pingResult.Text = builder.ToString().TrimEnd();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Gaming.Ping", ex);
            _pingResult.Text = "Не удалось проверить сеть: " + ex.Message;
        }
        finally
        {
            _pinging = false;
        }
    }

    private static async Task<string> MeasureAsync(string host)
    {
        const int attempts = 6;
        var times = new List<long>();
        using var ping = new Ping();

        for (var i = 0; i < attempts; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 1500);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            catch
            {
                return "адрес недоступен";
            }
            await Task.Delay(120);
        }

        if (times.Count == 0) return "нет ответа";
        var loss = (attempts - times.Count) * 100 / attempts;
        return $"{times.Average():0} мс (мин {times.Min()}, макс {times.Max()}), потери {loss}%";
    }
}
