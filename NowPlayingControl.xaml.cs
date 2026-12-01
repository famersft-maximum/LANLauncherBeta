using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace LANLauncher;

public enum NowPlayingMode
{
    /// <summary>Большая карточка на главной.</summary>
    Card,
    /// <summary>Компактный плеер в боковой панели.</summary>
    Mini,
    /// <summary>Горизонтальная панель (Big Picture).</summary>
    Bar,
    /// <summary>Компактный виджет поверх экрана: обложка, трек, перемотка, кнопки.</summary>
    Widget
}

/// <summary>
/// Плеер: что играет сейчас в любой программе. Название программы не показываем —
/// важны трек, исполнитель и обложка. Смена трека, паузы и цвета обложки анимированы.
/// </summary>
public partial class NowPlayingControl : UserControl
{
    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(NowPlayingMode), typeof(NowPlayingControl),
        new PropertyMetadata(NowPlayingMode.Card, (d, _) => ((NowPlayingControl)d).ApplyMode()));

    private static readonly Geometry PlayGeometry = Geometry.Parse("M0,0 L12,7 L0,14 Z");
    private static readonly Geometry PauseGeometry = Geometry.Parse("M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z");
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private ImageSource? _shownCover;
    private string _trackKey = "";
    private string _lastPositionText = "";
    private bool _seekAvailable;
    private bool _lastPlaying;
    private bool _eqRunning;
    private bool _renderingAttached;
    private bool _loaded;
    private double _lastFrame;

    public NowPlayingControl()
    {
        InitializeComponent();
        Seek.Scrubbing += OnScrubbing;
        Seek.Scrubbed += OnScrubbed;
        ApplyMode();
    }

    public NowPlayingMode Mode
    {
        get => (NowPlayingMode)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    private NowPlayingService Service => NowPlayingService.Instance;

    // ---------- Подписка на сервис ----------

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DesignerProperties.GetIsInDesignMode(this)) return;

        _loaded = true;
        Service.Changed -= OnServiceChanged;
        Service.Changed += OnServiceChanged;
        Refresh();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DesignerProperties.GetIsInDesignMode(this)) return;

        _loaded = false;
        Service.Changed -= OnServiceChanged;
        DetachRendering();
        StopEqualizer();
    }

    private void OnServiceChanged() => Refresh();

    // ---------- Раскладка ----------

    private static void Place(UIElement element, int row, int column, int rowSpan = 1, int columnSpan = 1)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetRowSpan(element, rowSpan);
        Grid.SetColumnSpan(element, columnSpan);
    }

    private static ColumnDefinition Col(double value, GridUnitType type = GridUnitType.Pixel) =>
        new() { Width = new GridLength(value, type) };

    private static RowDefinition Row(double value, GridUnitType type) =>
        new() { Height = new GridLength(value, type) };

    private void ApplyMode()
    {
        if (Layout == null) return;

        Layout.ColumnDefinitions.Clear();
        Layout.RowDefinitions.Clear();

        switch (Mode)
        {
            case NowPlayingMode.Mini:
                Layout.ColumnDefinitions.Add(Col(44));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Star));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));

                CoverBorder.Width = CoverBorder.Height = 44;
                CoverBorder.CornerRadius = new CornerRadius(11);
                CoverPlaceholder.FontSize = 20;
                Place(CoverBorder, 0, 0);
                Place(TextPanel, 0, 1);
                Place(SeekPanel, 1, 0, 1, 2);
                Place(ControlsPanel, 2, 0, 1, 2);

                TextPanel.Margin = new Thickness(10, 0, 0, 0);
                SeekPanel.Margin = new Thickness(0, 10, 0, 0);
                ControlsPanel.Margin = new Thickness(0, 8, 0, 0);
                ControlsPanel.HorizontalAlignment = HorizontalAlignment.Center;
                EqRow.Visibility = Visibility.Collapsed;
                TitleText.FontSize = 13;
                TitleText.FontWeight = FontWeights.SemiBold;
                ArtistText.FontSize = 11;
                ArtistText.Margin = new Thickness(0, 1, 0, 0);
                PositionText.Visibility = DurationText.Visibility = Visibility.Collapsed;
                Seek.TrackThickness = 4;
                Seek.Height = 8;
                Seek.Margin = new Thickness(0);
                Seek.IsInteractive = false;
                SetButtonSize(30, 34);
                CoverBorder.Effect = null;
                break;

            case NowPlayingMode.Bar:
                Layout.ColumnDefinitions.Add(Col(60));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Star));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Auto));
                Layout.ColumnDefinitions.Add(Col(330));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));

                CoverBorder.Width = CoverBorder.Height = 60;
                CoverBorder.CornerRadius = new CornerRadius(14);
                CoverPlaceholder.FontSize = 24;
                Place(CoverBorder, 0, 0);
                Place(TextPanel, 0, 1);
                Place(ControlsPanel, 0, 2);
                Place(SeekPanel, 0, 3);

                TextPanel.Margin = new Thickness(14, 0, 14, 0);
                ControlsPanel.Margin = new Thickness(4, 0, 18, 0);
                ControlsPanel.HorizontalAlignment = HorizontalAlignment.Left;
                SeekPanel.Margin = new Thickness(0);
                EqRow.Visibility = Visibility.Visible;
                TitleText.FontSize = 17;
                TitleText.FontWeight = FontWeights.Bold;
                ArtistText.FontSize = 13;
                ArtistText.Margin = new Thickness(0, 2, 0, 0);
                PositionText.Visibility = DurationText.Visibility = Visibility.Visible;
                Seek.TrackThickness = 6;
                Seek.Height = 18;
                Seek.Margin = new Thickness(8, 0, 8, 0);
                Seek.IsInteractive = true;
                SetButtonSize(38, 44);
                CoverBorder.Effect = Shadow(16, 0.45);
                break;

            case NowPlayingMode.Widget:
                Layout.ColumnDefinitions.Add(Col(68));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Star));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));

                CoverBorder.Width = CoverBorder.Height = 68;
                CoverBorder.CornerRadius = new CornerRadius(16);
                CoverPlaceholder.FontSize = 28;
                Place(CoverBorder, 0, 0, 2);
                Place(TextPanel, 0, 1);
                Place(SeekPanel, 1, 1);
                Place(ControlsPanel, 0, 2, 2);

                TextPanel.Margin = new Thickness(14, 0, 10, 0);
                SeekPanel.Margin = new Thickness(14, 6, 10, 0);
                ControlsPanel.Margin = new Thickness(2, 0, 0, 0);
                ControlsPanel.HorizontalAlignment = HorizontalAlignment.Left;
                EqRow.Visibility = Visibility.Visible;
                TitleText.FontSize = 15;
                TitleText.FontWeight = FontWeights.SemiBold;
                ArtistText.FontSize = 12;
                ArtistText.Margin = new Thickness(0, 1, 0, 0);
                PositionText.Visibility = DurationText.Visibility = Visibility.Visible;
                Seek.TrackThickness = 5;
                Seek.Height = 16;
                Seek.Margin = new Thickness(6, 0, 6, 0);
                Seek.IsInteractive = true;
                SetButtonSize(30, 38);
                CoverBorder.Effect = Shadow(14, 0.5);
                break;

            default: // Card
                Layout.ColumnDefinitions.Add(Col(132));
                Layout.ColumnDefinitions.Add(Col(1, GridUnitType.Star));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Star));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Auto));
                Layout.RowDefinitions.Add(Row(1, GridUnitType.Star));

                CoverBorder.Width = CoverBorder.Height = 132;
                CoverBorder.CornerRadius = new CornerRadius(20);
                CoverPlaceholder.FontSize = 46;
                Place(CoverBorder, 0, 0, 5);
                Place(TextPanel, 1, 1);
                Place(SeekPanel, 2, 1);
                Place(ControlsPanel, 3, 1);

                TextPanel.Margin = new Thickness(24, 0, 0, 0);
                SeekPanel.Margin = new Thickness(24, 14, 0, 0);
                ControlsPanel.Margin = new Thickness(24, 12, 0, 0);
                ControlsPanel.HorizontalAlignment = HorizontalAlignment.Left;
                EqRow.Visibility = Visibility.Visible;
                TitleText.FontSize = 22;
                TitleText.FontWeight = FontWeights.Bold;
                ArtistText.FontSize = 14;
                ArtistText.Margin = new Thickness(0, 3, 0, 0);
                PositionText.Visibility = DurationText.Visibility = Visibility.Visible;
                Seek.TrackThickness = 6;
                Seek.Height = 18;
                Seek.Margin = new Thickness(8, 0, 8, 0);
                Seek.IsInteractive = true;
                SetButtonSize(38, 46);
                CoverBorder.Effect = Shadow(22, 0.5);
                break;
        }

        // Внутренняя картинка повторяет скругление рамки, а сам плеер не прилипает к краям контейнера
        CoverImageHost.CornerRadius = new CornerRadius(Math.Max(0, CoverBorder.CornerRadius.TopLeft - 1));
        Layout.Margin = Mode switch
        {
            NowPlayingMode.Mini => new Thickness(8),
            NowPlayingMode.Bar => new Thickness(6),
            NowPlayingMode.Widget => new Thickness(14),
            _ => new Thickness(6)
        };

        Refresh();
    }

    private static DropShadowEffect Shadow(double blur, double opacity)
    {
        var effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = blur, ShadowDepth = 3, Opacity = opacity };
        effect.Freeze();
        return effect;
    }

    private void SetButtonSize(double side, double playSide)
    {
        PrevButton.Width = PrevButton.Height = side;
        NextButton.Width = NextButton.Height = side;
        PlayButton.Width = PlayButton.Height = playSide;
        PlayButton.Margin = new Thickness(side > 32 ? 10 : 8, 0, side > 32 ? 10 : 8, 0);
    }

    // ---------- Отображение ----------

    private static string FormatTime(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}"
            : $"{t.Minutes}:{t.Seconds:00}";
    }

    private void Refresh()
    {
        if (Layout == null || DesignerProperties.GetIsInDesignMode(this)) return;
        var s = Service;

        var hasTrack = s.HasSession && !string.IsNullOrWhiteSpace(s.Title);

        // Текст: при смене трека мягко «выезжает» снизу
        var title = hasTrack ? s.Title : "Ничего не играет";
        var artist = hasTrack ? (string.IsNullOrWhiteSpace(s.Artist) ? s.Album : s.Artist) : "Включи любую музыку — она появится здесь";
        var key = hasTrack ? s.Title + "\u001f" + s.Artist : "";

        TitleText.Text = title;
        TitleText.ToolTip = hasTrack ? title : null;
        ArtistText.Text = artist;
        ArtistText.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;

        if (key != _trackKey)
        {
            var firstFill = _trackKey == "" && !hasTrack;
            _trackKey = key;
            if (!firstFill) AnimateTextIn();
        }

        // Обложка: плавное появление и лёгкий «подъём»
        if (!ReferenceEquals(_shownCover, s.Cover))
        {
            _shownCover = s.Cover;
            CoverBrush.ImageSource = s.Cover;
            CoverImageHost.Visibility = s.Cover != null ? Visibility.Visible : Visibility.Collapsed;
            CoverPlaceholder.Visibility = s.Cover != null ? Visibility.Collapsed : Visibility.Visible;
            if (s.Cover != null)
            {
                CoverImageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = EaseOut });
                var pop = new DoubleAnimation(1.07, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = EaseOut };
                CoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                CoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            }
        }

        UpdateAmbient(hasTrack ? s.CoverColor : null);

        // Кнопки
        if (s.IsPlaying != _lastPlaying || PlayIcon.Data == null)
        {
            _lastPlaying = s.IsPlaying;
            PlayIcon.Data = s.IsPlaying ? PauseGeometry : PlayGeometry;
            var pop = new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = EaseOut };
            PlayScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            PlayScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
        ControlsPanel.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
        PrevButton.IsEnabled = s.CanPrevious;
        NextButton.IsEnabled = s.CanNext;
        PlayButton.IsEnabled = s.CanPlayPause;

        // Эквалайзер
        if (hasTrack && s.IsPlaying) StartEqualizer(); else StopEqualizer();

        // Ползунок
        _seekAvailable = hasTrack && s.HasTimeline;
        SeekPanel.Visibility = _seekAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (_seekAvailable)
        {
            DurationText.Text = FormatTime(s.Duration);
            if (Mode != NowPlayingMode.Mini) Seek.IsInteractive = s.CanSeek;
        }
        _lastPositionText = "";
        UpdateProgress();
        UpdateRendering(hasTrack && s.IsPlaying && _seekAvailable);
    }

    private void AnimateTextIn()
    {
        TextPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = EaseOut });
        TextShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = EaseOut });
    }

    /// <summary>Свет за плеером плавно перекрашивается под обложку нового трека.</summary>
    private void UpdateAmbient(Color? color)
    {
        var target = color ?? Colors.Transparent;
        var center = Color.FromArgb(color.HasValue ? (byte)0x70 : (byte)0, target.R, target.G, target.B);
        var edge = Color.FromArgb(0, target.R, target.G, target.B);

        var duration = TimeSpan.FromMilliseconds(700);
        AmbientStop0.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(center, duration) { EasingFunction = EaseOut });
        AmbientStop1.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(edge, duration) { EasingFunction = EaseOut });
    }

    // ---------- Эквалайзер ----------

    private void StartEqualizer()
    {
        if (_eqRunning) return;
        _eqRunning = true;

        var bars = new[] { Eq1, Eq2, Eq3, Eq4 };
        var periods = new[] { 520, 760, 610, 880 };
        for (var i = 0; i < bars.Length; i++)
        {
            var animation = new DoubleAnimation(0.22, 1.0, TimeSpan.FromMilliseconds(periods[i]))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                BeginTime = TimeSpan.FromMilliseconds(i * 90),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            bars[i].BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
    }

    private void StopEqualizer()
    {
        if (!_eqRunning) return;
        _eqRunning = false;

        foreach (var bar in new[] { Eq1, Eq2, Eq3, Eq4 })
        {
            bar.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            bar.BeginAnimation(ScaleTransform.ScaleYProperty,
                new DoubleAnimation(0.3, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut });
        }
    }

    // ---------- Плавный ползунок ----------

    /// <summary>Пока трек играет, позиция обновляется каждый кадр — полоса движется без рывков.</summary>
    private void UpdateRendering(bool wanted)
    {
        if (wanted && _loaded) AttachRendering(); else DetachRendering();
    }

    private void AttachRendering()
    {
        if (_renderingAttached) return;
        CompositionTarget.Rendering += OnFrame;
        _renderingAttached = true;
    }

    private void DetachRendering()
    {
        if (!_renderingAttached) return;
        CompositionTarget.Rendering -= OnFrame;
        _renderingAttached = false;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = _frameClock.Elapsed.TotalSeconds;
        if (now - _lastFrame < 0.016) return;
        _lastFrame = now;
        if (!IsVisible) return;
        UpdateProgress();
    }

    private void UpdateProgress()
    {
        if (!_seekAvailable || Seek.IsDragging) return;

        var s = Service;
        var duration = s.Duration.TotalSeconds;
        var position = s.Position;

        Seek.Progress = duration > 0 ? position.TotalSeconds / duration : 0;

        var text = FormatTime(position);
        if (text != _lastPositionText)
        {
            _lastPositionText = text;
            PositionText.Text = text;
        }
    }

    // ---------- Взаимодействие ----------

    private void OnScrubbing(double fraction) =>
        PositionText.Text = FormatTime(TimeSpan.FromSeconds(Service.Duration.TotalSeconds * fraction));

    private void OnScrubbed(double fraction)
    {
        var target = TimeSpan.FromSeconds(Service.Duration.TotalSeconds * fraction);
        _ = Service.SeekAsync(target);
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => _ = Service.PreviousAsync();

    private void Play_Click(object sender, RoutedEventArgs e) => _ = Service.TogglePlayPauseAsync();

    private void Next_Click(object sender, RoutedEventArgs e) => _ = Service.NextAsync();
}
