using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LANLauncher;

/// <summary>Прицел по центру экрана: сквозное окно, которое не мешает ни мыши, ни игре.</summary>
public partial class CrosshairWindow : Window
{
    private readonly DispatcherTimer _topTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public CrosshairWindow()
    {
        InitializeComponent();
        _topTimer.Tick += (_, _) => OverlayNative.KeepOnTop(this);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        OverlayNative.Prepare(this, clickThrough: true);
        _topTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _topTimer.Stop();
        base.OnClosed(e);
    }

    private static Brush ColorBrush(string name)
    {
        Color color = name switch
        {
            "White" => Colors.White,
            "Green" => Color.FromRgb(0x5C, 0xFF, 0x7A),
            "Red" => Color.FromRgb(0xFF, 0x4D, 0x4D),
            "Cyan" => Color.FromRgb(0x4D, 0xE6, 0xFF),
            "Yellow" => Color.FromRgb(0xFF, 0xE1, 0x4D),
            _ => Application.Current.Resources["Accent"] is SolidColorBrush accent ? accent.Color : Colors.Orange
        };
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public void Apply(LauncherSettings settings)
    {
        double size = Math.Clamp(settings.CrosshairSize, 3, 80);
        double thickness = Math.Clamp(settings.CrosshairThickness, 1, 8);
        double gap = Math.Clamp(settings.CrosshairGap, 0, 40);
        var fill = ColorBrush(settings.CrosshairColor);
        var outline = new SolidColorBrush(Color.FromArgb(0xD0, 0, 0, 0));
        outline.Freeze();

        var extent = (size + gap + thickness) * 2 + 12;
        Surface.Width = extent;
        Surface.Height = extent;
        Surface.Opacity = Math.Clamp(settings.CrosshairOpacity, 20, 100) / 100.0;
        Surface.Children.Clear();

        double c = extent / 2;

        // Линия задаётся центром, длиной и толщиной; обводка — та же линия чуть больше и чёрная
        void Bar(double x, double y, double w, double h)
        {
            if (settings.CrosshairOutline)
                Add(new Rectangle { Width = w + 2, Height = h + 2, Fill = outline }, x - 1, y - 1);
            Add(new Rectangle { Width = w, Height = h, Fill = fill }, x, y);
        }

        void Add(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            Surface.Children.Add(element);
        }

        void Dot(double diameter)
        {
            if (settings.CrosshairOutline)
                Add(new Ellipse { Width = diameter + 2, Height = diameter + 2, Fill = outline }, c - diameter / 2 - 1, c - diameter / 2 - 1);
            Add(new Ellipse { Width = diameter, Height = diameter, Fill = fill }, c - diameter / 2, c - diameter / 2);
        }

        var half = thickness / 2;
        switch (settings.CrosshairStyle)
        {
            case "Dot":
                Dot(Math.Max(thickness * 2, size / 3));
                break;

            case "Circle":
            {
                var diameter = size * 2;
                if (settings.CrosshairOutline)
                    Add(new Ellipse { Width = diameter + 2, Height = diameter + 2, Stroke = outline, StrokeThickness = thickness + 2 },
                        c - diameter / 2 - 1, c - diameter / 2 - 1);
                Add(new Ellipse { Width = diameter, Height = diameter, Stroke = fill, StrokeThickness = thickness },
                    c - diameter / 2, c - diameter / 2);
                Dot(Math.Max(thickness * 1.6, 3));
                break;
            }

            case "T":
                Bar(c - gap - size, c - half, size, thickness);          // слева
                Bar(c + gap, c - half, size, thickness);                 // справа
                Bar(c - half, c + gap, thickness, size);                 // снизу
                break;

            default: // Cross
                Bar(c - gap - size, c - half, size, thickness);          // слева
                Bar(c + gap, c - half, size, thickness);                 // справа
                Bar(c - half, c - gap - size, thickness, size);          // сверху
                Bar(c - half, c + gap, thickness, size);                 // снизу
                break;
        }

        UpdateLayout();
        Center();
    }

    private void Center()
    {
        if (ActualWidth <= 0) return;
        Left = (SystemParameters.PrimaryScreenWidth - ActualWidth) / 2;
        Top = (SystemParameters.PrimaryScreenHeight - ActualHeight) / 2;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => Center();
}
