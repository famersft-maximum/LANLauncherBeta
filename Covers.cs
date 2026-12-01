using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LANLauncher;

/// <summary>Работа с цветом: HSV и сдвиг оттенка.</summary>
internal static class ColorMath
{
    public static Color FromHsv(double hue, double saturation, double value)
    {
        hue = ((hue % 360) + 360) % 360;
        var c = value * saturation;
        var x = c * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = value - c;
        double r, g, b;
        if (hue < 60) { r = c; g = x; b = 0; }
        else if (hue < 120) { r = x; g = c; b = 0; }
        else if (hue < 180) { r = 0; g = c; b = x; }
        else if (hue < 240) { r = 0; g = x; b = c; }
        else if (hue < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static (double H, double S, double V) ToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }
        if (h < 0) h += 360;
        return (h, max <= 0 ? 0 : delta / max, max);
    }

    public static Color ShiftHue(Color color, double degrees)
    {
        var (h, s, v) = ToHsv(color);
        return FromHsv(h + degrees, s, v);
    }
}

/// <summary>Результат поиска обложки.</summary>
internal sealed record CoverResult(ImageSource Image, Stretch Stretch, Color? Average, bool IsIcon);

/// <summary>
/// Подбирает картинку для игры: кэш на диске → локальный кэш Steam → сайт Steam (несколько вариантов)
/// → иконка exe. Всё это выполняется в фоне и не тормозит интерфейс.
/// </summary>
internal static class CoverLoader
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(4);

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("LANLauncher/2.0");
        return client;
    }

    private static string CacheDir => System.IO.Path.Combine(LauncherSettings.DataDir, "covers");

    public static void Request(GameEntry game) => _ = LoadAsync(game);

    private static async Task LoadAsync(GameEntry game)
    {
        await Gate.WaitAsync();
        try
        {
            var result = await Task.Run(() => FindAsync(game));
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null && result != null)
                await dispatcher.InvokeAsync(() => game.SetCover(result));
        }
        catch
        {
            // картинка не обязательна — останется красивая заглушка
        }
        finally
        {
            Gate.Release();
        }
    }

    private static string CacheKey(GameEntry game)
    {
        if (game.Source == "Steam" && !string.IsNullOrWhiteSpace(game.AppId)) return "steam_" + game.AppId;
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(game.Path)))[..12];
        return "local_" + hash;
    }

    private static async Task<CoverResult?> FindAsync(GameEntry game)
    {
        if (game.Source == "Steam" && !string.IsNullOrWhiteSpace(game.AppId))
        {
            Directory.CreateDirectory(CacheDir);
            var key = CacheKey(game);
            var cacheFile = System.IO.Path.Combine(CacheDir, key + ".img");
            var missFile = System.IO.Path.Combine(CacheDir, key + ".none");

            byte[]? bytes = null;
            if (File.Exists(cacheFile))
            {
                try { bytes = await File.ReadAllBytesAsync(cacheFile); } catch { bytes = null; }
            }

            if (bytes == null)
            {
                bytes = FindLocalSteamImage(game.AppId);

                // Если картинки нет нигде, повторяем поиск не чаще раза в неделю
                var recentlyMissed = File.Exists(missFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(missFile) < TimeSpan.FromDays(7);
                if (bytes == null && !recentlyMissed)
                {
                    bytes = await DownloadSteamImageAsync(game);
                    if (bytes == null)
                    {
                        try { await File.WriteAllBytesAsync(missFile, Array.Empty<byte>()); } catch { /* не критично */ }
                    }
                }
                if (bytes != null)
                {
                    try { await File.WriteAllBytesAsync(cacheFile, bytes); } catch { /* не критично */ }
                }
            }

            if (bytes != null)
            {
                var decoded = Decode(bytes);
                if (decoded != null) return decoded;
                try { File.Delete(cacheFile); } catch { /* ignore */ }
            }
            return null;
        }

        // Свои игры: иконка из exe
        return ExtractIcon(game.Path);
    }

    // ---------- Steam ----------

    private static string? SteamRoot()
    {
        try
        {
            var path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!string.IsNullOrWhiteSpace(path)) return path.Replace('/', '\\');
        }
        catch
        {
            // реестр недоступен
        }
        return null;
    }

    /// <summary>Картинки, которые Steam уже скачал сам (работает без интернета).</summary>
    private static byte[]? FindLocalSteamImage(string appId)
    {
        try
        {
            var root = SteamRoot();
            if (root == null) return null;
            var cache = System.IO.Path.Combine(root, "appcache", "librarycache");
            if (!Directory.Exists(cache)) return null;

            foreach (var name in new[] { $"{appId}_library_600x900.jpg", $"{appId}_library_600x900_2x.jpg", $"{appId}_header.jpg" })
            {
                var file = System.IO.Path.Combine(cache, name);
                if (File.Exists(file)) return File.ReadAllBytes(file);
            }

            var folder = System.IO.Path.Combine(cache, appId);
            if (Directory.Exists(folder))
            {
                foreach (var pattern in new[] { "library_600x900*.jpg", "header*.jpg", "capsule_616x353*.jpg" })
                {
                    var file = Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories).FirstOrDefault();
                    if (file != null) return File.ReadAllBytes(file);
                }
            }
        }
        catch
        {
            // читаем из интернета
        }
        return null;
    }

    private static async Task<byte[]?> DownloadSteamImageAsync(GameEntry game)
    {
        var id = game.AppId;
        var urls = new List<string>();
        if (!string.IsNullOrWhiteSpace(game.CoverUrl)) urls.Add(game.CoverUrl);

        var cdn = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}";
        urls.Add($"{cdn}/library_600x900.jpg");
        urls.Add($"{cdn}/library_600x900_2x.jpg");
        urls.Add($"{cdn}/header.jpg");
        urls.Add($"{cdn}/capsule_616x353.jpg");
        urls.Add($"{cdn}/capsule_467x181.jpg");

        foreach (var url in urls.Distinct())
        {
            var bytes = await TryDownloadAsync(url);
            if (bytes != null) return bytes;
        }

        // Последний шанс: адрес картинки из каталога магазина
        try
        {
            using var response = await Http.GetAsync($"https://store.steampowered.com/api/appdetails?appids={id}&filters=basic");
            if (response.IsSuccessStatusCode)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var header = document.RootElement.GetProperty(id).GetProperty("data").GetProperty("header_image").GetString();
                if (!string.IsNullOrWhiteSpace(header)) return await TryDownloadAsync(header);
            }
        }
        catch
        {
            // у этой игры нет страницы в магазине
        }
        return null;
    }

    private static async Task<byte[]?> TryDownloadAsync(string url)
    {
        try
        {
            using var response = await Http.GetAsync(url);
            if (!response.IsSuccessStatusCode) return null;
            var bytes = await response.Content.ReadAsByteArrayAsync();
            return bytes.Length > 1500 ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    // ---------- Декодирование ----------

    private static CoverResult? Decode(byte[] bytes)
    {
        try
        {
            var bitmap = new BitmapImage();
            using (var memory = new MemoryStream(bytes))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 340;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
            }
            bitmap.Freeze();

            var landscape = bitmap.PixelWidth >= bitmap.PixelHeight;
            Color? average = null;
            if (landscape) average = AverageColor(bytes);

            return new CoverResult(bitmap, landscape ? Stretch.Uniform : Stretch.UniformToFill, average, false);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Средний цвет картинки — им подкрашивается фон вокруг горизонтальных обложек.</summary>
    private static Color? AverageColor(byte[] bytes)
    {
        try
        {
            var small = new BitmapImage();
            using (var memory = new MemoryStream(bytes))
            {
                small.BeginInit();
                small.CacheOption = BitmapCacheOption.OnLoad;
                small.DecodePixelWidth = 8;
                small.DecodePixelHeight = 8;
                small.StreamSource = memory;
                small.EndInit();
            }
            var converted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
            converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);

            long b = 0, g = 0, r = 0;
            var count = pixels.Length / 4;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                b += pixels[i];
                g += pixels[i + 1];
                r += pixels[i + 2];
            }
            return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
        }
        catch
        {
            return null;
        }
    }

    private static CoverResult? ExtractIcon(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon == null) return null;

            var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return new CoverResult(source, Stretch.Uniform, null, true);
        }
        catch
        {
            return null;
        }
    }
}
