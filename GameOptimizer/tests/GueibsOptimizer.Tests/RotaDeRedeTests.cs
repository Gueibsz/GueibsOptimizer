using System.Net.NetworkInformation;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests;

/// <summary>Rota até o destino (traceroute) com sondas falsas: nenhum pacote sai do PC.</summary>
[Collection("Localization")]
public class RotaDeRedeTests
{
    /// <summary>Rede falsa: roteador por salto (null = não responde) e o destino no último.</summary>
    private static Func<int, CancellationToken, Task<ProbeReply>> Network(string?[] routers, string destination, Func<int, int, bool>? drop = null)
    {
        var sent = new Dictionary<int, int>();
        return (ttl, _) =>
        {
            sent[ttl] = sent.GetValueOrDefault(ttl) + 1;
            if (drop?.Invoke(ttl, sent[ttl]) == true) return Task.FromResult(new ProbeReply(IPStatus.TimedOut, null, double.NaN));
            if (ttl > routers.Length) return Task.FromResult(new ProbeReply(IPStatus.Success, destination, 10 + ttl));
            return Task.FromResult(routers[ttl - 1] is { } r
                ? new ProbeReply(IPStatus.TtlExpired, r, ttl * 2.0)
                : new ProbeReply(IPStatus.TimedOut, null, double.NaN));
        };
    }

    [Fact]
    public async Task ParaQuandoODestinoResponde()
    {
        var seen = new List<RouteHop>();
        var hops = await NetworkTestService.TraceRouteAsync("1.1.1.1", Network(["192.168.0.1", null, "10.0.0.1"], "1.1.1.1"), seen.Add);
        Assert.Equal(4, hops.Count);
        Assert.Equal(hops, seen);
        Assert.Equal(["192.168.0.1", null, "10.0.0.1", "1.1.1.1"], hops.Select(h => h.Address));
        Assert.True(hops[^1].IsDestination);
        Assert.All(hops, h => Assert.Equal(NetworkTestService.ProbesPerHop, h.Sent));
        Assert.Equal(100, hops[1].LossPercent);
        Assert.Null(hops[1].AvgMs);
        Assert.Equal(2.0, hops[0].AvgMs);
    }

    [Fact]
    public async Task PerdaParcialEMedidaPorSalto()
    {
        // No salto 2, a 1ª sonda de cada três se perde.
        var hops = await NetworkTestService.TraceRouteAsync("x", Network(["a", "b"], "x", (ttl, n) => ttl == 2 && n == 1));
        Assert.Equal(2, hops[1].Received);
        Assert.Equal(100.0 / 3, hops[1].LossPercent, 6);
    }

    [Fact]
    public async Task DesisteDepoisDeCincoSaltosSemResposta()
    {
        var hops = await NetworkTestService.TraceRouteAsync("x", Network(["a", null, null, null, null, null, null, null], "x"));
        Assert.Equal(1 + NetworkTestService.MaxSilentHops, hops.Count);
        Assert.False(hops[^1].IsDestination);
    }

    [Fact]
    public async Task NuncaPassaDeTrintaSaltos()
    {
        var routers = Enumerable.Range(1, 40).Select(i => (string?)$"10.0.{i}.1").ToArray();
        var hops = await NetworkTestService.TraceRouteAsync("x", Network(routers, "x"));
        Assert.Equal(NetworkTestService.MaxHops, hops.Count);
    }

    [Fact]
    public async Task CancelarPara()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NetworkTestService.TraceRouteAsync("x", Network(["a"], "x"), null, cts.Token));
    }

    [Theory]
    [InlineData(LocalizationService.English, "Hop 3: 10.0.0.1 · 7 ms · loss 33%", "Hop 2: no response")]
    [InlineData(LocalizationService.Spanish, "Salto 3: 10.0.0.1 · 7 ms · pérdida 33%", "Salto 2: sin respuesta")]
    public void ResumoDoSaltoTraduzido(string lang, string ok, string silent)
    {
        var l = LocalizationService.Instance;
        l.SetLanguage(lang);
        try
        {
            Assert.Equal(ok, l.T(new RouteHop(3, "10.0.0.1", 3, 2, 7.2, false).Summary));
            Assert.Equal(silent, l.T(new RouteHop(2, null, 3, 0, null, false).Summary));
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
