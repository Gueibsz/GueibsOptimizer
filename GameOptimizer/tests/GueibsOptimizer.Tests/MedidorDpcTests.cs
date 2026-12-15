using System.ComponentModel;
using System.Runtime.InteropServices;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>3.2: Medidor de DPC/ISR. Execuções geradas no teste; nenhuma sessão de rastreamento de verdade.</summary>
public sealed class MedidorDpcTests
{
    private static readonly DriverMap Map = new([
        new KernelModule(0x1000, "ntoskrnl.exe"),
        new KernelModule(0x5000, "ndis.sys"),
        new KernelModule(0x9000, "nvlddmkm.sys"),
        new KernelModule(0, "ignorado.sys")
    ]);

    [Theory]
    [InlineData(0x1000UL, "ntoskrnl.exe")]
    [InlineData(0x4FFFUL, "ntoskrnl.exe")]
    [InlineData(0x5000UL, "ndis.sys")]
    [InlineData(0x9ABCUL, "nvlddmkm.sys")]
    [InlineData(0x0FFFUL, "?")]
    public void EnderecoViraODriverComOMaiorInicioAteEle(ulong address, string expected)
    {
        Assert.Equal(expected, Map.Resolve(address));
        Assert.Equal(3, Map.Count);
        Assert.Equal("?", new DriverMap([]).Resolve(address));
    }

    [Fact]
    public void ResumoPorDriverJuntaRotinasEOrdenaPeloPiorPico()
    {
        var a = new DpcIsrAnalyzer();
        a.Add(false, 0x1100, 20);
        a.Add(false, 0x1200, 60);   // outra rotina do mesmo driver
        a.Add(true, 0x5100, 10);
        a.Add(false, 0x5200, 1500); // pico de rede acima de 1 ms
        a.Add(false, 0x9100, 300);
        var r = a.Report(Map, seconds: 10, processors: 4);

        Assert.Equal(["ndis.sys", "nvlddmkm.sys", "ntoskrnl.exe"], r.Drivers.Select(d => d.Driver));
        var nt = r.Drivers[2];
        Assert.Equal((2L, 0L, 60.0, 80.0), (nt.DpcCount, nt.IsrCount, nt.MaxDpcUs, nt.TotalUs));
        var ndis = r.Drivers[0];
        Assert.Equal((1L, 1L, 1500.0, 10.0, 1L), (ndis.DpcCount, ndis.IsrCount, ndis.MaxDpcUs, ndis.MaxIsrUs, ndis.Over1Ms));
        Assert.Equal((4L, 1L, 1500.0, 10.0), (r.DpcCount, r.IsrCount, r.HighestDpcUs, r.HighestIsrUs));
        Assert.Equal(1890 / (10 * 4 * 1e6) * 100, r.CpuPercent, 9);
        Assert.Equal(DpcVerdict.Stutter, r.Verdict);
        Assert.Equal("Pode causar engasgos: ndis.sys levou 1500 µs numa execução (acima de 1 ms).", r.Lines[0]);
        Assert.StartsWith("Maior DPC: 1500 µs. Maior ISR: 10 µs.", r.Lines[1]);
        Assert.StartsWith("Driver de rede:", r.Lines[2]);
        Assert.Equal("maior DPC 1500 µs · maior ISR 10 µs · 2 execuções · 1 acima de 1 ms", ndis.Values);
    }

    [Theory]
    [InlineData(false, 100, DpcVerdict.Good)]       // DPC no limite da Microsoft
    [InlineData(false, 101, DpcVerdict.AboveGuideline)]
    [InlineData(true, 25, DpcVerdict.Good)]         // ISR no limite da Microsoft
    [InlineData(true, 26, DpcVerdict.AboveGuideline)]
    [InlineData(false, 1000, DpcVerdict.AboveGuideline)]
    [InlineData(true, 1001, DpcVerdict.Stutter)]
    public void VereditoPelosLimites(bool isr, double us, DpcVerdict expected)
    {
        var a = new DpcIsrAnalyzer();
        a.Add(false, 0x1100, 5);
        a.Add(isr, 0x9100, us);
        Assert.Equal(expected, a.Report(Map, 10, 4).Verdict);
    }

    [Fact]
    public void BomNaoTrazDicaEAcimaDaRecomendacaoTraz()
    {
        var good = new DpcIsrAnalyzer();
        good.Add(false, 0x5100, 50);
        var r = good.Report(Map, 10, 4);
        Assert.Equal("Bom: nenhum driver passou da recomendação da Microsoft (ISR até 25 µs, DPC até 100 µs).", r.Lines[0]);
        Assert.Equal(2, r.Lines.Count);

        var above = new DpcIsrAnalyzer();
        above.Add(false, 0x9100, 400);
        var r2 = above.Report(Map, 10, 4);
        Assert.Equal("Acima da recomendação da Microsoft, sem passar de 1 ms: o maior foi nvlddmkm.sys, com 400 µs. Normalmente não dá para perceber.", r2.Lines[0]);
        Assert.StartsWith("Driver de vídeo:", r2.Lines[2]);
    }

    [Fact]
    public void LeiturasImpossiveisSaoDescartadasEAvisadas()
    {
        var a = new DpcIsrAnalyzer();
        foreach (var v in new[] { double.NaN, double.PositiveInfinity, -3, 2_000_000 }) a.Add(false, 0x1100, v);
        Assert.Equal(4, a.Discarded);
        Assert.Equal(DpcVerdict.NoData, a.Report(Map, 10, 4).Verdict);
        a.Add(false, 0x1100, 30);
        var r = a.Report(Map, 10, 4, eventsLost: 7);
        Assert.Contains("O Windows perdeu 7 eventos durante a medição (PC muito ocupado); os números podem estar incompletos.", r.Lines);
        Assert.Contains("4 leituras impossíveis foram descartadas.", r.Lines);
    }

    [Fact]
    public void SemExecucoesNaoServe()
    {
        var r = new DpcIsrAnalyzer().Report(Map, 10, 4);
        Assert.Equal(DpcVerdict.NoData, r.Verdict);
        Assert.Equal(["Nenhuma execução de DPC ou ISR foi registrada; a medição não serve. Tente de novo."], r.Lines);
        Assert.Equal(0, r.CpuPercent);
    }

    [Theory]
    [InlineData("ndis.sys", "Driver de rede:")]
    [InlineData("Netwtw10.sys", "Driver de rede:")]
    [InlineData("NVLDDMKM.SYS", "Driver de vídeo:")]
    [InlineData("stornvme.sys", "Driver de disco:")]
    [InlineData("HDAudBus.sys", "Driver de áudio:")]
    [InlineData("USBXHCI.SYS", "Driver USB:")]
    [InlineData("ACPI.sys", "Gerenciamento de energia")]
    public void DicaPeloNomeDoDriver(string driver, string start) => Assert.StartsWith(start, DpcAdvice.For(driver));

    [Theory]
    [InlineData("ntoskrnl.exe")]
    [InlineData("?")]
    [InlineData("acpiex.sys")] // nome parecido, mas é outro driver
    public void DriverSemDicaConhecida(string driver) => Assert.Null(DpcAdvice.For(driver));

    [Fact]
    public void EstruturasDoEtwTemOTamanhoDoWindowsX64()
    {
        Assert.Equal(8, IntPtr.Size);
        Assert.Equal(48, Marshal.SizeOf<DpcIsrMonitor.WNODE_HEADER>());
        Assert.Equal(120, Marshal.SizeOf<DpcIsrMonitor.EVENT_TRACE_PROPERTIES>());
        Assert.Equal(448, Marshal.SizeOf<DpcIsrMonitor.EVENT_TRACE_LOGFILEW>());
        Assert.Equal(424, (int)Marshal.OffsetOf<DpcIsrMonitor.EVENT_TRACE_LOGFILEW>(nameof(DpcIsrMonitor.EVENT_TRACE_LOGFILEW.EventRecordCallback)));
        Assert.Equal(28, (int)Marshal.OffsetOf<DpcIsrMonitor.EVENT_TRACE_LOGFILEW>(nameof(DpcIsrMonitor.EVENT_TRACE_LOGFILEW.ProcessTraceMode)));
        Assert.Equal(104, (int)Marshal.OffsetOf<DpcIsrMonitor.EVENT_TRACE_PROPERTIES>(nameof(DpcIsrMonitor.EVENT_TRACE_PROPERTIES.LoggerThreadId)));
        Assert.Equal(112, (int)Marshal.OffsetOf<DpcIsrMonitor.EVENT_TRACE_PROPERTIES>(nameof(DpcIsrMonitor.EVENT_TRACE_PROPERTIES.LogFileNameOffset)));
        Assert.Equal(112, DpcIsrMonitor.EventRecordLayout.Size);
    }

    // --- Tela ---

    private sealed class FakeMonitor : IDpcMonitor
    {
        public Func<int, IProgress<int>?, CancellationToken, Task<DpcReport>> Run { get; set; } = (_, _, _) => Task.FromResult(Sample());

        public Task<DpcReport> MeasureAsync(int seconds, IProgress<int>? progress, CancellationToken ct) => Run(seconds, progress, ct);

        public static DpcReport Sample()
        {
            var a = new DpcIsrAnalyzer();
            for (int i = 0; i < 12; i++) a.Add(false, 0x1000UL + (ulong)i * 0x1000, 10 + i);
            var map = new DriverMap(Enumerable.Range(0, 12).Select(i => new KernelModule(0x1000UL + (ulong)i * 0x1000, $"d{i}.sys")));
            return a.Report(map, 30, 4);
        }
    }

    [Fact]
    public async Task MedicaoMostraLinhasEOsDezPioresDrivers()
    {
        var vm = new DpcLatencyViewModel(new FakeMonitor(), new Logger(null));
        await vm.MeasureCommand.ExecuteAsync(null);
        Assert.False(vm.IsMeasuring);
        Assert.Equal("Medição de 30 s concluída.", vm.Status);
        Assert.Equal(10, vm.Drivers.Count);
        Assert.Equal("d11.sys", vm.Drivers[0].Driver);
        Assert.StartsWith("Bom:", vm.Lines[0]);
    }

    [Fact]
    public async Task AcessoNegadoECancelarDizemOQueAconteceu()
    {
        var monitor = new FakeMonitor { Run = (_, _, _) => throw new Win32Exception(5) };
        var vm = new DpcLatencyViewModel(monitor, new Logger(null));
        await vm.MeasureCommand.ExecuteAsync(null);
        Assert.Equal("O Windows recusou o rastreamento do kernel (acesso negado). Abra o app como administrador.", vm.Status);

        monitor.Run = async (_, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return FakeMonitor.Sample(); };
        var running = vm.MeasureCommand.ExecuteAsync(null);
        Assert.True(vm.IsMeasuring);
        vm.CancelCommand.Execute(null);
        await running;
        Assert.Equal("Medição cancelada.", vm.Status);
        Assert.Empty(vm.Drivers);
        Assert.False(vm.IsMeasuring);
    }
}

/// <summary>Textos montados pelo medidor traduzidos em en/es (mexe no idioma global: fora do paralelo).</summary>
[Collection("Localization")]
public sealed class MedidorDpcTraducaoTests
{
    [Fact]
    public void LinhasDicasEStatusEstaoTraduzidos()
    {
        var map = new DriverMap([new KernelModule(0x1000, "ndis.sys"), new KernelModule(0x9000, "acpi.sys")]);
        var lines = new List<string>();
        foreach (var us in new[] { 50.0, 400, 1500 })
        {
            var a = new DpcIsrAnalyzer();
            a.Add(false, 0x1100, us);
            a.Add(true, 0x9100, us);
            a.Add(false, 0x1100, double.NaN);
            var r = a.Report(map, 30, 4, eventsLost: 3);
            lines.AddRange(r.Lines);
            lines.AddRange(r.Drivers.Select(d => d.Values));
        }
        lines.AddRange(new DpcIsrAnalyzer().Report(map, 30, 4).Lines);
        foreach (var d in new[] { "nvlddmkm.sys", "stornvme.sys", "portcls.sys", "usbxhci.sys" }) lines.Add(DpcAdvice.For(d)!);
        lines.AddRange(["Medindo: 3 de 30 s.", "Medição de 30 s concluída.", "Não foi possível medir: StartTrace"]);
        var l = LocalizationService.Instance;
        try
        {
            foreach (var lang in new[] { "en", "es" })
            {
                l.SetLanguage(lang);
                foreach (var line in lines)
                    Assert.False(GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(LocalizationService.Tr(line)), $"{lang}: {line}");
            }
        }
        finally { l.SetLanguage(LocalizationService.Portuguese); }
    }
}
