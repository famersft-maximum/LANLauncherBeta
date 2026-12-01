using System.Windows;
using System.Windows.Controls;

namespace LANLauncher;

// Главная: продолжить игру, статистика, недавние игры, случайный выбор.
public partial class MainWindow
{
    private GameEntry? _heroGame;

    private void InitHome()
    {
        _library.LaunchedGame += _ => Dispatcher.BeginInvoke(new Action(RefreshHome));
        PlayTracker.Instance.Attach(_library);
        PlayTracker.Instance.Changed += () => Dispatcher.BeginInvoke(new Action(RefreshHome));
        RefreshHome();
    }

    private void RefreshHome()
    {
        if (HomePage == null || _library == null) return;

        var games = _library.Games;
        var played = games.Where(g => g.LastPlayedUtc != null).OrderByDescending(g => g.LastPlayedUtc).ToList();

        StatGamesText.Text = games.Count.ToString();
        StatFavText.Text = games.Count(g => g.Favorite).ToString();

        var total = TimeSpan.FromSeconds(games.Sum(g => g.PlaySeconds));
        StatTimeText.Text = total.TotalMinutes < 1 ? "—"
            : total.TotalHours >= 1 ? $"{(int)total.TotalHours} ч {total.Minutes} мин"
            : $"{total.Minutes} мин";

        var top = games.OrderByDescending(g => g.PlaySeconds).FirstOrDefault(g => g.PlaySeconds >= 60);
        StatTopText.Text = top?.Name ?? "—";

        RecentList.ItemsSource = played.Take(6).ToList();
        RecentSection.Visibility = played.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Пока пользователь не выбрал «случайную игру», сверху лежит последняя запущенная
        if (_heroGame == null || HeroLabelText.Text == "ПРОДОЛЖИТЬ")
            ShowHeroGame(played.FirstOrDefault(), "ПРОДОЛЖИТЬ");
    }

    private void ShowHeroGame(GameEntry? game, string label)
    {
        _heroGame = game;
        ContinuePanel.DataContext = game;
        ContinuePanel.Visibility = game != null ? Visibility.Visible : Visibility.Collapsed;
        WelcomePanel.Visibility = game == null ? Visibility.Visible : Visibility.Collapsed;
        HeroLabelText.Text = label;
    }

    private void LaunchEntry(GameEntry game)
    {
        var error = _library.Launch(game);
        ShowToast(error ?? $"Запускаем {game.Name}…");
    }

    private void HeroPlay_Click(object sender, RoutedEventArgs e)
    {
        if (_heroGame != null) LaunchEntry(_heroGame);
    }

    private void RecentGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GameEntry game }) LaunchEntry(game);
    }

    /// <summary>«Что поиграть?» — выбирает случайную игру и выносит её на главную карточку.</summary>
    private void RandomGame_Click(object sender, RoutedEventArgs e)
    {
        var games = _library.Games.ToList();
        if (games.Count == 0)
        {
            ShowToast("В библиотеке пока нет игр. Добавь их или импортируй из Steam.");
            return;
        }

        GameEntry pick;
        do
        {
            pick = games[Random.Shared.Next(games.Count)];
        }
        while (games.Count > 1 && ReferenceEquals(pick, _heroGame));

        ShowHeroGame(pick, "СЛУЧАЙНЫЙ ВЫБОР");
    }
}
