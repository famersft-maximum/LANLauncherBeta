using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>
/// Big Picture: полноэкранный режим для геймпада. Окно плавно «вырастает» из лаунчера на весь монитор,
/// а при выходе так же плавно возвращается обратно.
/// </summary>
public partial class BigPictureWindow : Window
{
    private enum BpInput
    {
        Left, Right, Up, Down, Accept, Back, Favorite, PlayPause, Menu, TabPrev, TabNext, PrevTrack, NextTrack
    }

    private enum Zone { Tabs, Tiles }

    private const double TilePitch = 224; // ширина плитки 200 + отступы 12 + 12
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

    private readonly GameLibrary _library;
    private readonly Window _owner;
    private readonly Rect _target;
    private readonly GamepadPoller _pad = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<GameEntry, Button> _tiles = new();
    private readonly Button[] _menuButtons;

    private List<GameEntry> _visible = new();
    private GameEntry? _focusedGame;
    private Zone _zone = Zone.Tiles;
    private int _index;
    private int _menuIndex;
    private bool _favoritesTab;
    private bool _menuOpen;
    private bool _entering = true;
    private bool _exiting;
    private bool _launching;
    private bool _backdropFlip;
    private int _toastVersion;
    private int _heroVersion;
    private GameEntry? _watched;
    private Point _lastMouse;
    private DateTime _lastRealMouseMove = DateTime.MinValue;

    private Button? _pendingPower;
    private object? _pendingPowerContent;
    private DispatcherTimer? _pendingPowerTimer;

    private readonly TaskCompletionSource _ready = new();

    public BigPictureWindow(GameLibrary library, Window owner, Rect target)
    {
        _library = library;
        _owner = owner;
        _target = target;

        InitializeComponent();

        // Окно сразу создаётся на весь монитор (без анимации размера: она рывками перерисовывала всё содержимое).
        // Плавность обеспечивает тёмная завеса с логотипом, которая закрывает появление окна.
        ShowActivated = false;
        Left = target.Left;
        Top = target.Top;
        Width = target.Width;
        Height = target.Height;
        // Нельзя показывать окно с ShowActivated=false и WindowState=Maximized одновременно (WPF бросает исключение),
        // поэтому окно остаётся обычным, но по размеру равно монитору и лежит поверх всего.
        WindowState = WindowState.Normal;
        Topmost = true;

        _menuButtons = new[] { MenuReturn, MenuSleep, MenuRestart, MenuShutdown };
        MenuProfileText.Text = library.IsGuest ? "Гость" : library.ProfileName;
        ApplyBigPictureSettings();
        _pad.Pressed += OnPadPressed;
        _pad.ConnectionChanged += OnPadConnection;
        _clock.Tick += (_, _) => UpdateClock();

        // «Готово» — как только окно впервые отрисовано (не ждём простоя, он может не наступить под нагрузкой)
        ContentRendered += (_, _) => _ready.TrySetResult();
    }

    // ---------- Настройки Big Picture ----------

    /// <summary>Масштаб, тема расположения и подсказки кнопок — из отдельных настроек Big Picture.</summary>
    private void ApplyBigPictureSettings()
    {
        var settings = App.Settings;

        var scale = Math.Clamp(settings.BpScale, 0.7, 1.4);
        if (Math.Abs(scale - 1) > 0.001) Stage.LayoutTransform = new ScaleTransform(scale, scale);

        BuildHints();

        var layout = settings.BpLayout;
        var showPlayer = settings.BpShowPlayer && layout != "Minimal";
        BarPlayerHost.Visibility = showPlayer ? Visibility.Visible : Visibility.Collapsed;

        switch (layout)
        {
            case "Centered":
                HeroPanel.HorizontalAlignment = HorizontalAlignment.Center;
                HeroSource.TextAlignment = HeroTitle.TextAlignment = HeroMeta.TextAlignment = TextAlignment.Center;
                HeroActions.HorizontalAlignment = HorizontalAlignment.Center;
                HeroTitle.FontSize = 54;
                CounterText.Visibility = Visibility.Collapsed;
                break;
            case "Minimal":
                TabsPanel.HorizontalAlignment = HorizontalAlignment.Left;
                TabsPanel.Margin = new Thickness(36, 0, 0, 0);
                HeroTitle.FontSize = 46;
                break;
        }

        // Без плеера подсказки встают по центру нижней панели
        if (!showPlayer)
        {
            Grid.SetColumn(HintsPanel, 0);
            Grid.SetColumnSpan(HintsPanel, 2);
            HintsPanel.HorizontalAlignment = HorizontalAlignment.Center;
            HintsPanel.Margin = new Thickness(0);
        }
    }

    private void BuildHints()
    {
        HintsPanel.Children.Clear();
        if (!App.Settings.BpShowHints)
        {
            HintsPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var layout = App.Settings.BpPadLayout;
        var glyphs = layout switch
        {
            "PlayStation" => new[] { ("✕", "#FF6BA8F0"), ("○", "#FFE9696B"), ("□", "#FFE58BC4"), ("△", "#FF6FD28A") },
            "Nintendo" => new[] { ("A", "#FFDCDCDC"), ("B", "#FFDCDCDC"), ("X", "#FFDCDCDC"), ("Y", "#FFDCDCDC") },
            _ => new[] { ("A", "#FF6FD28A"), ("B", "#FFE9696B"), ("X", "#FF6BA8F0"), ("Y", "#FFF2C14E") }
        };
        var (left, right, menu) = layout switch
        {
            "PlayStation" => ("L1", "R1", "OPTIONS"),
            "Nintendo" => ("L", "R", "+"),
            _ => ("LB", "RB", "MENU")
        };

        AddFaceHint(glyphs[0], "Запуск");
        AddFaceHint(glyphs[1], "Назад");
        AddFaceHint(glyphs[2], "Избранное");
        AddFaceHint(glyphs[3], "Пауза");
        AddKeyHint(new[] { left, right }, "Вкладки");
        AddKeyHint(new[] { menu }, "Меню");
    }

    private StackPanel NewHint()
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 0) };
        HintsPanel.Children.Add(hint);
        return hint;
    }

    private void AddFaceHint((string Glyph, string Color) face, string label)
    {
        var hint = NewHint();
        hint.Children.Add(new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(face.Color)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = face.Glyph,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        AddHintLabel(hint, label);
    }

    private void AddKeyHint(string[] keys, string label)
    {
        var hint = NewHint();
        foreach (var key in keys)
        {
            var text = new TextBlock { Text = key, FontSize = 11, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextSoft");
            hint.Children.Add(new Border
            {
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(0, 0, 3, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                VerticalAlignment = VerticalAlignment.Center,
                Child = text
            });
        }
        AddHintLabel(hint, label);
    }

    private static void AddHintLabel(StackPanel hint, string label)
    {
        var text = new TextBlock { Text = label, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        hint.Children.Add(text);
    }

    // ---------- Появление и выход ----------

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateClock();
        _clock.Start();
        RebuildTiles();

        // Запасной сигнал, если ContentRendered по какой-то причине не пришёл
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ready.TrySetResult()));
    }

    /// <summary>Карусель построена, окно готово к показу.</summary>
    public Task WhenReadyAsync() => _ready.Task;

    /// <summary>
    /// Плавное появление: содержимое проявляется, лента игр и текст «выплывают» с боков,
    /// верхняя и нижняя панели чуть сдвигаются на место.
    /// </summary>
    public void BeginReveal()
    {
        var long900 = TimeSpan.FromMilliseconds(800);
        Stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(750)) { EasingFunction = EaseOut });
        RevealTiles.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(120, 0, long900) { EasingFunction = EaseOut });
        RevealHero.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-70, 0, long900) { EasingFunction = EaseOut });
        RevealTop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-26, 0, long900) { EasingFunction = EaseOut });
        RevealBar.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, long900) { EasingFunction = EaseOut });

        Activate();
        FinishReveal();
    }

    private async void FinishReveal()
    {
        await Task.Delay(800);
        _entering = false;
        _pad.Start();
        ApplyFocus();
    }

    private async void ExitBigPicture()
    {
        if (_exiting || _entering) return;
        _exiting = true;

        _pad.Stop();
        _clock.Stop();

        // Экран темнеет, под завесой возвращается лаунчер, Big Picture закрывается, завеса растворяется
        var veil = new TransitionWindow(_target);
        veil.Show();
        await veil.FadeInAsync(400);
        veil.Raise();

        _owner.Show();
        if (_owner.WindowState == WindowState.Minimized) _owner.WindowState = WindowState.Normal;
        Topmost = false;
        Close();

        await veil.PlayLogoAsync(withProgress: false);
        await veil.FadeOutAsync(550);
        veil.Close();
        _owner.Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        _pad.Stop();
        _clock.Stop();
        _pendingPowerTimer?.Stop();
        base.OnClosed(e);
    }

    /// <summary>Когда возвращаемся из игры — снова разворачиваемся поверх всего.</summary>
    private void Window_Activated(object? sender, EventArgs e)
    {
        if (_entering || _exiting) return;
        if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
        Left = _target.Left;
        Top = _target.Top;
        Width = _target.Width;
        Height = _target.Height;
        Topmost = true;
        _launching = false;
    }

    /// <summary>Вернуть Big Picture на экран (например, из игрового меню).</summary>
    public void Bring()
    {
        if (_entering || _exiting) return;
        WindowState = WindowState.Normal;
        Topmost = true;
        Activate();
    }

    private void UpdateClock() => ClockText.Text = DateTime.Now.ToString("HH:mm");

    // ---------- Вспомогательное ----------

    private static DoubleAnimation Anim(double? from, double to, int ms) => new()
    {
        From = from,
        To = to,
        Duration = TimeSpan.FromMilliseconds(ms),
        EasingFunction = EaseOut
    };

    private async void ShowToast(string text)
    {
        var version = ++_toastVersion;
        BpToastText.Text = text;
        BpToast.Visibility = Visibility.Visible;
        BpToast.BeginAnimation(OpacityProperty, Anim(0, 1, 200));

        await Task.Delay(2600);
        if (version != _toastVersion) return;

        var fade = Anim(null, 0, 240);
        fade.Completed += (_, _) =>
        {
            if (version == _toastVersion) BpToast.Visibility = Visibility.Collapsed;
        };
        BpToast.BeginAnimation(OpacityProperty, fade);
    }

    // ---------- Игры ----------

    private void RebuildTiles()
    {
        _visible = _library.Query(_favoritesTab);
        _tiles.Clear();
        TilesControl.ItemsSource = null;
        TilesControl.ItemsSource = _visible;
        _index = 0;
        _focusedGame = null;

        TilesShift.BeginAnimation(TranslateTransform.XProperty, null);
        TilesShift.X = ComputeOffset(0);

        if (_visible.Count == 0)
        {
            EmptyText.Text = _favoritesTab
                ? "В избранном пока ничего нет. Нажми X на любой игре."
                : "Библиотека пуста. Добавь игры в лаунчере.";
            EmptyText.Visibility = Visibility.Visible;
            HeroPanel.Visibility = Visibility.Collapsed;
            CounterText.Text = "";
            _zone = Zone.Tabs;
            SetBackdrop(null);
        }
        else
        {
            EmptyText.Visibility = Visibility.Collapsed;
            HeroPanel.Visibility = Visibility.Visible;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ApplyFocus));
    }

    private void Tile_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GameEntry game } button) _tiles[game] = button;
    }

    private void Tile_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GameEntry game } button &&
            _tiles.TryGetValue(game, out var current) && ReferenceEquals(current, button))
            _tiles.Remove(game);
    }

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: GameEntry game }) return;
        _index = Math.Max(0, _visible.IndexOf(game));
        _zone = Zone.Tiles;
        LaunchFocused();
    }

    /// <summary>Мышью карусель листается только колесом. Наведение ничего не выбирает, иначе плитки «убегали» бы под курсором.</summary>
    private void Tile_MouseEnter(object sender, MouseEventArgs e)
    {
    }

    private double ComputeOffset(int index)
    {
        const double side = 64;
        var viewport = TilesViewport.ActualWidth > 0 ? TilesViewport.ActualWidth : _target.Width;
        var total = _visible.Count * TilePitch;
        if (total + side * 2 <= viewport) return side;

        var offset = viewport / 2 - (index * TilePitch + TilePitch / 2);
        return Math.Clamp(offset, viewport - total - side, side);
    }

    private void CenterTiles(int index) =>
        TilesShift.BeginAnimation(TranslateTransform.XProperty, Anim(null, ComputeOffset(index), 380));

    private void UpdateHero(GameEntry game)
    {
        if (ReferenceEquals(_focusedGame, game)) return;

        var first = _focusedGame == null;
        _focusedGame = game;
        Watch(game);
        SetBackdrop(game.Cover);

        var version = ++_heroVersion;

        void Fill()
        {
            HeroSource.Text = game.Source == "Steam" ? "STEAM" : "ЛОКАЛЬНАЯ ИГРА";
            HeroTitle.Text = game.Name;
            RefreshHeroMeta();
        }

        void FadeIn()
        {
            HeroPanel.BeginAnimation(OpacityProperty, Anim(0, 1, 280));
            HeroShift.BeginAnimation(TranslateTransform.YProperty, Anim(12, 0, 280));
        }

        if (first)
        {
            Fill();
            FadeIn();
            return;
        }

        // Сначала старый текст плавно гаснет, потом появляется новый
        var fadeOut = Anim(null, 0, 110);
        fadeOut.Completed += (_, _) =>
        {
            if (version != _heroVersion) return;
            Fill();
            FadeIn();
        };
        HeroPanel.BeginAnimation(OpacityProperty, fadeOut);
    }

    /// <summary>Картинка игры может догрузиться уже после выбора — тогда обновляем фон.</summary>
    private void Watch(GameEntry game)
    {
        if (_watched != null) _watched.PropertyChanged -= OnWatchedChanged;
        _watched = game;
        game.PropertyChanged += OnWatchedChanged;
    }

    private void OnWatchedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameEntry.Cover) && ReferenceEquals(sender, _focusedGame))
            SetBackdrop(_focusedGame?.Cover);
    }

    private void RefreshHeroMeta()
    {
        if (_focusedGame == null) return;

        var parts = new List<string>
        {
            _focusedGame.PlaySeconds >= 60 ? "Наиграно " + _focusedGame.PlayTimeText : "Ещё не играл"
        };
        if (_focusedGame.Favorite) parts.Add("В избранном");

        HeroMeta.Text = string.Join("   ·   ", parts);
        HeroFavorite.Content = _focusedGame.Favorite ? "Убрать из избранного" : "В избранное";
    }

    /// <summary>Фон плавно перетекает в обложку выбранной игры и медленно «дышит» приближением.</summary>
    private void SetBackdrop(ImageSource? image)
    {
        var incoming = _backdropFlip ? BackdropB : BackdropA;
        var outgoing = _backdropFlip ? BackdropA : BackdropB;
        var zoom = _backdropFlip ? ZoomB : ZoomA;
        _backdropFlip = !_backdropFlip;

        incoming.Source = image;
        incoming.BeginAnimation(OpacityProperty, Anim(0, image != null ? 0.6 : 0, 700));
        outgoing.BeginAnimation(OpacityProperty, Anim(null, 0, 700));

        // Лёгкое статичное приближение: постоянная анимация масштаба полноэкранной картинки сильно грузит видеокарту
        zoom.ScaleX = 1.12;
        zoom.ScaleY = 1.12;
    }

    private void ApplyFocus()
    {
        if (_exiting) return;

        if (_menuOpen)
        {
            _menuButtons[_menuIndex].Focus();
            return;
        }

        if (_zone == Zone.Tabs || _visible.Count == 0)
        {
            (_favoritesTab ? TabFav : TabAll).Focus();
            return;
        }

        _index = Math.Clamp(_index, 0, _visible.Count - 1);
        var game = _visible[_index];
        UpdateHero(game);
        CounterText.Text = $"{_index + 1} / {_visible.Count}";
        CenterTiles(_index);

        if (_tiles.TryGetValue(game, out var button))
        {
            button.Focus();
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (_tiles.TryGetValue(game, out var late)) late.Focus();
            }));
        }
    }

    private void LaunchFocused()
    {
        if (_visible.Count == 0 || _launching || _exiting) return;
        _launching = true;

        var game = _visible[Math.Clamp(_index, 0, _visible.Count - 1)];
        var error = _library.Launch(game);
        if (error != null)
        {
            _launching = false;
            ShowToast(error);
            return;
        }

        ShowToast($"Запускаем {game.Name}…");
        HandOverToGame();
    }

    /// <summary>Big Picture уходит на задний план, чтобы окно игры не оказалось под ним.</summary>
    private async void HandOverToGame()
    {
        await Task.Delay(1100);
        if (_exiting) return;
        Topmost = false;
        WindowState = WindowState.Minimized;
    }

    private void ToggleFavorite()
    {
        if (_zone != Zone.Tiles || _visible.Count == 0) return;

        var game = _visible[Math.Clamp(_index, 0, _visible.Count - 1)];
        game.Favorite = !game.Favorite;
        _library.Save();
        ShowToast(game.Favorite ? "Добавлено в избранное" : "Убрано из избранного");

        if (_favoritesTab && !game.Favorite)
        {
            var keep = _index;
            RebuildTiles();
            _index = Math.Min(keep, Math.Max(0, _visible.Count - 1));
            _zone = _visible.Count == 0 ? Zone.Tabs : Zone.Tiles;
        }
        else
        {
            RefreshHeroMeta();
        }
    }

    private void SwitchTab(bool favorites)
    {
        if (_favoritesTab == favorites)
        {
            ApplyFocus();
            return;
        }
        _favoritesTab = favorites;
        TabAll.IsChecked = !favorites;
        TabFav.IsChecked = favorites;
        RebuildTiles();
    }

    private void TabAll_Click(object sender, RoutedEventArgs e) { _zone = Zone.Tabs; SwitchTab(false); }

    private void TabFav_Click(object sender, RoutedEventArgs e) { _zone = Zone.Tabs; SwitchTab(true); }

    private void HeroPlay_Click(object sender, RoutedEventArgs e) => LaunchFocused();

    private void HeroFavorite_Click(object sender, RoutedEventArgs e)
    {
        _zone = Zone.Tiles;
        ToggleFavorite();
    }

    // ---------- Ввод: клавиатура, мышь, геймпад ----------

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        BpInput? input = e.Key switch
        {
            Key.Left => BpInput.Left,
            Key.Right => BpInput.Right,
            Key.Up => BpInput.Up,
            Key.Down => BpInput.Down,
            Key.Enter or Key.Space => BpInput.Accept,
            Key.Back => BpInput.Back,
            Key.Escape => BpInput.Menu,
            Key.F => BpInput.Favorite,
            Key.M => BpInput.PlayPause,
            Key.PageUp => BpInput.TabPrev,
            Key.PageDown => BpInput.TabNext,
            _ => null
        };
        if (input == null) return;

        e.Handled = true;
        Handle(input.Value);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        Handle(e.Delta > 0 ? BpInput.Left : BpInput.Right);
        e.Handled = true;
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if ((position - _lastMouse).Length <= 2) return;

        _lastMouse = position;
        _lastRealMouseMove = DateTime.UtcNow;
        if (Cursor == Cursors.None) Cursor = null;
    }

    private void OnPadPressed(PadButton button)
    {
        if (!IsActive || _entering || _exiting) return; // пока играем, геймпад не управляет Big Picture
        // Back+Start открывают игровое меню — Big Picture в этот момент не реагирует
        if (GameOverlayService.Instance.IsOpen) return;
        if (button == PadButton.Start && _pad.IsDown(PadButton.Back)) return;
        if (button == PadButton.Back && _pad.IsDown(PadButton.Start)) return;

        // Nintendo-раскладка: подтверждение на правой кнопке, A/B и X/Y поменяны местами
        if (App.Settings.BpPadLayout == "Nintendo")
        {
            button = button switch
            {
                PadButton.A => PadButton.B,
                PadButton.B => PadButton.A,
                PadButton.X => PadButton.Y,
                PadButton.Y => PadButton.X,
                _ => button
            };
        }

        Cursor = Cursors.None;
        BpInput? input = button switch
        {
            PadButton.Left => BpInput.Left,
            PadButton.Right => BpInput.Right,
            PadButton.Up => BpInput.Up,
            PadButton.Down => BpInput.Down,
            PadButton.A => BpInput.Accept,
            PadButton.B => BpInput.Back,
            PadButton.X => BpInput.Favorite,
            PadButton.Y => BpInput.PlayPause,
            PadButton.Start or PadButton.Back => BpInput.Menu,
            PadButton.LB => BpInput.TabPrev,
            PadButton.RB => BpInput.TabNext,
            PadButton.LT => BpInput.PrevTrack,
            PadButton.RT => BpInput.NextTrack,
            _ => null
        };
        if (input != null) Handle(input.Value);
    }

    private void OnPadConnection(bool connected)
    {
        PadDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, connected ? "Accent" : "TextMuted");
        PadText.Text = connected ? "Геймпад подключён" : "Клавиатура и мышь";
        if (!_entering && !_exiting) ShowToast(connected ? "Геймпад подключён" : "Геймпад отключён");
    }

    private void Handle(BpInput input)
    {
        if (_exiting || _entering) return;

        if (_menuOpen)
        {
            HandleMenu(input);
            return;
        }

        switch (input)
        {
            case BpInput.Left:
                MoveHorizontal(-1);
                break;
            case BpInput.Right:
                MoveHorizontal(1);
                break;
            case BpInput.Up:
                if (_zone == Zone.Tiles)
                {
                    _zone = Zone.Tabs;
                    ApplyFocus();
                }
                break;
            case BpInput.Down:
                if (_zone == Zone.Tabs && _visible.Count > 0)
                {
                    _zone = Zone.Tiles;
                    ApplyFocus();
                }
                break;
            case BpInput.Accept:
                if (_zone == Zone.Tabs)
                {
                    if (_visible.Count > 0)
                    {
                        _zone = Zone.Tiles;
                        ApplyFocus();
                    }
                }
                else
                {
                    LaunchFocused();
                }
                break;
            case BpInput.Back:
                ExitBigPicture();
                break;
            case BpInput.Favorite:
                ToggleFavorite();
                break;
            case BpInput.PlayPause:
                _ = NowPlayingService.Instance.TogglePlayPauseAsync();
                break;
            case BpInput.Menu:
                OpenMenu();
                break;
            case BpInput.TabPrev:
                SwitchTab(false);
                break;
            case BpInput.TabNext:
                SwitchTab(true);
                break;
            case BpInput.PrevTrack:
                _ = NowPlayingService.Instance.PreviousAsync();
                break;
            case BpInput.NextTrack:
                _ = NowPlayingService.Instance.NextAsync();
                break;
        }
    }

    private void MoveHorizontal(int direction)
    {
        if (_zone == Zone.Tabs)
        {
            SwitchTab(direction > 0);
            return;
        }
        if (_visible.Count == 0) return;

        var next = Math.Clamp(_index + direction, 0, _visible.Count - 1);
        if (next == _index) return;
        _index = next;
        ApplyFocus();
    }

    // ---------- Меню ----------

    private void OpenMenu()
    {
        if (_menuOpen) return;
        _menuOpen = true;
        _menuIndex = 0;

        MenuOverlay.Visibility = Visibility.Visible;
        MenuOverlay.BeginAnimation(OpacityProperty, Anim(0, 1, 220));
        MenuShift.BeginAnimation(TranslateTransform.XProperty, Anim(-440, 0, 300));
        ApplyFocus();
    }

    private void CloseMenu()
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        ResetPendingPower();

        var fade = Anim(null, 0, 200);
        fade.Completed += (_, _) =>
        {
            if (!_menuOpen) MenuOverlay.Visibility = Visibility.Collapsed;
        };
        MenuOverlay.BeginAnimation(OpacityProperty, fade);
        MenuShift.BeginAnimation(TranslateTransform.XProperty, Anim(null, -440, 220));
        ApplyFocus();
    }

    private void HandleMenu(BpInput input)
    {
        switch (input)
        {
            case BpInput.Up:
                _menuIndex = Math.Max(0, _menuIndex - 1);
                ApplyFocus();
                break;
            case BpInput.Down:
                _menuIndex = Math.Min(_menuButtons.Length - 1, _menuIndex + 1);
                ApplyFocus();
                break;
            case BpInput.Accept:
                ActivateMenu(_menuIndex);
                break;
            case BpInput.Back:
            case BpInput.Menu:
                CloseMenu();
                break;
        }
    }

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        var index = Array.IndexOf(_menuButtons, sender as Button);
        if (index < 0) return;
        _menuIndex = index;
        ActivateMenu(index);
    }

    private void MenuBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseMenu();

    private void ActivateMenu(int index)
    {
        switch (index)
        {
            case 0:
                CloseMenu();
                ExitBigPicture();
                break;
            case 1:
                ConfirmPower(MenuSleep, () => RunSystem("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0"));
                break;
            case 2:
                ConfirmPower(MenuRestart, () => RunSystem("shutdown", "/r /t 0"));
                break;
            case 3:
                ConfirmPower(MenuShutdown, () => RunSystem("shutdown", "/s /t 0"));
                break;
        }
    }

    /// <summary>Опасные действия требуют повторного нажатия — удобно и безопасно для геймпада.</summary>
    private void ConfirmPower(Button button, Action action)
    {
        if (ReferenceEquals(_pendingPower, button))
        {
            ResetPendingPower();
            action();
            return;
        }

        ResetPendingPower();
        _pendingPower = button;
        _pendingPowerContent = button.Content;
        button.Content = "Нажми ещё раз для подтверждения";

        _pendingPowerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _pendingPowerTimer.Tick += (_, _) => ResetPendingPower();
        _pendingPowerTimer.Start();
    }

    private void ResetPendingPower()
    {
        _pendingPowerTimer?.Stop();
        _pendingPowerTimer = null;
        if (_pendingPower != null) _pendingPower.Content = _pendingPowerContent;
        _pendingPower = null;
        _pendingPowerContent = null;
    }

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
}
