using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace LANLauncher;

/// <summary>Вкладка «Оптимизация»: выбираешь, что отключить или настроить в Windows (через реестр, службы и cmd), с откатом.</summary>
public sealed class OptimizePage : UserControl
{
    private readonly Dictionary<string, CheckBox> _boxes = new();
    private readonly HashSet<string> _applied = TweakRunner.LoadApplied();
    private readonly TextBlock _log = UiKit.Text("", 13, FontWeights.Normal, "TextSoft", new Thickness(0, 6, 0, 0));
    private readonly StackPanel _wallpaperHost = new();
    private CheckBox? _restorePoint;
    private bool _busy;

    public OptimizePage()
    {
        Content = UiKit.Page("Оптимизация", "Выбери, что настроить в Windows. Всё, кроме разовой очистки, можно откатить.", out var body);

        // ----- Права администратора -----
        if (!PerfMonitor.IsElevated)
        {
            var admin = new StackPanel();
            admin.Children.Add(UiKit.Text("Нужны права администратора", 16, FontWeights.Bold));
            admin.Children.Add(UiKit.Text("Пункты с пометкой «админ» меняют службы и системный реестр. Без прав администратора они будут пропущены.", 13, FontWeights.Normal, "TextMuted", new Thickness(0, 5, 0, 14)));
            admin.Children.Add(UiKit.ActionButton("Перезапустить от администратора", (_, _) => RestartAsAdmin(), accent: true));
            body.Children.Add(UiKit.Card(admin));
        }

        // ----- Быстрый выбор -----
        var quick = new WrapPanel();
        quick.Children.Add(UiKit.ActionButton("Выбрать рекомендуемое", (_, _) => SelectWhere(t => t.Recommended)));
        quick.Children.Add(UiKit.ActionButton("Выбрать всё", (_, _) => SelectWhere(_ => true)));
        quick.Children.Add(UiKit.ActionButton("Снять выбор", (_, _) => SelectWhere(_ => false)));
        body.Children.Add(quick);

        // ----- Группы -----
        foreach (var group in TweakCatalog.All.GroupBy(t => t.Group))
        {
            var panel = new StackPanel();
            panel.Children.Add(UiKit.Section(group.Key.ToUpperInvariant()));

            foreach (var tweak in group)
            {
                var badges = new StackPanel { Orientation = Orientation.Horizontal };
                if (_applied.Contains(tweak.Id)) badges.Children.Add(UiKit.Chip("ПРИМЕНЕНО", "Accent"));
                if (tweak.NeedsAdmin) badges.Children.Add(UiKit.Chip("админ"));
                if (tweak.NeedsReboot) badges.Children.Add(UiKit.Chip("перезагрузка"));
                if (tweak.Revert == null) badges.Children.Add(UiKit.Chip("разово"));

                var row = UiKit.ToggleRow(tweak.Title, tweak.Description, false, _ => { }, out var box, Wrap(badges));
                _boxes[tweak.Id] = box;
                panel.Children.Add(row);
            }
            body.Children.Add(UiKit.Card(panel));
        }

        // ----- Запуск -----
        var run = new StackPanel();
        run.Children.Add(UiKit.Section("ПРИМЕНЕНИЕ"));
        run.Children.Add(UiKit.ToggleRow("Создать точку восстановления Windows", "Перед изменениями. Требует прав администратора и включённой защиты системы.", PerfMonitor.IsElevated, _ => { }, out var restore));
        _restorePoint = restore;

        var buttons = new WrapPanel();
        buttons.Children.Add(UiKit.ActionButton("Применить выбранное", async (_, _) => await ApplyAsync(revert: false), accent: true));
        buttons.Children.Add(UiKit.ActionButton("Откатить выбранное", async (_, _) => await ApplyAsync(revert: true)));
        run.Children.Add(buttons);
        run.Children.Add(_log);
        body.Children.Add(UiKit.Card(run));

        // ----- Обои после оптимизации -----
        _wallpaperHost.Visibility = Visibility.Collapsed;
        body.Children.Add(_wallpaperHost);
    }

    private static Border Wrap(StackPanel badges)
    {
        var host = new Border { Child = badges, Margin = new Thickness(0) };
        return host;
    }

    private void SelectWhere(Func<Tweak, bool> predicate)
    {
        foreach (var tweak in TweakCatalog.All)
            _boxes[tweak.Id].IsChecked = predicate(tweak);
    }

    private async Task ApplyAsync(bool revert)
    {
        if (_busy) return;

        var selected = TweakCatalog.All.Where(t => _boxes[t.Id].IsChecked == true).ToList();
        if (revert) selected = selected.Where(t => t.Revert != null).ToList();
        if (selected.Count == 0)
        {
            _log.Text = "Сначала отметь, что нужно сделать.";
            return;
        }

        _busy = true;
        try
        {
            if (!revert && _restorePoint?.IsChecked == true)
            {
                _log.Text = "Создаю точку восстановления…";
                var created = await TweakRunner.CreateRestorePointAsync();
                if (!created) _log.Text = "Точку восстановления создать не удалось (защита системы выключена или она уже создавалась недавно). Продолжаю.";
            }

            var results = await TweakRunner.RunAsync(selected, revert, text => Dispatcher.BeginInvoke(new Action(() => _log.Text = text)));

            var ok = results.Count(r => r.Success);
            var lines = results.Where(r => !r.Success).Select(r => $"✕ {r.Tweak.Title}: {r.Message}").ToList();
            var reboot = results.Any(r => r.Success && r.Tweak.NeedsReboot);

            var summary = $"{(revert ? "Откат" : "Готово")}: успешно {ok} из {results.Count}.";
            if (reboot) summary += " Чтобы часть изменений вступила в силу, перезагрузи ПК.";
            if (lines.Count > 0) summary += Environment.NewLine + string.Join(Environment.NewLine, lines);
            _log.Text = summary;

            if (!revert && ok > 0) ShowWallpaperOffer();
        }
        catch (Exception ex)
        {
            Log.Error("Optimize.Apply", ex);
            _log.Text = "Что-то пошло не так: " + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    // ---------- Предложение поставить обои ----------

    private void ShowWallpaperOffer()
    {
        _wallpaperHost.Children.Clear();
        _wallpaperHost.Visibility = Visibility.Visible;

        var offer = new StackPanel();
        offer.Children.Add(UiKit.Text("Поставить обои LANLauncher?", 18, FontWeights.Bold));
        offer.Children.Add(UiKit.Text("Логотип и название по центру, от них расходится оранжевый свет. Выбери разрешение своего монитора.", 13, FontWeights.Normal, "TextMuted", new Thickness(0, 5, 0, 16)));

        var size = "1920x1080";
        offer.Children.Add(UiKit.ComboRow("Разрешение обоев", null,
            new[] { ("Full HD · 1920×1080", "1920x1080"), ("2K · 2560×1440", "2560x1440"), ("4K · 3840×2160", "3840x2160") },
            DefaultSize(), tag => size = tag));

        var status = UiKit.Text("", 13, FontWeights.Normal, "TextSoft", new Thickness(0, 4, 0, 0));
        size = DefaultSize();

        var buttons = new WrapPanel();
        buttons.Children.Add(UiKit.ActionButton("Поставить на рабочий стол", (_, _) =>
        {
            var path = Make(size, status);
            if (path == null) return;
            status.Text = WallpaperMaker.SetAsDesktop(path) ? "Обои установлены." : "Не удалось поставить обои. Файл сохранён: " + path;
        }, accent: true));
        buttons.Children.Add(UiKit.ActionButton("Только сохранить файл", (_, _) =>
        {
            var path = Make(size, status);
            if (path == null) return;
            status.Text = "Сохранено: " + path;
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { /* не критично */ }
        }));
        buttons.Children.Add(UiKit.ActionButton("Не сейчас", (_, _) => _wallpaperHost.Visibility = Visibility.Collapsed));
        offer.Children.Add(buttons);
        offer.Children.Add(status);

        _wallpaperHost.Children.Add(UiKit.Card(offer));
    }

    private static string DefaultSize()
    {
        var current = DisplayManager.GetCurrent();
        if (current is { } mode)
        {
            if (mode.Width >= 3200) return "3840x2160";
            if (mode.Width >= 2300) return "2560x1440";
        }
        return "1920x1080";
    }

    private static string? Make(string size, TextBlock status)
    {
        var parts = size.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height)) return null;

        try
        {
            status.Text = "Рисую обои…";
            return WallpaperMaker.Create(width, height);
        }
        catch (Exception ex)
        {
            Log.Error("Wallpaper.Create", ex);
            status.Text = "Не удалось создать обои: " + ex.Message;
            return null;
        }
    }

    private static void RestartAsAdmin()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (path == null) return;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // пользователь отказался в окне UAC
        }
        catch (Exception ex)
        {
            Log.Error("Optimize.Admin", ex);
        }
    }
}
