using System.Net.NetworkInformation;

namespace GueibsOptimizer.Services;

/// <summary>Bytes recebidos e enviados por um adaptador desde que ele foi ligado.</summary>
public sealed record AdapterCounters(string Id, long Received, long Sent);

/// <summary>
/// Velocidade de download e upload ao vivo, pela diferença dos contadores dos adaptadores entre duas leituras
/// (API do .NET, sem driver). Mostra o adaptador mais usado em cada sentido: somar todos contaria duas vezes o
/// tráfego que passa por um adaptador virtual (Hyper-V, VPN) e pelo físico ao mesmo tempo.
/// </summary>
public sealed class NetworkRateSampler(Func<IReadOnlyList<AdapterCounters>>? read = null)
{
    private readonly Func<IReadOnlyList<AdapterCounters>> _read = read ?? ReadAdapters;
    private Dictionary<string, AdapterCounters>? _previous;
    private DateTime _previousAt;

    /// <summary>Mbps de download e upload desde a leitura anterior; null na primeira leitura ou se o tempo não andou.</summary>
    public (double DownMbps, double UpMbps)? Sample(DateTime now)
    {
        IReadOnlyList<AdapterCounters> current;
        try { current = _read(); }
        catch (NetworkInformationException) { return null; }

        var previous = _previous;
        var previousAt = _previousAt;
        _previous = current.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        _previousAt = now;
        if (previous is null) return null;
        return Rates(previous, current, (now - previousAt).TotalSeconds);
    }

    /// <summary>
    /// Cálculo puro. Adaptador que sumiu ou apareceu entre as leituras fica de fora, e contador que voltou para trás
    /// (adaptador religado) conta como zero, nunca como velocidade negativa ou gigante.
    /// </summary>
    public static (double DownMbps, double UpMbps)? Rates(IReadOnlyDictionary<string, AdapterCounters> previous, IReadOnlyList<AdapterCounters> current, double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return null;
        double down = 0, up = 0;
        foreach (var c in current)
        {
            if (!previous.TryGetValue(c.Id, out var p)) continue;
            down = Math.Max(down, Math.Max(0, c.Received - p.Received) * 8 / 1_000_000.0 / seconds);
            up = Math.Max(up, Math.Max(0, c.Sent - p.Sent) * 8 / 1_000_000.0 / seconds);
        }
        return (down, up);
    }

    private static IReadOnlyList<AdapterCounters> ReadAdapters()
    {
        var list = new List<AdapterCounters>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try
            {
                var s = nic.GetIPStatistics();
                list.Add(new AdapterCounters(nic.Id, s.BytesReceived, s.BytesSent));
            }
            catch (NetworkInformationException) { }
            catch (PlatformNotSupportedException) { }
        }
        return list;
    }
}
