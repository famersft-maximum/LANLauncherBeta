using System.Net.NetworkInformation;

namespace LANLauncher;

public sealed record NetSnapshot(double? PingMs, double? JitterMs, double LossPercent);

/// <summary>Раз в секунду «стучится» на сервер и считает пинг, разброс (джиттер) и потери пакетов.</summary>
public sealed class NetMonitor
{
    private CancellationTokenSource? _cts;

    /// <summary>Приходит из фонового потока.</summary>
    public event Action<NetSnapshot>? Updated;

    public void Start(string host)
    {
        Stop();
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(() => Loop(string.IsNullOrWhiteSpace(host) ? "1.1.1.1" : host.Trim(), cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    private async Task Loop(string host, CancellationToken token)
    {
        using var ping = new Ping();
        var history = new List<double?>();

        while (!token.IsCancellationRequested)
        {
            double? rtt = null;
            try
            {
                var reply = await ping.SendPingAsync(host, 1000);
                if (reply.Status == IPStatus.Success) rtt = reply.RoundtripTime;
            }
            catch
            {
                // нет сети — считаем пакет потерянным
            }

            history.Add(rtt);
            if (history.Count > 20) history.RemoveAt(0);

            var ok = history.Where(x => x.HasValue).Select(x => x!.Value).ToList();
            double? jitter = null;
            if (ok.Count >= 2)
            {
                double sum = 0;
                for (var i = 1; i < ok.Count; i++) sum += Math.Abs(ok[i] - ok[i - 1]);
                jitter = sum / (ok.Count - 1);
            }
            var loss = history.Count(x => !x.HasValue) * 100.0 / history.Count;

            Updated?.Invoke(new NetSnapshot(rtt, jitter, loss));

            try { await Task.Delay(1000, token); }
            catch (OperationCanceledException) { break; }
        }
    }
}
