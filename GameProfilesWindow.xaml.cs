using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>
/// Встроенная программа настройки игр: добавляешь игру и сразу выбираешь для неё разрешение,
/// частоту, масштабирование и виджеты. Лаунчер включит этот режим при запуске и вернёт прежний после игры.
/// </summary>
public partial class GameProfilesWindow : Window
{
    private static readonly (int Width, int Height)[] FallbackResolutions =
    {
        (3840, 2160), (2560, 1440), (1920, 1080), (1680, 1050), (1600, 1200), (1440, 1080), (1280, 1024),
        (1280, 960), (1280, 720), (1152, 864), (1024, 768), (800, 600)
    };

    private readonly GameProfileService _service = GameProfileService.Instance;
    private readonly ObservableCollection<OptionItem> _rows = new();
    private readonly GameLibrary? _library;
    private readonly List<DisplayMode> _modes = DisplayManager.GetModes();

    private GameProfile? _selected;
    private bool _loading;
    private bool _deleteArmed;
    private DisplayMode? _testOriginal;
    private DispatcherTimer? _testTimer;

    public GameProfilesWindow(GameLibrary? library)
    {
        _library = library;
        InitializeComponent();
        ProfileList.ItemsSource = _rows;

        FillLibraryBox();
        Rebuild(_service.Profiles.FirstOrDefault()?.Id);
        Select(_service.Profiles.FirstOrDefault()?.Id);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var settings = App.Settings;
        WindowEffects.Apply(this, settings.Blur, ThemeCatalog.FindVariation(settings.Variation).WindowRadius);
    }

    // ---------- Окно ----------

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Keyboard.FocusedElement is TextBox) return;
        Close();
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closed(object? sender, EventArgs e)
    {
        RevertTest(silent: true);
        _service.Save();
    }

    // ---------- Список ----------

    private void FillLibraryBox()
    {
        LibraryBox.Items.Clear();
        LibraryBox.Items.Add(new ComboBoxItem { Content = "＋ Добавить из библиотеки…", Tag = null });

        if (_library != null)
        {
            foreach (var game in _library.Games.OrderBy(g => g.Name))
            {
                if (_service.FindFor(game) != null) continue;
                LibraryBox.Items.Add(new ComboBoxItem { Content = game.Name, Tag = game });
            }
        }

        _loading = true;
        LibraryBox.SelectedIndex = 0;
        _loading = false;
    }

    private void Rebuild(string? selectId)
    {
        _rows.Clear();
        foreach (var profile in _service.Profiles)
        {
            _rows.Add(new OptionItem
            {
                Key = profile.Id,
                Title = profile.Name,
                Subtitle = profile.Summary,
                IsSelected = profile.Id == selectId
            });
        }
        ListHint.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Row_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) Select(id);
    }

    private void Select(string? id)
    {
        _selected = id == null ? null : _service.Profiles.FirstOrDefault(p => p.Id == id);
        foreach (var row in _rows) row.IsSelected = _selected != null && row.Key == _selected.Id;
        DisarmDelete();
        LoadEditor();
    }

    private void Commit()
    {
        _service.Save();
        if (_selected != null) Rebuild(_selected.Id);
    }

    private void AddProfile(GameProfile profile)
    {
        _service.Profiles.Add(profile);
        _service.Save();
        Rebuild(profile.Id);
        Select(profile.Id);
        FillLibraryBox();
    }

    private void LibraryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LibraryBox.SelectedItem is not ComboBoxItem { Tag: GameEntry game }) return;
        AddProfile(GameProfileService.FromLibraryGame(game));
    }

    private void AddExe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Программы (*.exe)|*.exe", Title = "Выбери игру" };
        if (dialog.ShowDialog(this) != true) return;
        AddProfile(GameProfileService.FromExe(dialog.FileName));
    }

    private void AddCs2_Click(object sender, RoutedEventArgs e)
    {
        var existing = _service.Profiles.FirstOrDefault(p => p.AppId == "730");
        if (existing != null)
        {
            Select(existing.Id);
            SetStatus("Профиль CS2 уже есть.");
            return;
        }
        AddProfile(GameProfileService.Cs2Template());
        SetStatus("Шаблон добавлен: перед запуском экран станет 4:3, а после игры вернётся.");
    }

    // ---------- Редактор ----------

    private void LoadEditor()
    {
        _loading = true;
        try
        {
            if (_selected == null)
            {
                EditorPanel.Visibility = Visibility.Collapsed;
                EmptyHint.Visibility = Visibility.Visible;
                return;
            }

            EditorPanel.Visibility = Visibility.Visible;
            EmptyHint.Visibility = Visibility.Collapsed;

            var profile = _selected;
            NameBox.Text = profile.Name;
            PathText.Text = profile.Path;
            ProcessBox.Text = profile.ProcessName;
            ArgsBox.Text = profile.Arguments;

            ChangeDisplayToggle.IsChecked = profile.ChangeDisplay;
            Only43Toggle.IsChecked = profile.Width * 3 == profile.Height * 4;
            PassToggle.IsChecked = profile.PassToGame;

            WidgetsToggle.IsChecked = profile.ControlWidgets;
            PerfToggle.IsChecked = profile.WidgetPerf;
            CrosshairToggle.IsChecked = profile.WidgetCrosshair;
            NetToggle.IsChecked = profile.WidgetNet;

            FillResolutions(profile.Width, profile.Height);
            FillRefresh(profile.Width, profile.Height, profile.RefreshRate);
            SelectScaling(profile.Scaling);

            DisplayPanel.IsEnabled = profile.ChangeDisplay;
            WidgetsPanel.IsEnabled = profile.ControlWidgets;
            RefreshState();
        }
        finally
        {
            _loading = false;
        }
    }

    private void FillResolutions(int width, int height)
    {
        ResolutionBox.Items.Clear();
        var only43 = Only43Toggle.IsChecked == true;

        var sizes = _modes.Count > 0
            ? _modes.Select(m => (m.Width, m.Height)).Distinct().ToList()
            : FallbackResolutions.ToList();

        if (!sizes.Contains((width, height))) sizes.Add((width, height));

        foreach (var size in sizes.OrderByDescending(s => s.Item1).ThenByDescending(s => s.Item2))
        {
            var mode = new DisplayMode(size.Item1, size.Item2, 0);
            var current = size.Item1 == width && size.Item2 == height;
            if (only43 && !mode.Is4x3 && !current) continue;

            var item = new ComboBoxItem { Content = $"{mode.Resolution}   ({mode.AspectText})", Tag = $"{size.Item1}x{size.Item2}" };
            ResolutionBox.Items.Add(item);
            if (current) ResolutionBox.SelectedItem = item;
        }
    }

    private void FillRefresh(int width, int height, int selected)
    {
        RefreshBox.Items.Clear();

        var auto = new ComboBoxItem { Content = "Авто", Tag = "0" };
        RefreshBox.Items.Add(auto);
        RefreshBox.SelectedItem = auto;

        foreach (var hz in _modes.Where(m => m.Width == width && m.Height == height).Select(m => m.Hz).Distinct().OrderByDescending(h => h))
        {
            var item = new ComboBoxItem { Content = $"{hz} Гц", Tag = hz.ToString() };
            RefreshBox.Items.Add(item);
            if (hz == selected) RefreshBox.SelectedItem = item;
        }
    }

    private void SelectScaling(DisplayScaling scaling)
    {
        foreach (var item in ScalingBox.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag?.ToString() != scaling.ToString()) continue;
            ScalingBox.SelectedItem = item;
            return;
        }
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.Name = NameBox.Text.Trim().Length == 0 ? "Игра" : NameBox.Text.Trim();
        _service.Save();
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_selected != null) Rebuild(_selected.Id);
    }

    private void ProcessBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.ProcessName = ProcessBox.Text.Trim();
        _service.Save();
    }

    private void ArgsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.Arguments = ArgsBox.Text.Trim();
        _service.Save();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        var dialog = new OpenFileDialog { Filter = "Программы (*.exe)|*.exe", Title = "Выбери игру" };
        if (dialog.ShowDialog(this) != true) return;

        _selected.Path = dialog.FileName;
        _selected.AppId = "";
        if (string.IsNullOrWhiteSpace(_selected.ProcessName))
            _selected.ProcessName = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);

        PathText.Text = _selected.Path;
        _loading = true;
        ProcessBox.Text = _selected.ProcessName;
        _loading = false;
        Commit();
    }

    private void ChangeDisplayToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.ChangeDisplay = ChangeDisplayToggle.IsChecked == true;
        DisplayPanel.IsEnabled = _selected.ChangeDisplay;
        Commit();
    }

    private void Only43Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        _loading = true;
        FillResolutions(_selected.Width, _selected.Height);
        _loading = false;
    }

    private void ResolutionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected == null || ResolutionBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;

        var parts = tag.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height)) return;

        _selected.Width = width;
        _selected.Height = height;

        // Частоту оставляем, если монитор поддерживает её в новом разрешении
        var supported = _modes.Any(m => m.Width == width && m.Height == height && m.Hz == _selected.RefreshRate);
        if (!supported) _selected.RefreshRate = 0;

        _loading = true;
        FillRefresh(width, height, _selected.RefreshRate);
        _loading = false;
        Commit();
    }

    private void RefreshBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected == null || RefreshBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (!int.TryParse(tag, out var hz)) return;

        _selected.RefreshRate = hz;
        Commit();
    }

    private void ScalingBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _selected == null || ScalingBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<DisplayScaling>(tag, out var scaling)) _selected.Scaling = scaling;
        _service.Save();
    }

    private void PassToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.PassToGame = PassToggle.IsChecked == true;
        _service.Save();
    }

    private void WidgetsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.ControlWidgets = WidgetsToggle.IsChecked == true;
        WidgetsPanel.IsEnabled = _selected.ControlWidgets;
        _service.Save();
    }

    private void WidgetOption_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected == null) return;
        _selected.WidgetPerf = PerfToggle.IsChecked == true;
        _selected.WidgetCrosshair = CrosshairToggle.IsChecked == true;
        _selected.WidgetNet = NetToggle.IsChecked == true;
        _service.Save();
    }

    // ---------- Действия ----------

    private void SetStatus(string text) => StatusText.Text = text;

    private void RefreshState()
    {
        if (_service.Active != null)
            SetStatus($"Сейчас идёт игра: {_service.Active.Name}. Экран вернётся, когда её закроешь.");
        else
            SetStatus("");
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        RevertTest(silent: true);
        _service.Save();

        var error = _service.Launch(_selected);
        if (error != null)
        {
            SetStatus(error);
            return;
        }

        SetStatus($"Запускаю {_selected.Name}. Когда закроешь игру, экран вернётся сам.");
    }

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        if (_testOriginal != null)
        {
            RevertTest(silent: false);
            return;
        }

        var original = DisplayManager.GetCurrent();
        var error = DisplayManager.Apply(new DisplayMode(_selected.Width, _selected.Height, _selected.RefreshRate), _selected.Scaling);
        if (error != null)
        {
            SetStatus(error);
            return;
        }

        _testOriginal = original;
        TestButton.Content = "Вернуть как было";
        SetStatus("Режим включён на пробу. Через 12 секунд экран вернётся сам.");

        _testTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _testTimer.Tick += (_, _) => RevertTest(silent: false);
        _testTimer.Start();
    }

    private void RevertTest(bool silent)
    {
        _testTimer?.Stop();
        _testTimer = null;

        if (_testOriginal is { } original)
        {
            _testOriginal = null;
            var error = DisplayManager.Apply(original);
            if (!silent) SetStatus(error ?? "Экран возвращён.");
        }
        TestButton.Content = "Проверить режим";
    }

    private void DisarmDelete()
    {
        _deleteArmed = false;
        DeleteButton.Content = "Удалить профиль";
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        if (!_deleteArmed)
        {
            _deleteArmed = true;
            DeleteButton.Content = "Нажми ещё раз";
            return;
        }

        _service.Profiles.Remove(_selected);
        _service.Save();
        DisarmDelete();

        var next = _service.Profiles.FirstOrDefault()?.Id;
        Rebuild(next);
        Select(next);
        FillLibraryBox();
    }
}
