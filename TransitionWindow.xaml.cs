using System.Windows;
using System.Windows.Media.Animation;

namespace LANLauncher;

/// <summary>
/// Тёмная завеса с логотипом на весь монитор. Через неё лаунчер плавно «уходит» и возвращается:
/// экран темнеет, появляется логотип, а затем завеса растворяется, открывая Big Picture.
/// </summary>
public partial class TransitionWindow : Window
{
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseInOut = new CubicEase { EasingMode = EasingMode.EaseInOut };

    public TransitionWindow(Rect bounds)
    {
        InitializeComponent();
        Left = bounds.Left;
        Top = bounds.Top;
        Width = bounds.Width;
        Height = bounds.Height;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: false); // не отдаём фокус и не даём кликать «сквозь» завесу
    }

    /// <summary>Поднимает завесу над остальными окнами (например, над только что открытым Big Picture).</summary>
    public void Raise() => OverlayNative.KeepOnTop(this);

    private Task AnimateWindow(double from, double to, int milliseconds)
    {
        var done = new TaskCompletionSource();
        var animation = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = to > from ? EaseOut : EaseInOut
        };
        animation.Completed += (_, _) => done.TrySetResult();
        BeginAnimation(OpacityProperty, animation);
        return done.Task;
    }

    /// <summary>Подпись под названием, например «загрузка игры».</summary>
    public void SetCaption(string text) => CaptionText.Text = text;

    /// <summary>Тонкая полоска заполняется за указанное время.</summary>
    public void ShowProgress(double seconds)
    {
        ProgressTrack.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400)));
        ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(0, 150, TimeSpan.FromSeconds(seconds))
        {
            EasingFunction = EaseInOut
        });
    }

    public Task FadeInAsync(int milliseconds) => AnimateWindow(0, 1, milliseconds);

    public Task FadeOutAsync(int milliseconds) => AnimateWindow(1, 0, milliseconds);

    /// <summary>Логотип плавно проявляется и «вырастает», под ним заполняется тонкая полоска.</summary>
    public async Task PlayLogoAsync(bool withProgress = true)
    {
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 0.30, TimeSpan.FromMilliseconds(900)) { EasingFunction = EaseOut });
        Logo.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(650)) { EasingFunction = EaseOut });

        var grow = new DoubleAnimation(0.84, 1, TimeSpan.FromMilliseconds(950)) { EasingFunction = EaseOut };
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, grow);
        LogoScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, grow);

        NameText.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
        {
            BeginTime = TimeSpan.FromMilliseconds(260),
            EasingFunction = EaseOut
        });

        CaptionText.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
        {
            BeginTime = TimeSpan.FromMilliseconds(450),
            EasingFunction = EaseOut
        });

        if (withProgress)
        {
            ProgressTrack.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(400))
            {
                BeginTime = TimeSpan.FromMilliseconds(350)
            });
            ProgressFill.BeginAnimation(WidthProperty, new DoubleAnimation(0, 150, TimeSpan.FromMilliseconds(1100))
            {
                BeginTime = TimeSpan.FromMilliseconds(350),
                EasingFunction = EaseInOut
            });
        }

        await Task.Delay(1150);
    }
}
