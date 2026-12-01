using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace LANLauncher;

/// <summary>Отдельные настройки Big Picture: масштаб, раскладка геймпада, тема расположения.</summary>
public sealed class BigPictureSettingsPage : UserControl
{
    public BigPictureSettingsPage()
    {
        var settings = App.Settings;
        Content = UiKit.Page("Big Picture", "Масштаб, геймпад и расположение элементов в режиме для дивана.", out var body);

        // ----- Внешний вид -----
        var look = new StackPanel();
        look.Children.Add(UiKit.Section("ВНЕШНИЙ ВИД"));

        look.Children.Add(UiKit.ComboRow("Масштаб интерфейса", "Всё содержимое Big Picture станет крупнее или мельче. Подбери под размер телевизора.",
            new[] { ("85%", "0.85"), ("100%", "1"), ("115%", "1.15"), ("130%", "1.3") },
            settings.BpScale.ToString(CultureInfo.InvariantCulture),
            tag =>
            {
                if (double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale))
                {
                    settings.BpScale = scale;
                    settings.Save();
                }
            }));

        look.Children.Add(UiKit.ComboRow("Тема расположения", "Где лежат игры, плеер и кнопки.",
            new[]
            {
                ("Classic — слева, как в консоли", "Classic"),
                ("Centered — всё по центру", "Centered"),
                ("Minimal — только игры и подсказки", "Minimal")
            },
            settings.BpLayout,
            tag =>
            {
                settings.BpLayout = tag;
                settings.Save();
            }));

        look.Children.Add(UiKit.ToggleRow("Показывать плеер", "Музыка, которая играет сейчас, в нижней панели.", settings.BpShowPlayer,
            on =>
            {
                settings.BpShowPlayer = on;
                settings.Save();
            }, out _));

        look.Children.Add(UiKit.ToggleRow("Показывать подсказки кнопок", "Значки A, B, X, Y и вкладок внизу экрана.", settings.BpShowHints,
            on =>
            {
                settings.BpShowHints = on;
                settings.Save();
            }, out _));
        body.Children.Add(UiKit.Card(look));

        // ----- Геймпад -----
        var pad = new StackPanel();
        pad.Children.Add(UiKit.Section("ГЕЙМПАД"));
        pad.Children.Add(UiKit.ComboRow("Раскладка кнопок", "Какие значки показывать и как понимать кнопки. В Nintendo-раскладке подтверждение — правая кнопка, а A/B и X/Y поменяны местами.",
            new[]
            {
                ("Xbox (A — запуск, B — назад)", "Xbox"),
                ("PlayStation (✕ — запуск, ○ — назад)", "PlayStation"),
                ("Nintendo (A справа, B снизу)", "Nintendo")
            },
            settings.BpPadLayout,
            tag =>
            {
                settings.BpPadLayout = tag;
                settings.Save();
            }));
        pad.Children.Add(UiKit.Text("Игровое меню поверх игры открывается так: зажми «Вид» (Back) и нажми «Меню» (Start).", 12, FontWeights.Normal, "TextMuted"));
        body.Children.Add(UiKit.Card(pad));

        var actions = new WrapPanel();
        actions.Children.Add(UiKit.ActionButton("Открыть Big Picture", (_, _) => (Application.Current.MainWindow as MainWindow)?.BigPictureFromSettings(), accent: true));
        body.Children.Add(actions);
        body.Children.Add(UiKit.Text("Настройки применяются при следующем открытии Big Picture.", 12, FontWeights.Normal, "TextMuted"));
    }
}
