using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LANLauncher;

// Вкладка «Виджеты»: оверлеи поверх экрана.
public partial class MainWindow
{
    private DispatcherTimer? _widgetSaveTimer;

    private static WidgetKind KindOf(object sender) =>
        Enum.TryParse<WidgetKind>((sender as FrameworkElement)?.Tag as string, out var kind) ? kind : WidgetKind.Perf;

    private static void SelectTag(ComboBox box, string tag)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag?.ToString() == tag)
                   ?? box.Items.OfType<ComboBoxItem>().FirstOrDefault();
        box.SelectedItem = item;
    }

    private void InitWidgetsPage()
    {
        var manager = WidgetManager.Instance;

        PerfEnableToggle.IsChecked = _settings.PerfEnabled;
        NetEnableToggle.IsChecked = _settings.NetEnabled;
        SessionEnableToggle.IsChecked = _settings.SessionEnabled;
        CrosshairEnableToggle.IsChecked = _settings.CrosshairEnabled;
        PlayerEnableToggle.IsChecked = _settings.PlayerWidgetEnabled;

        PerfFpsToggle.IsChecked = _settings.PerfShowFps;
        PerfCpuToggle.IsChecked = _settings.PerfShowCpu;
        PerfGpuToggle.IsChecked = _settings.PerfShowGpu;
        PerfTempToggle.IsChecked = _settings.PerfShowGpuTemp;
        PerfRamToggle.IsChecked = _settings.PerfShowRam;
        PerfVramToggle.IsChecked = _settings.PerfShowVram;

        foreach (var kind in new[] { WidgetKind.Perf, WidgetKind.Net, WidgetKind.Session, WidgetKind.Player })
        {
            ((Slider)FindName(kind + "ScaleSlider")).Value = manager.GetScale(kind);
            ((Slider)FindName(kind + "RadiusSlider")).Value = manager.GetRadius(kind);
            ((TextBlock)FindName(kind + "ScaleText")).Text = manager.GetScale(kind) + "%";
            ((TextBlock)FindName(kind + "RadiusText")).Text = manager.GetRadius(kind).ToString();
        }

        NetHostBox.Text = _settings.NetHost;
        BreakToggle.IsChecked = _settings.BreakReminder;
        BreakMinutesSlider.Value = _settings.BreakMinutes;
        BreakMinutesText.Text = _settings.BreakMinutes + " мин";

        SelectTag(CrosshairStyleBox, _settings.CrosshairStyle);
        SelectTag(CrosshairColorBox, _settings.CrosshairColor);
        CrosshairSizeSlider.Value = _settings.CrosshairSize;
        CrosshairThicknessSlider.Value = _settings.CrosshairThickness;
        CrosshairGapSlider.Value = _settings.CrosshairGap;
        CrosshairOpacitySlider.Value = _settings.CrosshairOpacity;
        CrosshairSizeText.Text = _settings.CrosshairSize + " px";
        CrosshairThicknessText.Text = _settings.CrosshairThickness + " px";
        CrosshairGapText.Text = _settings.CrosshairGap + " px";
        CrosshairOpacityText.Text = _settings.CrosshairOpacity + "%";
        CrosshairOutlineToggle.IsChecked = _settings.CrosshairOutline;

        PerfAdminNote.Visibility = PerfMonitor.IsElevated ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Ползунки двигаются часто — настройки записываем на диск не на каждый шаг, а спустя паузу.</summary>
    private void QueueWidgetSave()
    {
        _widgetSaveTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _widgetSaveTimer.Tick -= OnWidgetSaveTick;
        _widgetSaveTimer.Tick += OnWidgetSaveTick;
        _widgetSaveTimer.Stop();
        _widgetSaveTimer.Start();
    }

    private void OnWidgetSaveTick(object? sender, EventArgs e)
    {
        _widgetSaveTimer?.Stop();
        _settings.Save();
    }

    // ---------- Общие обработчики ----------

    private void WidgetEnable_Click(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        var on = (sender as CheckBox)?.IsChecked == true;
        if (kind == WidgetKind.Perf && !on) PerfUnlockToggle.IsChecked = false;
        WidgetManager.Instance.SetEnabled(kind, on);
    }

    private void WidgetScale_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        var kind = KindOf(sender);
        var value = (int)Math.Round(e.NewValue);
        WidgetManager.Instance.SetScale(kind, value);
        if (FindName(kind + "ScaleText") is TextBlock text) text.Text = value + "%";
        QueueWidgetSave();
    }

    private void WidgetRadius_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        var kind = KindOf(sender);
        var value = (int)Math.Round(e.NewValue);
        WidgetManager.Instance.SetRadius(kind, value);
        if (FindName(kind + "RadiusText") is TextBlock text) text.Text = value.ToString();
        QueueWidgetSave();
    }

    private void WidgetCorner_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var parts = tag.Split('|');
        if (parts.Length == 2 && Enum.TryParse<WidgetKind>(parts[0], out var kind))
            WidgetManager.Instance.SetCorner(kind, parts[1]);
    }

    // ---------- Производительность ----------

    private void PerfMetric_Click(object sender, RoutedEventArgs e)
    {
        _settings.PerfShowFps = PerfFpsToggle.IsChecked == true;
        _settings.PerfShowCpu = PerfCpuToggle.IsChecked == true;
        _settings.PerfShowGpu = PerfGpuToggle.IsChecked == true;
        _settings.PerfShowGpuTemp = PerfTempToggle.IsChecked == true;
        _settings.PerfShowRam = PerfRamToggle.IsChecked == true;
        _settings.PerfShowVram = PerfVramToggle.IsChecked == true;
        _settings.Save();
        WidgetManager.Instance.Apply();
    }

    private void PerfUnlockToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.PerfEnabled)
        {
            PerfUnlockToggle.IsChecked = false;
            ShowToast("Сначала включи виджет «Производительность»");
            return;
        }
        WidgetManager.Instance.PerfUnlocked = PerfUnlockToggle.IsChecked == true;
    }

    /// <summary>FPS можно получить только с правами администратора — перезапускаем лаунчер с запросом UAC.</summary>
    private void RestartAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;

            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch
        {
            ShowToast("Перезапуск отменён");
        }
    }

    // ---------- Сеть ----------

    private void NetHostBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var host = NetHostBox.Text.Trim();
        if (host.Length == 0) host = "1.1.1.1";
        NetHostBox.Text = host;
        _settings.NetHost = host;
        _settings.Save();
        WidgetManager.Instance.Apply();
    }

    // ---------- Сессия ----------

    private void BreakToggle_Click(object sender, RoutedEventArgs e)
    {
        _settings.BreakReminder = BreakToggle.IsChecked == true;
        _settings.Save();
    }

    private void BreakMinutes_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        _settings.BreakMinutes = (int)Math.Round(e.NewValue);
        BreakMinutesText.Text = _settings.BreakMinutes + " мин";
        QueueWidgetSave();
    }

    // ---------- Прицел ----------

    private void CrosshairSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        var value = (int)Math.Round(e.NewValue);
        switch ((sender as FrameworkElement)?.Tag as string)
        {
            case "Size": _settings.CrosshairSize = value; CrosshairSizeText.Text = value + " px"; break;
            case "Thickness": _settings.CrosshairThickness = value; CrosshairThicknessText.Text = value + " px"; break;
            case "Gap": _settings.CrosshairGap = value; CrosshairGapText.Text = value + " px"; break;
            case "Opacity": _settings.CrosshairOpacity = value; CrosshairOpacityText.Text = value + "%"; break;
        }
        WidgetManager.Instance.Apply();
        QueueWidgetSave();
    }

    private void CrosshairChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingSettings || sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: string value } } box) return;

        if ((box.Tag as string) == "Style") _settings.CrosshairStyle = value;
        else _settings.CrosshairColor = value;
        _settings.Save();
        WidgetManager.Instance.Apply();
    }

    private void CrosshairOutline_Click(object sender, RoutedEventArgs e)
    {
        _settings.CrosshairOutline = CrosshairOutlineToggle.IsChecked == true;
        _settings.Save();
        WidgetManager.Instance.Apply();
    }
}
