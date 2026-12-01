using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace LANLauncher;

public partial class MainWindow : Window
{
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly LauncherSettings _settings = App.Settings;
    private readonly GameLibrary _library;

    /// <summary>Библиотека игр текущего профиля.</summary>
    public GameLibrary CurrentLibrary => _library;
    private readonly ObservableCollection<OptionItem> _schemeOptions = new();
    private readonly ObservableCollection<OptionItem> _variationOptions = new();
    private readonly ObservableCollection<MixerSessionItem> _mixerItems = new();

    private FrameworkElement? _currentPage;
    private BigPictureWindow? _bigPicture;
    private MMDevice? _mixerDevice;
    private bool _favoritesOnly;
    private bool _loadingSettings = true;
    private bool _importing;
    private int _toastVersion;

    public MainWindow(string profileName)
    {
        InitializeComponent();
        Opacity = 0;
        HomePage.Opacity = 0;

        _library = new GameLibrary(profileName);
        ProfileNameText.Text = _library.IsGuest ? "Гость" : profileName;
        WelcomeText.Text = _library.IsGuest ? "Добро пожаловать" : $"Привет, {profileName}";

        // Цветовые схемы и вариации
        foreach (var scheme in ThemeCatalog.Schemes)
        {
            _schemeOptions.Add(new OptionItem { Key = scheme.Key, Title = scheme.Title, Swatch = new SolidColorBrush(scheme.Accent) });
        }
        foreach (var variation in ThemeCatalog.Variations)
        {
            _variationOptions.Add(new OptionItem { Key = variation.Key, Title = variation.Title, Subtitle = variation.Description });
        }
        SchemeList.ItemsSource = _schemeOptions;
        VariationList.ItemsSource = _variationOptions;
        MixerList.ItemsSource = _mixerItems;

        BlurToggle.IsChecked = _settings.Blur;
        NowPlayingToggle.IsChecked = _settings.ShowNowPlaying;
        SelectByTag(WallpaperBox, _settings.Wallpaper, "Aurora");
        GarlandToggle.IsChecked = _settings.Garland;
        GarlandLights.Enabled = _settings.Garland;
        SelectByTag(FontBox, _settings.Font, "Segoe UI Variable Text");
        SelectByTag(ScaleBox, _settings.Scale.ToString(), "100");

        ApplyWallpaper(_settings.Wallpaper);
        ApplyScale();
        ApplyNowPlayingVisibility();
        ApplyTheme();

        InitWidgetsPage();
        InitHome();

        _loadingSettings = false;
        RefreshGames();

        GameProfileService.Instance.Notice += OnProfileNotice;
    }

    private void OnProfileNotice(string text) => Dispatcher.BeginInvoke(new Action(() => ShowToast(text)));

    private void OpenGameProfiles_Click(object sender, RoutedEventArgs e)
    {
        var window = new GameProfilesWindow(_library) { Owner = this };
        window.ShowDialog();
    }

    private static void SelectByTag(ComboBox box, string tag, string fallback)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag?.ToString() == tag)
                   ?? box.Items.OfType<ComboBoxItem>().First(i => i.Tag?.ToString() == fallback);
        box.SelectedItem = item;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowEffects.InstallMaximizeHook(this);
        UpdateWindowShape();
    }

    protected override void OnClosed(EventArgs e)
    {
        GameProfileService.Instance.Notice -= OnProfileNotice;
        DetachWallpaperLoop();
        _mixerDevice?.Dispose();
        _mixerDevice = null;
        base.OnClosed(e);
    }

    // ---------- Оформление ----------

    private void ApplyTheme()
    {
        App.ApplyTheme();

        var scheme = ThemeCatalog.FindScheme(_settings.Scheme);
        var variation = ThemeCatalog.FindVariation(_settings.Variation);
        foreach (var option in _schemeOptions) option.IsSelected = option.Key == scheme.Key;
        foreach (var option in _variationOptions) option.IsSelected = option.Key == variation.Key;
        SchemeNameText.Text = scheme.Title;

        UpdateWindowShape();
        BuildWallpaper();
    }

    /// <summary>Скругление, обрезка и размытие зависят от вариации и от того, развёрнуто ли окно.</summary>
    private void UpdateWindowShape()
    {
        var variation = ThemeCatalog.FindVariation(_settings.Variation);
        var radius = WindowState == WindowState.Maximized ? 0 : variation.WindowRadius;

        Application.Current.Resources["WindowRadius"] = new CornerRadius(radius);
        Application.Current.Resources["WindowInnerRadius"] = new CornerRadius(Math.Max(0, radius - 1));

        if (ActualWidth > 4 && ActualHeight > 4)
        {
            var inner = Math.Max(0, radius - 1);
            ClipHost.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth - 2, ActualHeight - 2), inner, inner);
        }
        WindowEffects.Apply(this, _settings.Blur, radius);
    }

    private void ApplyScale()
    {
        var scale = Math.Clamp(_settings.Scale, 70, 110) / 100.0;
        UiScale.ScaleX = scale;
        UiScale.ScaleY = scale;
    }

    private void ApplyNowPlayingVisibility()
    {
        var visibility = _settings.ShowNowPlaying ? Visibility.Visible : Visibility.Collapsed;
        MiniPlayer.Visibility = visibility;
        HomePlayerCard.Visibility = visibility;
    }

    private void SchemeOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OptionItem option })
        {
            _settings.Scheme = option.Key;
            ApplyTheme();
            _settings.Save();
        }
    }

    private void VariationOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OptionItem option })
        {
            _settings.Variation = option.Key;
            ApplyTheme();
            _settings.Save();
        }
    }

    private void BlurToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.Blur = BlurToggle.IsChecked == true;
        ApplyTheme();
        _settings.Save();
    }

    private void NowPlayingToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowNowPlaying = NowPlayingToggle.IsChecked == true;
        ApplyNowPlayingVisibility();
        _settings.Save();
    }

    private void GarlandToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        _settings.Garland = GarlandToggle.IsChecked == true;
        GarlandLights.Enabled = _settings.Garland;
        _settings.Save();
    }

    private void WallpaperBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || WallpaperBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _settings.Wallpaper = tag;
        ApplyWallpaper(tag);
        ApplyTheme();
        _settings.Save();
    }

    private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || FontBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _settings.Font = tag;
        App.ApplyFont();
        _settings.Save();
    }

    private void ScaleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || ScaleBox.SelectedItem is not ComboBoxItem { Tag: string tag } || !int.TryParse(tag, out var scale)) return;
        _settings.Scale = scale;
        ApplyScale();
        _settings.Save();
    }

    // ---------- Анимации ----------

    private static DoubleAnimation Anim(double? from, double to, int ms) => new()
    {
        From = from,
        To = to,
        Duration = TimeSpan.FromMilliseconds(ms),
        EasingFunction = EaseOut
    };

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        BeginAnimation(OpacityProperty, Anim(0, 1, 420));
        ShowPage(HomePage);
        UpdateWindowShape();
    }

    private void ShowPage(FrameworkElement page)
    {
        if (ReferenceEquals(page, _currentPage)) return;

        var previous = _currentPage;
        _currentPage = page;

        if (previous != null)
        {
            previous.IsHitTestVisible = false;
            var fade = Anim(null, 0, 160);
            fade.Completed += (_, _) =>
            {
                if (!ReferenceEquals(previous, _currentPage)) previous.Visibility = Visibility.Collapsed;
            };
            previous.BeginAnimation(OpacityProperty, fade);
        }

        page.Visibility = Visibility.Visible;
        page.IsHitTestVisible = true;
        page.BeginAnimation(OpacityProperty, Anim(0, 1, 360));
        ((TranslateTransform)page.RenderTransform).BeginAnimation(TranslateTransform.YProperty, Anim(16, 0, 360));
    }

    private void SetNav(RadioButton active)
    {
        foreach (var nav in new[] { NavHome, NavLibrary, NavFavorites, NavWidgets, NavGaming, NavOptimize, NavTools, NavBigPicture, NavSettings })
            nav.IsChecked = ReferenceEquals(nav, active);
    }

    private async void ShowToast(string text)
    {
        var version = ++_toastVersion;
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, Anim(0, 1, 220));
        ((TranslateTransform)Toast.RenderTransform).BeginAnimation(TranslateTransform.YProperty, Anim(12, 0, 220));

        await Task.Delay(4500);
        if (version != _toastVersion) return;

        var fade = Anim(null, 0, 200);
        fade.Completed += (_, _) =>
        {
            if (version == _toastVersion) Toast.Visibility = Visibility.Collapsed;
        };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    // ---------- Навигация ----------

    private void NavHome_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavHome);
        RefreshHome();
        ShowPage(HomePage);
    }

    private void NavLibrary_Click(object sender, RoutedEventArgs e)
    {
        _favoritesOnly = false;
        SetNav(NavLibrary);
        RefreshGames();
        ShowPage(LibraryPage);
    }

    private void NavFavorites_Click(object sender, RoutedEventArgs e)
    {
        _favoritesOnly = true;
        SetNav(NavFavorites);
        RefreshGames();
        ShowPage(LibraryPage);
    }

    private void NavWidgets_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavWidgets);
        ShowPage(WidgetsPage);
        PerfAdminNote.Visibility = PerfMonitor.IsElevated ? Visibility.Collapsed : Visibility.Visible;
    }

    private void NavGaming_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavGaming);
        ShowPage(GamingHost);
    }

    private void NavOptimize_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavOptimize);
        ShowPage(OptimizeHost);
    }

    private void NavBigPicture_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavBigPicture);
        ShowPage(BigPictureHost);
    }

    private void NavTools_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavTools);
        ShowPage(ToolsPage);
        RefreshMixer();
    }

    private void NavSettings_Click(object sender, RoutedEventArgs e)
    {
        SetNav(NavSettings);
        ShowPage(SettingsPage);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11) { OpenBigPicture(); e.Handled = true; }
    }

    // ---------- Окно ----------

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateWindowShape();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        MaximizeIcon.Data = WindowState == WindowState.Maximized
            ? Geometry.Parse("M2,0 H10 V8 M0,2 H8 V10 H0 Z")
            : Geometry.Parse("M0,0 H10 V10 H0 Z");
        UpdateWindowShape();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { Maximize_Click(sender, e); return; }
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private bool _closing;

    /// <summary>Закрытие: окно затемняется, в центре появляется иконка, через 2 секунды лаунчер закрывается.</summary>
    private async void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        _closing = true;

        ClosingOverlay.Visibility = Visibility.Visible;
        ClosingOverlay.BeginAnimation(OpacityProperty, Anim(0, 1, 260));
        var grow = Anim(0.85, 1, 900);
        ClosingLogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        ClosingLogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        await Task.Delay(2000);

        var fade = Anim(null, 0, 160);
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Открывает библиотеку из игрового меню (Guide + X).</summary>
    public void ShowFromOverlay()
    {
        if (_bigPicture != null)
        {
            _bigPicture.Bring();
            return;
        }

        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        NavLibrary_Click(this, new RoutedEventArgs());
    }

    // ---------- Big Picture ----------

    private void BigPicture_Click(object sender, RoutedEventArgs e) => OpenBigPicture();

    public void BigPictureFromSettings() => OpenBigPicture();

    private bool _transitioning;

    /// <summary>
    /// Плавный вход в Big Picture: экран темнеет и лаунчер скрывается, появляется логотип,
    /// затем Big Picture открывается и завеса растворяется.
    /// </summary>
    private async void OpenBigPicture()
    {
        if (_bigPicture != null || _transitioning) return;
        _transitioning = true;

        TransitionWindow? veil = null;
        BigPictureWindow? window = null;
        try
        {
            var target = WindowEffects.GetMonitorBounds(this);

            veil = new TransitionWindow(target);
            veil.Show();
            await veil.FadeInAsync(320);

            window = new BigPictureWindow(_library, this, target);
            _bigPicture = window;
            var created = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_bigPicture, created)) _bigPicture = null;
            };
            window.Show();       // строится за завесой, пользователь этого не видит
            veil.Raise();
            Hide();

            // Не ждём бесконечно: если окно не сообщило о готовности, показываем его через 3 секунды
            var logo = veil.PlayLogoAsync();
            await Task.WhenAny(window.WhenReadyAsync(), Task.Delay(3000));
            await logo;

            window.BeginReveal();
            await veil.FadeOutAsync(500);
        }
        catch (Exception ex)
        {
            // Если что-то пошло не так, лаунчер не должен остаться скрытым или тёмным
            Log.Error("Big Picture", ex);
            try { window?.Close(); } catch { /* уже закрыто */ }
            _bigPicture = null;

            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            ShowToast("Не удалось открыть Big Picture. Подробности: " + Log.FilePath);
        }
        finally
        {
            try { veil?.Close(); } catch { /* уже закрыто */ }
            _transitioning = false;
        }
    }

    // ---------- Библиотека ----------

    private void RefreshGames()
    {
        if (GamesList == null || _library == null) return;

        var selected = GamesList.SelectedItem as GameEntry;
        var visible = _library.Query(_favoritesOnly, SearchBox?.Text);
        GamesList.ItemsSource = visible;
        if (selected != null && visible.Contains(selected)) GamesList.SelectedItem = selected;

        GameCountLabel.Text = $"{visible.Count} шт.";
        FavoritesFilterButton.Content = _favoritesOnly ? "Все игры" : "Избранное";
        LibraryTitle.Text = _favoritesOnly ? "Избранное" : "Библиотека";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshGames();

    private void FavoritesFilter_Click(object sender, RoutedEventArgs e)
    {
        _favoritesOnly = !_favoritesOnly;
        SetNav(_favoritesOnly ? NavFavorites : NavLibrary);
        RefreshGames();
    }

    private void SaveLibrary()
    {
        var error = _library.Save();
        if (error != null) ShowToast("Не удалось сохранить библиотеку: " + error);
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Программы (*.exe)|*.exe|Все файлы (*.*)|*.*", Title = "Выбери игру" };
        if (dialog.ShowDialog(this) != true) return;

        _library.Games.Add(new GameEntry
        {
            Name = System.IO.Path.GetFileNameWithoutExtension(dialog.FileName),
            Path = dialog.FileName,
            Source = "Local"
        });
        SaveLibrary();
        RefreshGames();
        ShowToast("Игра добавлена в библиотеку");
    }

    private async void ImportSteam_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;
        _importing = true;
        ImportSteamButton.IsEnabled = false;
        ImportSteamButton.Content = "Сканирую…";

        try
        {
            var (found, count) = await Task.Run(GameLibrary.ScanSteamLibraries);
            var added = 0;
            foreach (var game in found)
            {
                if (_library.Games.Any(g => g.Path.Equals(game.Path, StringComparison.OrdinalIgnoreCase))) continue;
                _library.Games.Add(game);
                added++;
            }
            SaveLibrary();
            RefreshGames();

            ShowToast(count == 0
                ? "Steam-игры не найдены. Проверь, что Steam установлен."
                : $"Steam: найдено {count}, добавлено {added}");
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось просканировать Steam: " + ex.Message);
        }
        finally
        {
            _importing = false;
            ImportSteamButton.IsEnabled = true;
            ImportSteamButton.Content = "Импорт Steam";
        }
    }

    private void LaunchSelected()
    {
        if (GamesList.SelectedItem is not GameEntry game)
        {
            ShowToast("Сначала выбери игру");
            return;
        }
        LaunchEntry(game);
    }

    private void LaunchGame_Click(object sender, RoutedEventArgs e) => LaunchSelected();

    private void GamesList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (GamesList.SelectedItem != null && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(GamesList, source) != null)
            LaunchSelected();
    }

    private void Favorite_Click(object sender, RoutedEventArgs e)
    {
        if (GamesList.SelectedItem is not GameEntry game) { ShowToast("Сначала выбери игру"); return; }
        game.Favorite = !game.Favorite;
        SaveLibrary();
        RefreshGames();
    }

    private void RemoveGame_Click(object sender, RoutedEventArgs e)
    {
        if (GamesList.SelectedItem is not GameEntry game) { ShowToast("Сначала выбери игру"); return; }

        var answer = MessageBox.Show(this, $"Убрать «{game.Name}» из библиотеки?\nСама игра не удаляется с компьютера.",
            "LANLauncher", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _library.Games.Remove(game);
        SaveLibrary();
        RefreshGames();
    }

    // ---------- Питание ПК ----------

    private void RunSystem(string file, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true, CreateNoWindow = true });
        }
        catch (Exception ex)
        {
            ShowToast("Не удалось выполнить действие: " + ex.Message);
        }
    }

    private bool Confirm(string text) =>
        MessageBox.Show(this, text, "LANLauncher", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private void SleepPc_Click(object sender, RoutedEventArgs e)
    {
        if (Confirm("Перевести компьютер в спящий режим?"))
            RunSystem("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0");
    }

    private void RestartPc_Click(object sender, RoutedEventArgs e)
    {
        if (Confirm("Перезагрузить компьютер?")) RunSystem("shutdown", "/r /t 0");
    }

    private void ShutdownPc_Click(object sender, RoutedEventArgs e)
    {
        if (Confirm("Выключить компьютер?")) RunSystem("shutdown", "/s /t 0");
    }

    // ---------- Микшер громкости ----------

    private void RefreshMixer_Click(object sender, RoutedEventArgs e) => RefreshMixer();

    private void RefreshMixer()
    {
        _mixerItems.Clear();
        try
        {
            _mixerDevice?.Dispose();
            using var enumerator = new MMDeviceEnumerator();
            _mixerDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            var sessions = _mixerDevice.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (session.State != AudioSessionState.AudioSessionStateActive) continue;

                var name = "Системные звуки";
                try
                {
                    var pid = (int)session.GetProcessID;
                    if (pid > 0) name = Process.GetProcessById(pid).ProcessName;
                    else if (!string.IsNullOrWhiteSpace(session.DisplayName)) name = session.DisplayName;
                }
                catch
                {
                    // процесс уже завершён
                }
                _mixerItems.Add(new MixerSessionItem(session, name));
            }

            MixerStatusText.Text = _mixerItems.Count == 0
                ? "Сейчас нет приложений, которые воспроизводят звук."
                : "Двигай ползунки, чтобы менять громкость приложений.";
        }
        catch (Exception ex)
        {
            MixerStatusText.Text = "Не удалось получить аудиосессии: " + ex.Message;
        }
    }

    // ---------- Аккаунт ----------

    private void Logout_Click(object sender, RoutedEventArgs e) => ((App)Application.Current).SwitchProfile(this);
}

/// <summary>Одно приложение в микшере громкости.</summary>
public sealed class MixerSessionItem : INotifyPropertyChanged
{
    private readonly AudioSessionControl _session;
    private double _volume;

    public MixerSessionItem(AudioSessionControl session, string name)
    {
        _session = session;
        Name = name;
        try { _volume = Math.Round(session.SimpleAudioVolume.Volume * 100); }
        catch { _volume = 0; }
    }

    public string Name { get; }

    public string VolumeText => $"{(int)Math.Round(_volume)}%";

    public double Volume
    {
        get => _volume;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (Math.Abs(_volume - value) < 0.01) return;
            _volume = value;
            try { _session.SimpleAudioVolume.Volume = (float)(value / 100.0); }
            catch { /* сессия закрыта */ }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Volume)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VolumeText)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
