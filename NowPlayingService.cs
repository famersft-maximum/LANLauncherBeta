using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace LANLauncher;

/// <summary>
/// Что сейчас играет в Windows (Spotify, Яндекс Музыка, браузеры и любой плеер с системными медиа-кнопками).
/// Позиция трека считается локально и лишь аккуратно подстраивается под данные плеера —
/// поэтому ползунок идёт плавно и не дёргается.
/// </summary>
public sealed class NowPlayingService
{
    public static NowPlayingService Instance { get; } = new();

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _started;
    private bool _forceReattach;
    private int _tick;
    private int _propGeneration;
    private int _coverHash;
    private string _trackKey = "";
    private string _coverRetryKey = "";

    // Опорная точка позиции: где был трек и в какой момент (монотонные часы)
    private TimeSpan _anchorPosition;
    private long _anchorTimestamp = Stopwatch.GetTimestamp();
    private TimeSpan _startOffset;
    private double _rate = 1.0;
    private long _ignoreReportsUntil;

    public bool HasSession { get; private set; }
    public string AppName { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public BitmapSource? Cover { get; private set; }
    /// <summary>Яркий основной цвет обложки — им подсвечивается плеер.</summary>
    public Color? CoverColor { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool HasTimeline { get; private set; }
    public TimeSpan Duration { get; private set; }
    public bool CanPlayPause { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanPrevious { get; private set; }
    public bool CanSeek { get; private set; }

    /// <summary>Изменился трек, обложка или состояние.</summary>
    public event Action? Changed;

    /// <summary>Примерно 10 раз в секунду, пока играет музыка с известной длиной.</summary>
    public event Action? Tick;

    private NowPlayingService()
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100)
        };
        _timer.Tick += OnTimer;
    }

    /// <summary>Текущая позиция трека (плавная).</summary>
    public TimeSpan Position
    {
        get
        {
            if (!HasTimeline) return TimeSpan.Zero;
            var position = _anchorPosition;
            if (IsPlaying)
            {
                var elapsed = (Stopwatch.GetTimestamp() - _anchorTimestamp) / (double)Stopwatch.Frequency;
                position += TimeSpan.FromSeconds(elapsed * _rate);
            }
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            if (position > Duration) position = Duration;
            return position;
        }
    }

    // ---------- Запуск ----------

    public void Start() => _ = StartAsync();

    private async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += (_, _) => Post(() => { _forceReattach = true; Reselect(); });
            _manager.CurrentSessionChanged += (_, _) => Post(() => { _forceReattach = true; Reselect(); });
            Reselect();
            _timer.Start();
        }
        catch
        {
            // Медиа-API недоступно (старая Windows) — виджет просто покажет «ничего не играет».
        }
    }

    public void Stop()
    {
        _timer.Stop();
        Detach();
    }

    private void Post(Action action) => _dispatcher.BeginInvoke(action);

    // ---------- Выбор источника ----------

    private static bool IsPlayingSession(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo().PlaybackStatus ==
                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch
        {
            return false;
        }
    }

    private void Reselect()
    {
        if (_manager == null) return;

        GlobalSystemMediaTransportControlsSession? best = null;
        try
        {
            var current = _manager.GetCurrentSession();
            if (current != null && IsPlayingSession(current)) best = current;

            if (best == null)
            {
                foreach (var candidate in _manager.GetSessions())
                {
                    if (IsPlayingSession(candidate)) { best = candidate; break; }
                }
            }
            best ??= current ?? _manager.GetSessions().FirstOrDefault();
        }
        catch
        {
            best = null;
        }

        var sameApp = best != null && _session != null &&
                      best.SourceAppUserModelId == _session.SourceAppUserModelId;
        if (!_forceReattach && (sameApp || (best == null && _session == null))) return;

        Attach(best);
    }

    private void Detach()
    {
        var old = _session;
        if (old == null) return;
        try
        {
            old.MediaPropertiesChanged -= OnMediaProperties;
            old.PlaybackInfoChanged -= OnPlaybackInfo;
            old.TimelinePropertiesChanged -= OnTimeline;
        }
        catch
        {
            // сессия уже закрыта
        }
        _session = null;
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        Detach();
        _forceReattach = false;

        Title = Artist = Album = "";
        Cover = null;
        CoverColor = null;
        _trackKey = "";
        HasTimeline = false;
        Duration = TimeSpan.Zero;
        _anchorPosition = TimeSpan.Zero;
        _anchorTimestamp = Stopwatch.GetTimestamp();
        IsPlaying = false;
        CanPlayPause = CanNext = CanPrevious = CanSeek = false;

        _session = session;
        HasSession = session != null;

        if (session == null)
        {
            AppName = "";
            Changed?.Invoke();
            return;
        }

        AppName = FriendlyName(session.SourceAppUserModelId);
        session.MediaPropertiesChanged += OnMediaProperties;
        session.PlaybackInfoChanged += OnPlaybackInfo;
        session.TimelinePropertiesChanged += OnTimeline;

        RefreshPlayback();
        RefreshTimeline(force: true, fromEvent: true);
        _ = RefreshPropertiesAsync();
    }

    // ---------- События плеера ----------

    private void OnMediaProperties(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        Post(() => { if (ReferenceEquals(sender, _session)) _ = RefreshPropertiesAsync(); });

    private void OnPlaybackInfo(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        Post(() => { if (ReferenceEquals(sender, _session)) RefreshPlayback(); });

    private void OnTimeline(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) =>
        Post(() => { if (ReferenceEquals(sender, _session)) RefreshTimeline(force: false, fromEvent: true); });

    // ---------- Чтение состояния ----------

    private void RefreshPlayback()
    {
        var session = _session;
        if (session == null) return;

        try
        {
            var info = session.GetPlaybackInfo();
            var playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var controls = info.Controls;
            CanPlayPause = controls.IsPlayPauseToggleEnabled || controls.IsPlayEnabled || controls.IsPauseEnabled;
            CanNext = controls.IsNextEnabled;
            CanPrevious = controls.IsPreviousEnabled;
            CanSeek = controls.IsPlaybackPositionEnabled;

            var rate = info.PlaybackRate;
            _rate = rate is > 0.1 and < 4.0 ? rate.Value : 1.0;

            if (playing != IsPlaying)
            {
                // Фиксируем текущую позицию и дальше считаем от неё: при паузе позиция замирает,
                // при продолжении идёт с того же места (без скачка).
                var position = Position;
                IsPlaying = playing;
                _anchorPosition = position;
                _anchorTimestamp = Stopwatch.GetTimestamp();
            }
        }
        catch
        {
            _forceReattach = true;
        }
        Changed?.Invoke();
    }

    private void RefreshTimeline(bool force, bool fromEvent)
    {
        var session = _session;
        if (session == null) return;

        try
        {
            var timeline = session.GetTimelineProperties();
            var start = timeline.StartTime;
            var duration = timeline.EndTime - start;

            if (duration < TimeSpan.FromSeconds(1) || duration > TimeSpan.FromHours(48))
            {
                if (HasTimeline)
                {
                    HasTimeline = false;
                    Duration = TimeSpan.Zero;
                    Changed?.Invoke();
                }
                return;
            }

            var hadTimeline = HasTimeline;
            var durationChanged = duration != Duration;
            _startOffset = start;
            HasTimeline = true;
            Duration = duration;

            // Сразу после перемотки из лаунчера не верим старым данным плеера
            if (!force && Stopwatch.GetTimestamp() < _ignoreReportsUntil)
            {
                if (!hadTimeline || durationChanged) Changed?.Invoke();
                return;
            }

            var reported = timeline.Position - start;
            var clockIsReliable = false;
            if (IsPlaying)
            {
                var age = DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
                if (age >= TimeSpan.Zero && age < TimeSpan.FromHours(12))
                {
                    reported += TimeSpan.FromTicks((long)(age.Ticks * _rate));
                    clockIsReliable = true;
                }
            }
            else
            {
                clockIsReliable = true;
            }
            reported = Clamp(reported, TimeSpan.Zero, duration);

            // Периодический опрос корректирует позицию только если время обновления данных достоверно
            var mayCorrect = fromEvent || clockIsReliable;
            if (mayCorrect)
            {
                var drift = Math.Abs((reported - Position).TotalSeconds);
                var threshold = IsPlaying ? 1.5 : 0.25;
                if (force || !hadTimeline || drift > threshold)
                {
                    _anchorPosition = reported;
                    _anchorTimestamp = Stopwatch.GetTimestamp();
                }
            }

            if (!hadTimeline || durationChanged) Changed?.Invoke();
        }
        catch
        {
            _forceReattach = true;
        }
    }

    private async Task RefreshPropertiesAsync()
    {
        var session = _session;
        if (session == null) return;
        var generation = ++_propGeneration;

        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (props == null || generation != _propGeneration || !ReferenceEquals(session, _session)) return;

            var title = props.Title ?? "";
            var artist = props.Artist ?? "";
            if (string.IsNullOrWhiteSpace(artist)) artist = props.AlbumArtist ?? "";
            var album = props.AlbumTitle ?? "";

            var key = title + "\u001f" + artist + "\u001f" + album;
            var trackChanged = key != _trackKey;
            if (trackChanged)
            {
                _trackKey = key;
                _coverHash = 0;
                Cover = null;
                CoverColor = null;
                _anchorPosition = TimeSpan.Zero;
                _anchorTimestamp = Stopwatch.GetTimestamp();
            }

            Title = title;
            Artist = artist;
            Album = album;

            if (trackChanged)
            {
                RefreshTimeline(force: true, fromEvent: true);
                // Новый трек не может начинаться с конца: так отсекаем устаревшую позицию прошлого трека
                if (HasTimeline && Duration - Position < TimeSpan.FromSeconds(1))
                {
                    _anchorPosition = TimeSpan.Zero;
                    _anchorTimestamp = Stopwatch.GetTimestamp();
                }
            }
            Changed?.Invoke();

            if (props.Thumbnail != null)
                await UpdateCoverAsync(session, key, generation, props.Thumbnail, settle: trackChanged);

            if (Cover == null) ScheduleCoverRetry(session, key);
            ScheduleCoverVerify(session, key);
        }
        catch
        {
            // плеер закрылся посреди запроса
        }
    }


    private static string KeyOf(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        var artist = props.Artist ?? "";
        if (string.IsNullOrWhiteSpace(artist)) artist = props.AlbumArtist ?? "";
        return (props.Title ?? "") + "\u001f" + artist + "\u001f" + (props.AlbumTitle ?? "");
    }

    /// <summary>
    /// Обложка для текущего трека. При быстром переключении плееры (особенно Spotify) ещё некоторое время отдают
    /// картинку прошлого трека, поэтому после смены трека ждём и читаем свойства заново, а устаревшие ответы отбрасываем.
    /// </summary>
    private async Task UpdateCoverAsync(GlobalSystemMediaTransportControlsSession session, string key, int generation,
        IRandomAccessStreamReference thumbnail, bool settle)
    {
        bool Stale() => generation != _propGeneration || _trackKey != key || !ReferenceEquals(session, _session);

        if (settle)
        {
            await Task.Delay(450);
            if (Stale()) return;

            var fresh = await session.TryGetMediaPropertiesAsync();
            if (fresh == null || Stale() || KeyOf(fresh) != key) return;
            if (fresh.Thumbnail != null) thumbnail = fresh.Thumbnail;
        }

        var (cover, hash) = await LoadCoverAsync(thumbnail);
        if (cover == null || Stale()) return;
        if (Cover != null && hash == _coverHash) return;

        Cover = cover;
        _coverHash = hash;
        CoverColor = ComputeAccent(cover);
        Changed?.Invoke();
    }

    /// <summary>Через секунду и три после смены трека сверяем обложку ещё раз: если плеер её обновил, показываем новую.</summary>
    private async void ScheduleCoverVerify(GlobalSystemMediaTransportControlsSession session, string key)
    {
        try
        {
            foreach (var delay in new[] { 1200, 3000 })
            {
                await Task.Delay(delay);
                if (_trackKey != key || !ReferenceEquals(session, _session)) return;

                var props = await session.TryGetMediaPropertiesAsync();
                if (props?.Thumbnail == null || KeyOf(props) != key || _trackKey != key) continue;

                var (cover, hash) = await LoadCoverAsync(props.Thumbnail);
                if (cover == null || _trackKey != key || !ReferenceEquals(session, _session)) continue;
                if (Cover != null && hash == _coverHash) continue;

                Cover = cover;
                _coverHash = hash;
                CoverColor = ComputeAccent(cover);
                Changed?.Invoke();
            }
        }
        catch
        {
            // плеер закрылся
        }
    }

    /// <summary>Некоторые плееры отдают обложку с задержкой — пробуем ещё пару раз.</summary>
    private async void ScheduleCoverRetry(GlobalSystemMediaTransportControlsSession session, string key)
    {
        if (_coverRetryKey == key) return;
        _coverRetryKey = key;

        try
        {
            foreach (var delay in new[] { 800, 2500 })
            {
                await Task.Delay(delay);
                if (_trackKey != key || !ReferenceEquals(session, _session) || Cover != null) return;
                await RefreshPropertiesAsync();
            }
        }
        catch
        {
            // не критично
        }
    }

    /// <summary>Основной цвет обложки: насыщенные пиксели весят больше, поэтому цвет получается «живым», а не серым.</summary>
    private static Color? ComputeAccent(BitmapSource source)
    {
        try
        {
            var scale = 12.0 / Math.Max(1, source.PixelWidth);
            var small = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            var converted = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            var width = converted.PixelWidth;
            var height = converted.PixelHeight;
            var pixels = new byte[width * height * 4];
            converted.CopyPixels(pixels, width * 4, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                double pb = pixels[i], pg = pixels[i + 1], pr = pixels[i + 2];
                var max = Math.Max(pr, Math.Max(pg, pb));
                var min = Math.Min(pr, Math.Min(pg, pb));
                var saturation = max <= 0 ? 0 : (max - min) / max;
                var weight = 0.15 + saturation * saturation * 2.5 + max / 255.0 * 0.3;
                r += pr * weight;
                g += pg * weight;
                b += pb * weight;
                total += weight;
            }
            if (total <= 0) return null;

            var average = Color.FromRgb((byte)(r / total), (byte)(g / total), (byte)(b / total));
            var (hue, sat, val) = ColorMath.ToHsv(average);
            return ColorMath.FromHsv(hue, Math.Min(1, sat * 1.2 + 0.08), Math.Clamp(val, 0.45, 0.95));
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(BitmapSource? Image, int Hash)> LoadCoverAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 20_000_000) return (null, 0);

            var bytes = new byte[stream.Size];
            using (var reader = new DataReader(stream.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }

            var bitmap = new BitmapImage();
            using (var memory = new MemoryStream(bytes))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 640;
                bitmap.StreamSource = memory;
                bitmap.EndInit();
            }
            bitmap.Freeze();

            var hash = bytes.Length;
            for (var i = 0; i < bytes.Length; i += 61) hash = hash * 31 + bytes[i];
            return (bitmap, hash);
        }
        catch
        {
            return (null, 0);
        }
    }

    // ---------- Таймер ----------

    private void OnTimer(object? sender, EventArgs e)
    {
        _tick++;
        if (_tick % 10 == 0) Reselect();
        if (_tick % 20 == 0 && HasSession && IsPlaying) RefreshTimeline(force: false, fromEvent: false);
        if (HasSession && IsPlaying && HasTimeline) Tick?.Invoke();
    }

    // ---------- Управление ----------

    public async Task TogglePlayPauseAsync()
    {
        try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { /* ignore */ }
    }

    public async Task NextAsync()
    {
        try { if (_session != null) await _session.TrySkipNextAsync(); } catch { /* ignore */ }
    }

    public async Task PreviousAsync()
    {
        try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { /* ignore */ }
    }

    public async Task SeekAsync(TimeSpan target)
    {
        var session = _session;
        if (session == null || !HasTimeline) return;

        target = Clamp(target, TimeSpan.Zero, Duration);

        // Показываем новую позицию сразу и ненадолго игнорируем «старые» данные плеера
        _anchorPosition = target;
        _anchorTimestamp = Stopwatch.GetTimestamp();
        _ignoreReportsUntil = Stopwatch.GetTimestamp() + (long)(1.5 * Stopwatch.Frequency);
        Tick?.Invoke();

        try { await session.TryChangePlaybackPositionAsync((target + _startOffset).Ticks); }
        catch { /* плеер не поддерживает перемотку */ }
    }

    // ---------- Вспомогательное ----------

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;

    private static string FriendlyName(string? appId)
    {
        var id = (appId ?? "").ToLowerInvariant();
        if (id.Contains("spotify")) return "Spotify";
        if (id.Contains("yandex") || id.Contains("яндекс")) return "Яндекс Музыка";
        if (id.Contains("msedge")) return "Microsoft Edge";
        if (id.Contains("chrome")) return "Google Chrome";
        if (id.Contains("firefox")) return "Firefox";
        if (id.Contains("opera")) return "Opera";
        if (id.Contains("brave")) return "Brave";
        if (id.Contains("vlc")) return "VLC";
        if (id.Contains("aimp")) return "AIMP";
        if (id.Contains("foobar")) return "foobar2000";
        if (id.Contains("apple") || id.Contains("itunes")) return "Apple Music";
        if (id.Contains("tidal")) return "TIDAL";
        if (id.Contains("deezer")) return "Deezer";
        if (id.Contains("zunemusic") || id.Contains("media.player")) return "Медиаплеер";

        var name = (appId ?? "").Split('!')[0];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return string.IsNullOrWhiteSpace(name) ? "Плеер" : name;
    }
}
