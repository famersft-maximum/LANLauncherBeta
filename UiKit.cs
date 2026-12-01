using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LANLauncher;

/// <summary>Небольшой набор готовых элементов для страниц, которые строятся из кода. Цвета берутся из темы и меняются вместе с ней.</summary>
internal static class UiKit
{
    public static TextBlock Text(string text, double size = 14, FontWeight? weight = null, string brush = "TextMain", Thickness? margin = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            Margin = margin ?? new Thickness(0)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    public static Border Card(UIElement content, Thickness? margin = null)
    {
        var card = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24),
            Margin = margin ?? new Thickness(0, 0, 0, 16),
            Child = content
        };
        card.SetResourceReference(Border.BackgroundProperty, "SoftPanelBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "Edge");
        card.SetResourceReference(Border.CornerRadiusProperty, "CardRadius");
        return card;
    }

    public static Border Chip(string text, string brush = "TextMuted")
    {
        var chip = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
            Child = Text(text, 10, FontWeights.Bold, brush)
        };
        return chip;
    }

    /// <summary>Страница с заголовком и прокруткой. Возвращает панель, в которую добавляется содержимое.</summary>
    public static ScrollViewer Page(string title, string subtitle, out StackPanel body)
    {
        body = new StackPanel { Margin = new Thickness(0, 0, 10, 24), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        body.Children.Add(Text(title, 30, FontWeights.Bold));
        body.Children.Add(Text(subtitle, 14, FontWeights.Normal, "TextMuted", new Thickness(0, 5, 0, 22)));
        return new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = body
        };
    }

    public static TextBlock Section(string text) => Text(text, 12, FontWeights.Bold, "Accent", new Thickness(0, 0, 0, 12));

    /// <summary>Строка «название + пояснение слева, переключатель справа».</summary>
    public static Grid ToggleRow(string title, string? description, bool isOn, Action<bool> changed, out CheckBox box, Border? badge = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Text(title, 14, FontWeights.SemiBold));
        if (badge != null) head.Children.Add(badge);
        left.Children.Add(head);
        if (!string.IsNullOrWhiteSpace(description))
            left.Children.Add(Text(description!, 12, FontWeights.Normal, "TextMuted", new Thickness(0, 3, 0, 0)));

        var toggle = new CheckBox { IsChecked = isOn, VerticalAlignment = VerticalAlignment.Center };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "ToggleSwitch");
        var local = toggle;
        toggle.Click += (_, _) => changed(local.IsChecked == true);

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(left);
        grid.Children.Add(toggle);
        box = toggle;
        return grid;
    }

    /// <summary>Строка «название слева, список справа».</summary>
    public static Grid ComboRow(string title, string? description, (string Label, string Tag)[] options, string selectedTag, Action<string> changed)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });

        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(title, 14, FontWeights.SemiBold));
        if (!string.IsNullOrWhiteSpace(description))
            left.Children.Add(Text(description!, 12, FontWeights.Normal, "TextMuted", new Thickness(0, 3, 0, 0)));

        var combo = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (label, tag) in options)
        {
            var item = new ComboBoxItem { Content = label, Tag = tag };
            combo.Items.Add(item);
            if (tag == selectedTag) combo.SelectedItem = item;
        }
        if (combo.SelectedItem == null && combo.Items.Count > 0) combo.SelectedIndex = 0;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is ComboBoxItem { Tag: string tag }) changed(tag);
        };

        Grid.SetColumn(combo, 1);
        grid.Children.Add(left);
        grid.Children.Add(combo);
        return grid;
    }

    public static Button ActionButton(string text, RoutedEventHandler click, bool accent = false)
    {
        var button = new Button { Content = text, Padding = new Thickness(20, 11, 20, 11), Margin = new Thickness(0, 0, 10, 10) };
        if (accent) button.SetResourceReference(FrameworkElement.StyleProperty, "AccentButton");
        button.Click += click;
        return button;
    }
}
