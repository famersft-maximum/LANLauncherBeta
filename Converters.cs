using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace LANLauncher;

/// <summary>Кэш обложек: картинки скачиваются в фоне один раз.</summary>
public static class ImageCache
{
    private static readonly Dictionary<string, BitmapImage> Cache = new();

    public static BitmapImage? Get(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (Cache.TryGetValue(url, out var cached)) return cached;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(url, UriKind.Absolute);
            bitmap.DecodePixelWidth = 420;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.DownloadFailed += (_, _) => Cache.Remove(url);
            Cache[url] = bitmap;
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Адрес картинки → изображение (для ImageBrush на плитках).</summary>
public sealed class UrlToImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string url ? ImageCache.Get(url) : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
