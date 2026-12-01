using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>Оверлей «Сессия»: сколько вы уже играете, плюс напоминание о перерыве.</summary>
public partial class SessionOverlayWindow : Window, IOverlay
{
    private readonly DispatcherTimer _topTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameEntry? _game;
    private int _shownBreaks;
    private DateTime _hideBreakAt = DateTime.MinValue;
    private LauncherSettings _settings = App.Settings;

    public event Action? Moved;
    public event Action? LayoutChanged;

    public SessionOverlayWindow()
    {
        InitializeComponent();
        _topTimer.Tick += (_, _) => OverlayNative.KeepOnTop(this);
        _clock.Tick += (_, _) => Tick();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: false);
        _topTimer.Start();
        _clock.Start();
        Tick();
    }

    protected override void OnClosed(EventArgs e)
    {
        _topTimer.Stop();
        _clock.Stop();
        base.OnClosed(e);
    }

    public void ApplyAppearance(LauncherSettings settings)
    {
        _settings = settings;
        var scale = Math.Clamp(settings.SessionScale, 50, 220) / 100.0;
        Scale.ScaleX = scale;
        Scale.ScaleY = scale;
        Card.CornerRadius = new CornerRadius(Math.Clamp(settings.SessionRadius, 0, 40));
    }

    private void Tick()
    {
        var tracker = PlayTracker.Instance;
        var game = tracker.Current;

        if (!ReferenceEquals(game, _game))
        {
            _game = game;
            _shownBreaks = 0;
        }

        if (game == null)
        {
            GameText.Text = "Нет запущенной игры";
            TimerText.Text = "0:00:00";
            TimerText.Opacity = 0.45;
            BreakNote.Visibility = Visibility.Collapsed;
            return;
        }

        var elapsed = tracker.Elapsed;
        GameText.Text = game.Name;
        TimerText.Text = $"{(int)elapsed.TotalHours}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        TimerText.Opacity = 1;

        // Напоминание о перерыве: каждые N минут непрерывной игры
        if (_settings.BreakReminder && _settings.BreakMinutes >= 5)
        {
            var due = (int)(elapsed.TotalMinutes / _settings.BreakMinutes);
            if (due > _shownBreaks)
            {
                _shownBreaks = due;
                _hideBreakAt = DateTime.UtcNow.AddSeconds(30);
                BreakNote.Visibility = Visibility.Visible;
                BreakNote.BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(700))
                {
                    AutoReverse = true,
                    RepeatBehavior = new RepeatBehavior(TimeSpan.FromSeconds(30))
                });
            }
        }

        if (BreakNote.Visibility == Visibility.Visible && DateTime.UtcNow >= _hideBreakAt)
        {
            BreakNote.BeginAnimation(OpacityProperty, null);
            BreakNote.Visibility = Visibility.Collapsed;
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        Moved?.Invoke();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutChanged?.Invoke();
}
