using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>
/// Игровое меню поверх игры (Back + Start): вернуться в игру, сведения об игре, библиотека, виджеты, выход из игры.
/// Окно не забирает фокус у игры, управляется геймпадом (и мышью). В «настоящем» полноэкранном режиме DirectX
/// Windows прячет любые чужие окна, поэтому игре лучше стоять в режиме «окно без рамки».
/// </summary>
public partial class GameOverlayWindow : Window
{
    private enum Page { Main, Widgets }

    private sealed class Item
    {
        public required Func<string> Title { get; init; }
        public Func<string>? Value { get; init; }
        public required Action Activate { get; init; }
        public bool Danger { get; init; }
        public Border Row { get; set; } = null!;
        public TextBlock TitleText { get; set; } = null!;
        public TextBlock ValueText { get; set; } = null!;
    }

    private static readonly (WidgetKind Kind, string Title)[] WidgetList =
    {
        (WidgetKind.Perf, "Производительность"),
        (WidgetKind.Net, "Сеть (пинг)"),
        (WidgetKind.Session, "Игровая сессия"),
        (WidgetKind.Crosshair, "Прицел"),
        (WidgetKind.Player, "Плеер")
    };

    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly List<Item> _items = new();
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(1) };
    private Page _page = Page.Main;
    private int _index;
    private bool _details;
    private bool _confirmExit;
    private int _version;

    public bool IsOpen { get; private set; }

    public GameOverlayWindow()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => RefreshInfo();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: false); // не забираем фокус у игры
    }

    // ---------- Открыть и закрыть ----------

    public void Open()
    {
        if (IsOpen) return;
        IsOpen = true;
        _version++;

        _page = Page.Main;
        _index = 0;
        _details = false;
        _confirmExit = false;
        StatusText.Text = "";
        ExtraText.Visibility = Visibility.Collapsed;

        // Размер экрана может отличаться от прошлого раза (игра сменила разрешение)
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        BuildMenu();
        RefreshInfo();

        Show();
        OverlayNative.KeepOnTop(this);

        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)) { EasingFunction = EaseOut });
        PanelShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-470, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut });
        _refresh.Start();
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _refresh.Stop();
        var version = ++_version;

        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) =>
        {
            if (version == _version && !IsOpen) Hide();
        };
        Root.BeginAnimation(OpacityProperty, fade);
        PanelShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-470, TimeSpan.FromMilliseconds(180)));
    }

    private void Backdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => Dismiss();

    // ---------- Ввод ----------

    public void HandleInput(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up:
                Move(-1);
                break;
            case PadButton.Down:
                Move(1);
                break;
            case PadButton.A:
                _items[_index].Activate();
                UpdateTexts();
                break;
            case PadButton.B:
                if (_page == Page.Widgets) GoTo(Page.Main);
                else Dismiss();
                break;
            case PadButton.Guide:
                Dismiss();
                break;
        }
    }

    private void Move(int direction)
    {
        if (_items.Count == 0) return;
        _index = Math.Clamp(_index + direction, 0, _items.Count - 1);
        _confirmExit = false;
        Highlight();
        UpdateTexts();
    }

    // ---------- Меню ----------

    private void GoTo(Page page)
    {
        _page = page;
        _index = 0;
        BuildMenu();
    }

    private void BuildMenu()
    {
        MenuHost.Children.Clear();
        _items.Clear();

        if (_page == Page.Main)
        {
            PageTitle.Text = "МЕНЮ";
            Add(() => "Вернуться в игру", null, Dismiss);
            Add(() => "Сведения об игре", () => _details ? "▾" : "▸", ToggleDetails);
            Add(() => "Библиотека", null, () =>
            {
                Dismiss();
                GameOverlayService.BringLauncher();
            });
            Add(() => "Виджеты", () => "›", () => GoTo(Page.Widgets));
            Add(() => _confirmExit ? "Нажми ещё раз: выйти из игры" : "Выйти из игры", null, ExitGame, danger: true);
        }
        else
        {
            PageTitle.Text = "ВИДЖЕТЫ";
            foreach (var (kind, title) in WidgetList)
            {
                var widget = kind;
                Add(() => title, () => WidgetManager.Instance.IsEnabled(widget) ? "Вкл" : "Выкл", () => ToggleWidget(widget));
            }
            Add(() => "Назад", null, () => GoTo(Page.Main));
        }

        _index = Math.Clamp(_index, 0, _items.Count - 1);
        Highlight();
    }

    private Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private void Add(Func<string> title, Func<string>? value, Action activate, bool danger = false)
    {
        var item = new Item { Title = title, Value = value, Activate = activate, Danger = danger };

        item.TitleText = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        item.ValueText = new TextBlock
        {
            FontSize = 15,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Foreground = Res("TextMuted", Brushes.Gray)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(item.ValueText, 1);
        grid.Children.Add(item.TitleText);
        grid.Children.Add(item.ValueText);

        item.Row = new Border
        {
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(22, 15, 22, 15),
            Margin = new Thickness(0, 0, 0, 10),
            BorderThickness = new Thickness(2),
            Cursor = Cursors.Hand,
            Child = grid
        };
        item.Row.MouseLeftButtonUp += (_, _) =>
        {
            _index = _items.IndexOf(item);
            Highlight();
            item.Activate();
            if (IsOpen) UpdateTexts();
        };

        _items.Add(item);
        MenuHost.Children.Add(item.Row);
        UpdateItemTexts(item);
    }

    private void UpdateItemTexts(Item item)
    {
        item.TitleText.Text = item.Title();
        item.ValueText.Text = item.Value?.Invoke() ?? "";
    }

    private void UpdateTexts()
    {
        foreach (var item in _items) UpdateItemTexts(item);
    }

    private void Highlight()
    {
        var accent = Res("Accent", Brushes.Orange);
        var tint = Res("AccentTint", new SolidColorBrush(Color.FromArgb(40, 255, 122, 24)));
        var idle = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
        var danger = new SolidColorBrush(Color.FromArgb(0x3A, 0xEB, 0x6D, 0x73));

        for (var i = 0; i < _items.Count; i++)
        {
            var selected = i == _index;
            var item = _items[i];
            item.Row.BorderBrush = selected ? (item.Danger ? new SolidColorBrush(Color.FromRgb(0xEB, 0x6D, 0x73)) : accent) : Brushes.Transparent;
            item.Row.Background = selected ? (item.Danger ? danger : tint) : idle;
        }
    }

    // ---------- Действия ----------

    private void ToggleDetails()
    {
        _details = !_details;
        ExtraText.Visibility = _details ? Visibility.Visible : Visibility.Collapsed;
        RefreshInfo();
    }

    private void ToggleWidget(WidgetKind kind)
    {
        WidgetManager.Instance.SetEnabled(kind, !WidgetManager.Instance.IsEnabled(kind));
    }

    private async void ExitGame()
    {
        var game = PlayTracker.Instance.Current;
        var profile = GameProfileService.Instance.Active;
        if (game == null && profile == null)
        {
            StatusText.Text = "Сейчас ни одна игра из лаунчера не запущена.";
            return;
        }

        if (!_confirmExit)
        {
            _confirmExit = true;
            UpdateTexts();
            return;
        }

        _confirmExit = false;
        StatusText.Text = "Закрываю игру…";
        try
        {
            var found = await GameCloser.CloseAsync(game, profile);
            StatusText.Text = found ? "Игра закрыта." : "Не нашёл процесс игры. Закрой её вручную.";
            if (found) Dismiss();
        }
        catch (Exception ex)
        {
            Log.Error("GameOverlay.ExitGame", ex);
            StatusText.Text = "Не удалось закрыть игру: " + ex.Message;
        }
        UpdateTexts();
    }

    // ---------- Сведения об игре ----------

    private static string Span(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours} ч {span.Minutes} мин" : $"{span.Minutes} мин {span.Seconds} с";

    private void RefreshInfo()
    {
        var game = PlayTracker.Instance.Current;
        var profile = GameProfileService.Instance.Active;

        GameTitle.Text = game?.Name ?? profile?.Name ?? "Игра не запущена";
        GameSource.Text = game == null ? (profile != null ? "Запущена через игровой профиль" : "Запусти игру из лаунчера") : game.Source == "Steam" ? "Steam" : "Локальная игра";

        SessionText.Text = game != null ? Span(PlayTracker.Instance.Elapsed) : "—";
        TotalText.Text = game != null ? game.PlayTimeText : "—";

        var current = DisplayManager.GetCurrent();
        var mode = current is { } c ? $"{c.Resolution} · {c.Hz} Гц · {c.AspectText}" : "—";
        ModeText.Text = profile != null ? mode + "  (профиль)" : mode;

        if (!_details) return;

        var lines = new List<string>();
        if (game != null)
        {
            lines.Add("Последний запуск: " + game.LastPlayedText);
            lines.Add("Путь: " + game.Path);
            if (!string.IsNullOrWhiteSpace(game.AppId)) lines.Add("Steam AppID: " + game.AppId);
        }
        lines.Add(profile != null ? "Профиль: " + profile.Name + ", " + profile.Summary : "Игровой профиль: не используется");
        ExtraText.Text = string.Join(Environment.NewLine, lines);
    }
}
