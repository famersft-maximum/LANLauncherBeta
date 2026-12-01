using System.Windows;

namespace LANLauncher;

/// <summary>
/// Чёрный экран «LANLauncher — загрузка игры» на время запуска игры с профилем.
/// Держится минимум 5 секунд, а если игра к этому времени ещё не запустилась, ждёт её (но не дольше 40 секунд).
/// </summary>
internal static class LaunchSplash
{
    private static bool _shown;

    public static async void Show(GameProfile profile)
    {
        if (_shown) return;
        _shown = true;

        TransitionWindow? veil = null;
        try
        {
            // Экран уже переключён в режим профиля, поэтому размеры берём заново
            var bounds = new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            veil = new TransitionWindow(bounds);
            veil.SetCaption("загрузка игры");
            veil.Show();
            veil.Raise();
            _ = veil.PlayLogoAsync(withProgress: false);
            veil.ShowProgress(5);
            await veil.FadeInAsync(250);

            var started = DateTime.UtcNow;
            while (true)
            {
                await Task.Delay(300);
                var elapsed = (DateTime.UtcNow - started).TotalSeconds;
                if (elapsed >= 40) break;
                if (elapsed >= 5 && GameProfileService.IsRunning(profile)) break;
                if (elapsed % 2 < 0.35) veil.Raise(); // игра может попытаться перекрыть заставку
            }

            await veil.FadeOutAsync(500);
        }
        catch (Exception ex)
        {
            Log.Error("LaunchSplash", ex);
        }
        finally
        {
            try { veil?.Close(); } catch { /* уже закрыто */ }
            _shown = false;
        }
    }
}
