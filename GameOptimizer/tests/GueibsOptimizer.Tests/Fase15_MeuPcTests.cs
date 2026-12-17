using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>Fase 15: página Meu PC em cards. Só lógica pura e ViewModels com dados falsos; nenhum hardware real.</summary>
public class Fase15_MeuPcTests
{
    // ---------- Formatadores ----------

    [Theory]
    [InlineData(512d * 1024 * 1024, "512 MB")]
    [InlineData(8d * 1024 * 1024 * 1024, "8 GB")]
    [InlineData(17179869184d * 1.5, "24 GB")]
    [InlineData(2d * 1024 * 1024 * 1024 * 1024, "2 TB")]
    [InlineData(-1d, "—")]
    [InlineData(double.NaN, "—")]
    public void BytesEmGbOuMb(double bytes, string expected) => Assert.Equal(expected, MyPcFormat.Bytes(bytes));

    [Theory]
    [InlineData(4350d, "4.35 GHz")]
    [InlineData(800d, "800 MHz")]
    [InlineData(1000d, "1.00 GHz")]
    [InlineData(0d, "—")]
    [InlineData(double.PositiveInfinity, "—")]
    public void ClockEmMhzOuGhz(double mhz, string expected) => Assert.Equal(expected, MyPcFormat.Clock(mhz));

    [Fact]
    public void ClockNuloViraTraco() => Assert.Equal("—", MyPcFormat.Clock(null));

    [Fact]
    public void HzSemValorViraTraco()
    {
        Assert.Equal("144 Hz", MyPcFormat.Hz(144));
        Assert.Equal("—", MyPcFormat.Hz(0));
    }

    [Theory]
    [InlineData(1920, 1080, "Full HD")]
    [InlineData(2560, 1440, "QHD")]
    [InlineData(3840, 2160, "4K UHD")]
    [InlineData(1366, 768, "HD")]
    [InlineData(1280, 720, "HD")]
    [InlineData(3440, 1440, "QHD ultrawide")]
    [InlineData(1024, 768, null)]
    public void NomeDoFormatoPelaResolucao(int w, int h, string? expected) => Assert.Equal(expected, MyPcFormat.ResolutionName(w, h));

    // ---------- DDR pelo SMBIOSMemoryType ----------

    [Theory]
    [InlineData(24, "DDR3")]
    [InlineData(26, "DDR4")]
    [InlineData(34, "DDR5")]
    [InlineData(30, "LPDDR4")]
    [InlineData(35, "LPDDR5")]
    [InlineData(0, null)]
    [InlineData(2, null)]
    public void TipoDeMemoriaPeloSmbios(int code, string? expected) => Assert.Equal(expected, MyPcFormat.MemoryType(code));

    // ---------- Multiplicador estimado ----------

    [Theory]
    [InlineData(4300d, 100, 43d)]
    [InlineData(4300d, 0, 43d)]      // ExtClock não informado: 100 MHz
    [InlineData(4300d, 1000, 43d)]   // fora de 50..200: 100 MHz
    [InlineData(3333d, 133, 25.1d)]
    public void MultiplicadorEstimado(double clock, int ext, double expected) =>
        Assert.Equal(expected, MyPcFormat.EstimatedMultiplier(clock, ext));

    [Fact]
    public void MultiplicadorSemClockFicaNulo()
    {
        Assert.Null(MyPcFormat.EstimatedMultiplier(null, 100));
        Assert.Null(MyPcFormat.EstimatedMultiplier(double.NaN, 100));
        Assert.Null(MyPcFormat.EstimatedMultiplier(0, 100));
    }

    [Fact]
    public void NucleosPeESoEmProcessadorHibrido()
    {
        Assert.Equal((6, 8), MyPcFormat.HybridCores([1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Null(MyPcFormat.HybridCores([0, 0, 0, 0]));
        Assert.Null(MyPcFormat.HybridCores([]));
    }

    [Fact]
    public void UsadoDeTotal()
    {
        var u = MyPcFormat.UsedOf(4d * 1024 * 1024 * 1024, 16d * 1024 * 1024 * 1024);
        Assert.NotNull(u);
        Assert.Equal("4 GB usados de 16 GB", u!.Value.Text);
        Assert.Equal(25, u.Value.Percent, 3);
        Assert.Null(MyPcFormat.UsedOf(1, 0));
        Assert.Null(MyPcFormat.UsedOf(double.NaN, 10));
    }

    // ---------- Buffer circular do gráfico de 60 s ----------

    [Fact]
    public void BufferCircularGuardaSoOsUltimos()
    {
        var ring = new SampleRing(3);
        foreach (var v in new double[] { 1, 2, 3, 4, 5 }) ring.Add(v);
        Assert.Equal(3, ring.Count);
        Assert.Equal(new double[] { 3, 4, 5 }, ring.ToArray());
    }

    [Fact]
    public void BufferCircularIgnoraValorInvalidoEAceitaLimpar()
    {
        var ring = new SampleRing(60);
        ring.Add(double.NaN);
        ring.Add(double.PositiveInfinity);
        Assert.Equal(0, ring.Count);
        for (int i = 0; i < 200; i++) ring.Add(i);
        Assert.Equal(60, ring.Count);
        Assert.Equal(140, ring.ToArray()[0]);
        Assert.Equal(199, ring.ToArray()[^1]);
        ring.Clear();
        Assert.Empty(ring.ToArray());
    }

    // ---------- Anéis com valor nulo ----------

    [Fact]
    public void AnelSemSensorMostraTracoENuncaZero()
    {
        var ring = new LiveRing("temp.", RingKind.Temperature);
        ring.Set((float?)null);
        Assert.Equal("—", ring.Text);
        Assert.False(ring.HasValue);
        Assert.Equal(0, ring.Fraction);
        Assert.Equal("sensor não disponível", ring.Hint);
        ring.Set(float.NaN);
        Assert.Equal("—", ring.Text);
    }

    [Fact]
    public void AnelVoltaParaTracoQuandoOSensorSome()
    {
        var ring = new LiveRing("uso", RingKind.Percent);
        ring.Set(42f);
        Assert.Equal("42%", ring.Text);
        Assert.True(ring.HasValue);
        ring.Set((float?)null);
        Assert.Equal("—", ring.Text);
        Assert.False(ring.HasValue);
    }

    [Fact]
    public void AnelDeTemperaturaSemReferenciaNaoTemCorDeAlerta()
    {
        var ring = new LiveRing("temp.", RingKind.Temperature) { Bands = new ThermalBands(15, 5) };
        ring.Set(99f);
        Assert.Equal(ThermalLevel.NoReference, ring.Level);
        ring.LimitC = 100;
        ring.Set(99f);
        Assert.Equal(ThermalLevel.Danger, ring.Level);
        ring.Set(60f);
        Assert.Equal(ThermalLevel.Ideal, ring.Level);
    }

    [Fact]
    public void AnelDeClockUsaOMaiorLidoComoEscala()
    {
        var ring = new LiveRing("clock", RingKind.Clock);
        ring.Set(4000f);
        Assert.Equal(1, ring.Fraction, 3);
        ring.Set(2000f);
        Assert.Equal(0.5, ring.Fraction, 3);
        Assert.Equal("2.00 GHz", ring.Text);
    }

    // ---------- ViewModel com sensores falsos ----------

    private static SystemSummary Summary(int modules = 2, int smbios = 26) => new(
        new CpuInfo("CPU Teste 8 Núcleos", 8, 16, 3600),
        [new GpuInfo("NVIDIA GeForce RTX 4070", "1.0", "2026-01-01", 8UL * 1024 * 1024 * 1024),
         new GpuInfo("Intel(R) UHD Graphics 770", "1.0", "2026-01-01", 128UL * 1024 * 1024)],
        Enumerable.Range(0, modules).Select(i => new MemoryModule($"DIMM {i}", $"BANK {i}", 8UL * 1024 * 1024 * 1024, 3200, 2133, "X", "Y", smbios)).ToList(),
        "Placa", "BIOS", [], [new VolumeInfo("C:\\", "", 100UL * 1024 * 1024 * 1024, 25UL * 1024 * 1024 * 1024)], "Windows 11",
        [new MonitorMode("\\\\.\\DISPLAY1", 1920, 1080, 60, 144, true)]);

    private static MyPcExtras Extras() => new("UEFI", true, "2.0 (ativado)", "x64", 100, (6, 8),
        [new MyPcDisk("Disco Teste", "SSD NVMe", 1000UL * 1000 * 1000 * 1000, "Saudável")],
        [new MyPcMonitor("\\\\.\\DISPLAY1", 1920, 1080, 60, 144, true, 125, "NVIDIA GeForce RTX 4070")]);

    private static HardwareSnapshot Snapshot(float? cpuLoad, float? gpuTemp) => new(DateTime.Now,
    [
        new HardwareGroup("CPU Teste 8 Núcleos", HardwareKind.Cpu,
        [
            new("CPU Teste 8 Núcleos", HardwareKind.Cpu, "CPU Total", "Load", cpuLoad),
            new("CPU Teste 8 Núcleos", HardwareKind.Cpu, "Core (Tctl/Tdie)", "Temperature", null),
            new("CPU Teste 8 Núcleos", HardwareKind.Cpu, "Core #1", "Clock", 4300f)
        ]),
        new HardwareGroup("NVIDIA GeForce RTX 4070", HardwareKind.Gpu,
        [
            new("NVIDIA GeForce RTX 4070", HardwareKind.Gpu, "GPU Core", "Load", 30f),
            new("NVIDIA GeForce RTX 4070", HardwareKind.Gpu, "GPU Core", "Temperature", gpuTemp)
        ])
    ]);

    [Fact]
    public void CardsMontadosComDadosFalsos()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(), null, Extras());
        Assert.All(vm.Cards, c => Assert.True(c.IsReady, c.Title));
        Assert.Equal("1/2", vm.Gpu.Position);
        Assert.Contains("ligada ao monitor principal", vm.Gpu.Current!.Subtitle);
        Assert.Equal("Dedicada · ligada ao monitor principal", vm.Gpu.Current.Subtitle);
        vm.Gpu.NextCommand.Execute(null);
        Assert.Equal("Integrada", vm.Gpu.Current!.Subtitle);
        Assert.Equal("2/2", vm.Gpu.Position);
        Assert.Contains(vm.Cpu.Current!.Lines, l => l.Label == "Núcleos de desempenho / eficiência" && l.Value == "6P + 8E");
        Assert.Contains(vm.Board.Current!.Lines, l => l.Label == "Secure Boot" && l.Value == "ativado");
        Assert.Contains(vm.Board.Current!.Lines, l => l.Label == "Modelo" && l.Value == "não informado pelo fabricante");
    }

    [Fact]
    public void MemoriaMostraTipoPentesEAvisoDeVelocidade()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(modules: 2), null, Extras());
        var page = vm.Memory.Current!;
        Assert.Equal("16 GB DDR4", page.Name);
        Assert.Equal(2, page.StickList.Count);
        Assert.Contains(page.Lines, l => l.Label == "Velocidade configurada" && l.Value == "2133 MT/s");
        Assert.Contains("XMP/EXPO", page.Notice);
        Assert.Contains(page.Lines, l => l.Label == "Canais" && l.Value.Contains("estimativa"));
    }

    [Fact]
    public void MemoriaComTipoDesconhecidoNaoInventaDdr()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(modules: 1, smbios: 0), null, Extras());
        Assert.Equal("8 GB", vm.Memory.Current!.Name);
        Assert.Contains(vm.Memory.Current.Lines, l => l.Label == "Tipo" && l.Value == "tipo não informado");
        Assert.Equal("canal único (1 pente)", MyPcViewModel.ChannelText(Summary(modules: 1).Memory));
    }

    [Fact]
    public void MonitorAbaixoDoMaximoGanhaAvisoInformativo()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(), null, Extras());
        var page = vm.Monitor.Current!;
        Assert.Equal("Full HD · 1920 × 1080", page.Subtitle);
        Assert.Contains("144 Hz", page.Notice);
        Assert.Contains(page.Lines, l => l.Label == "Escala" && l.Value == "125%");
    }

    [Fact]
    public void ArmazenamentoMostraDiscoEUnidadeComPorcentagem()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(), null, Extras());
        Assert.Equal(2, vm.Storage.Pages.Count);
        Assert.Equal("SSD NVMe", vm.Storage.Pages[0].Subtitle);
        Assert.Contains(vm.Storage.Pages[0].Lines, l => l.Value == "Saudável");
        Assert.Contains(vm.Storage.Pages[1].Lines, l => l.Label == "C:" && l.Value == "25 GB livres de 100 GB (75% usado)");
    }

    [Fact]
    public void LeituraAoVivoPreencheAneisEDeixaTracoSemSensor()
    {
        var vm = new MyPcViewModel();
        vm.Load(Summary(), null, Extras());
        vm.OnSnapshot(Snapshot(cpuLoad: 50f, gpuTemp: null));
        var cpu = vm.Cpu.Current!;
        Assert.Equal("50%", cpu.Rings[0].Text);
        Assert.Equal("4.30 GHz", cpu.Rings[2].Text);
        Assert.Equal("—", cpu.Rings[3].Text); // sem sensor de consumo
        Assert.Contains(cpu.Lines, l => l.Label == "Multiplicador (estimado)" && l.Value.StartsWith("43×"));
        Assert.Single(cpu.HistoryValues!);
        var gpu = vm.Gpu.Pages[0];
        Assert.Equal("30%", gpu.Rings[0].Text);
        Assert.Equal("—", gpu.Rings[1].Text);
        // A integrada não tem grupo de sensores: tudo traço, nenhum zero.
        Assert.All(vm.Gpu.Pages[1].Rings, r => Assert.Equal("—", r.Text));
    }

    [Fact]
    public void FalhaNumCardNaoDerrubaOsOutros()
    {
        var vm = new MyPcViewModel();
        var semCpu = Summary() with { Cpu = null, Memory = [] };
        vm.Load(semCpu, null, MyPcExtras.Empty);
        Assert.True(vm.Cpu.IsUnavailable);
        Assert.True(vm.Memory.IsUnavailable);
        Assert.True(vm.Monitor.IsUnavailable); // nenhum monitor lido
        Assert.True(vm.Gpu.IsReady);
        Assert.True(vm.Board.IsReady);
        Assert.StartsWith("Indisponível: ", vm.Cpu.StatusText);
    }

    [Fact]
    public void GpuCasaNomeDoWmiComNomeDoSensor()
    {
        Assert.True(GpuLive.SameDevice("NVIDIA GeForce RTX 4070", "NVIDIA GeForce RTX 4070"));
        Assert.True(GpuLive.SameDevice("Intel(R) UHD Graphics 770", "Intel UHD Graphics 770"));
        Assert.False(GpuLive.SameDevice("AMD Radeon RX 7800 XT", "NVIDIA GeForce RTX 4070"));
        Assert.False(GpuLive.SameDevice("", "x"));
    }

    [Theory]
    [InlineData(4, 17, "SSD NVMe")]
    [InlineData(4, 11, "SSD SATA")]
    [InlineData(3, 11, "HDD")]
    [InlineData(0, 7, "tipo não informado")]
    public void TipoDoDisco(int media, int bus, string expected) => Assert.Equal(expected, MyPcReader.DiskKind(media, bus));

    // ---------- Relatório ----------

    private static PcDetails Details() => new(Summary(), "Fab", "LGA", 3600, "ativada", [], "Fab", "Mod", "1.0", "SERIAL-PLACA-123",
        "BIOS 1", "2026-01-01", "SERIAL-BIOS-456", "Z790", new SlotSummary(4, 2, 2, 0, []),
        [new DiskDetail("Disco Teste", "SSD", 1UL << 40, "Saudável", "SERIAL-DISCO-789")], ["SERIAL-PENTE-1"]);

    [Theory]
    [InlineData("txt")]
    [InlineData("html")]
    [InlineData("json")]
    public void RelatorioPorPadraoNaoTemIdentificadores(string format)
    {
        var sections = MyPcReport.Augment(PcDetailsLogic.Sections(Details()), Extras());
        string text = MyPcReport.Render(sections, format, includeIdentifiers: false, DateTime.Now);
        foreach (var secret in new[] { "SERIAL-PLACA-123", "SERIAL-BIOS-456", "SERIAL-DISCO-789", "SERIAL-PENTE-1" })
            Assert.DoesNotContain(secret, text);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        Assert.Matches("Secure Boot", text);
        string withIds = MyPcReport.Render(sections, format, includeIdentifiers: true, DateTime.Now);
        Assert.Contains("SERIAL-PLACA-123", withIds);
    }

    [Theory]
    [InlineData(@"C:\x\r.html", "html")]
    [InlineData(@"C:\x\r.HTM", "html")]
    [InlineData(@"C:\x\r.json", "json")]
    [InlineData(@"C:\x\r.txt", "txt")]
    [InlineData(@"C:\x\r", "txt")]
    public void FormatoPelaExtensao(string path, string expected) => Assert.Equal(expected, MyPcReport.FormatOf(path));

    [Fact]
    public void AbasGanhamSoOQueFaltava()
    {
        var before = PcDetailsLogic.Sections(Details());
        var after = MyPcReport.Augment(before, Extras());
        Assert.Equal(before.Select(s => s.Key), after.Select(s => s.Key));
        var board = after.Single(s => s.Key == "board");
        Assert.Contains(board.Fields, f => f.Label == "TPM" && f.Value == "2.0 (ativado)");
        Assert.Contains(board.Fields, f => f.Label == "Firmware" && f.Value == "UEFI");
        Assert.Contains(after.Single(s => s.Key == "gpu").Fields, f => f.Value == "Full HD");
        Assert.Equal(before.Single(s => s.Key == "board").Fields.Count + 3, board.Fields.Count);
    }
}
