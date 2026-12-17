using System.Globalization;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.ViewModels;

/// <summary>Monta os cards do Meu PC a partir das leituras e atualiza os anéis a cada amostra dos sensores.</summary>
public sealed partial class MyPcViewModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private const string NotInformed = "não informado pelo fabricante";
    private const string NotRead = "não foi possível ler";

    private int _extClock;
    private double _maxCpuClock;
    private ulong _totalRam;

    /// <summary>Preenche os seis cards. Cada card é montado à parte: um erro deixa só aquele card "indisponível".</summary>
    public void Load(SystemSummary s, PcDetails? d, MyPcExtras x)
    {
        _extClock = x.ExtClockMhz;
        _totalRam = s.TotalMemoryBytes;
        Build(Cpu, () => [CpuPage(s, d, x)]);
        Build(Gpu, () => GpuPages(s, x));
        Build(Memory, () => [MemoryPage(s)]);
        Build(Storage, () => StoragePages(s, x));
        Build(Board, () => [BoardPage(d, x)]);
        Build(Monitor, () => MonitorPages(x));
    }

    private static void Build(MyPcCard card, Func<IEnumerable<MyPcPage>> pages)
    {
        try { card.SetPages(pages().ToList()); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            card.Fail("erro ao ler os dados");
        }
    }

    /// <summary>Marca todos os cards como indisponíveis (a leitura inteira falhou).</summary>
    public void FailAll(string reason)
    {
        foreach (var c in Cards) c.Fail(reason);
    }

    // ---------- Processador ----------

    private MyPcPage CpuPage(SystemSummary s, PcDetails? d, MyPcExtras x)
    {
        var c = s.Cpu ?? throw new InvalidOperationException("processador não identificado");
        string subtitle = $"{c.Cores} núcleos / {c.Threads} threads";
        var page = new MyPcPage(c.Name) { Subtitle = subtitle, History = new SampleRing(60), HistoryLabel = "uso nos últimos 60 s", SensorKey = c.Name };
        page.Lines.Add(new("Núcleos / threads", $"{c.Cores} / {c.Threads}"));
        if (x.HybridCores is { } h) page.Lines.Add(new("Núcleos de desempenho / eficiência", $"{h.P}P + {h.E}E"));
        if (x.Architecture is { } arch) page.Lines.Add(new("Arquitetura", arch));
        page.Lines.Add(new("Clock base informado pelo Windows", c.MaxClockMhz > 0 ? MyPcFormat.Clock(c.MaxClockMhz) : NotRead));
        page.Lines.Add(new("Maior clock lido nesta sessão", "—"));
        page.Lines.Add(new("Multiplicador (estimado)", "—"));
        if (d is not null && d.Caches.Count > 0)
            page.Lines.Add(new("Cache", string.Join(" · ", d.Caches.Select(k => $"L{k.Level} {PcDetailsLogic.CacheSize(k.SizeKb)}"))));
        var temp = new LiveRing("temp.", RingKind.Temperature);
        ApplyThermal(temp, "cpu", c.Name);
        page.Rings.Add(new LiveRing("uso", RingKind.Percent));
        page.Rings.Add(temp);
        page.Rings.Add(new LiveRing("clock", RingKind.Clock));
        page.Rings.Add(new LiveRing("consumo", RingKind.Power));
        return page;
    }

    // ---------- Placa de vídeo ----------

    private IEnumerable<MyPcPage> GpuPages(SystemSummary s, MyPcExtras x)
    {
        string? primaryAdapter = x.Monitors.FirstOrDefault(m => m.Primary)?.Adapter;
        foreach (var g in s.Gpus.OrderBy(g => g.IsVirtual).ThenBy(g => HardwareNameParser.ParseGpu(g.Name).IsIntegrated))
        {
            bool integrated = HardwareNameParser.ParseGpu(g.Name).IsIntegrated;
            string kind = g.IsVirtual ? "Adaptador virtual" : integrated ? "Integrada" : "Dedicada";
            bool drivesPrimary = primaryAdapter is not null && GpuLive.SameDevice(g.Name, primaryAdapter);
            var page = new MyPcPage(g.DisplayName)
            {
                Subtitle = drivesPrimary ? $"{kind} · ligada ao monitor principal" : kind,
                SensorKey = g.Name,
                History = g.IsVirtual ? null : new SampleRing(60)
            };
            if (!string.IsNullOrWhiteSpace(g.Driver)) page.Lines.Add(new("Driver", g.Driver));
            page.Lines.Add(new("Memória de vídeo", g.VramBytes is { } v && v > 0 ? MyPcFormat.Bytes(v) : NotRead));
            if (!g.IsVirtual)
            {
                var temp = new LiveRing("temp.", RingKind.Temperature);
                ApplyThermal(temp, "gpu", g.Name);
                page.Rings.Add(new LiveRing("uso", RingKind.Percent));
                page.Rings.Add(temp);
                page.Rings.Add(new LiveRing("clock", RingKind.Clock));
                page.Rings.Add(new LiveRing("consumo", RingKind.Power));
            }
            yield return page;
        }
    }

    // ---------- Memória ----------

    private static MyPcPage MemoryPage(SystemSummary s)
    {
        if (s.Memory.Count == 0) throw new InvalidOperationException("pentes não informados");
        var first = s.Memory.First();
        string? known = MyPcFormat.MemoryType(first.SmbiosType);
        string type = known ?? "tipo não informado";
        var page = new MyPcPage(known is null ? MyPcFormat.Bytes(s.TotalMemoryBytes) : $"{MyPcFormat.Bytes(s.TotalMemoryBytes)} {known}")
        {
            Subtitle = s.Memory.Count == 1 ? "1 pente" : $"{s.Memory.Count} pentes",
            Sticks = s.Memory.Count
        };
        page.Lines.Add(new("Tipo", type));
        page.Lines.Add(new("Velocidade configurada", first.ConfiguredMts > 0 ? $"{first.ConfiguredMts} MT/s" : NotRead));
        page.Lines.Add(new("Velocidade nominal", first.SpeedMts > 0 ? $"{first.SpeedMts} MT/s" : NotRead));
        page.Lines.Add(new("Capacidade total", MyPcFormat.Bytes(s.TotalMemoryBytes)));
        page.Lines.Add(new("Em uso", "—"));
        page.Lines.Add(new("Canais", ChannelText(s.Memory)));
        page.Rings.Add(new LiveRing("uso", RingKind.Percent));
        if (first.ConfiguredMts > 0 && first.SpeedMts > first.ConfiguredMts)
            page.Notice = "A memória está abaixo da velocidade nominal. O perfil XMP/EXPO pode estar desligado na BIOS (veja o Check-up).";
        return page;
    }

    /// <summary>Reaproveita a estimativa de dual channel do Check-up.</summary>
    public static string ChannelText(IReadOnlyList<MemoryModule> modules)
    {
        if (modules.Count == 1) return "canal único (1 pente)";
        var check = CheckupRules.DualChannel(modules);
        return check.Status == CheckStatus.Ok ? "provável dual channel (estimativa)" : "não dá para afirmar (estimativa; veja o Check-up)";
    }

    // ---------- Armazenamento ----------

    private static IEnumerable<MyPcPage> StoragePages(SystemSummary s, MyPcExtras x)
    {
        foreach (var disk in x.Disks)
        {
            var page = new MyPcPage(string.IsNullOrWhiteSpace(disk.Model) ? "Disco" : disk.Model) { Subtitle = disk.Kind };
            page.Lines.Add(new("Capacidade", disk.SizeBytes > 0 ? MyPcFormat.Bytes(disk.SizeBytes) : NotRead));
            if (disk.Health is { } h) page.Lines.Add(new("Saúde (informada pelo Windows)", h));
            yield return page;
        }
        if (s.Volumes.Count > 0)
        {
            var volumes = new MyPcPage("Unidades do Windows") { Subtitle = $"{s.Volumes.Count} unidade(s)" };
            foreach (var v in s.Volumes)
            {
                string letter = v.Name.TrimEnd('\\');
                volumes.Lines.Add(MyPcFormat.UsedOf(v.TotalBytes - v.FreeBytes, v.TotalBytes) is { } u
                    ? new MyPcLine(letter, $"{MyPcFormat.Bytes(v.FreeBytes)} livres de {MyPcFormat.Bytes(v.TotalBytes)} ({u.Percent.ToString("0", Inv)}% usado)")
                    : new MyPcLine(letter, NotRead));
            }
            yield return volumes;
        }
    }

    // ---------- Placa-mãe ----------

    private static MyPcPage BoardPage(PcDetails? d, MyPcExtras x)
    {
        static string Or(string? v) => string.IsNullOrWhiteSpace(v) ? NotInformed : v.Trim();
        string name = d is null ? "Placa-mãe" : $"{d.BoardManufacturer} {d.BoardProduct}".Trim();
        var page = new MyPcPage(name.Length == 0 ? "Placa-mãe" : name) { Subtitle = x.FirmwareType ?? string.Empty };
        page.Lines.Add(new("Fabricante", Or(d?.BoardManufacturer)));
        page.Lines.Add(new("Modelo", Or(d?.BoardProduct)));
        page.Lines.Add(new("Versão", Or(d?.BoardVersion)));
        page.Lines.Add(new("BIOS", Or(d?.BiosVersion)));
        page.Lines.Add(new("Data da BIOS", Or(d?.BiosDate)));
        page.Lines.Add(new("Firmware", x.FirmwareType ?? NotRead));
        page.Lines.Add(new("Secure Boot", x.SecureBoot switch { true => "ativado", false => "desativado", _ => NotRead }));
        page.Lines.Add(new("TPM", x.Tpm ?? NotRead));
        return page;
    }

    // ---------- Monitor ----------

    private static IEnumerable<MyPcPage> MonitorPages(MyPcExtras x)
    {
        int n = 0;
        foreach (var m in x.Monitors.OrderByDescending(m => m.Primary))
        {
            n++;
            string resolution = $"{m.Width} × {m.Height}";
            string? format = MyPcFormat.ResolutionName(m.Width, m.Height);
            var page = new MyPcPage(m.Primary ? "Monitor principal" : $"Monitor {n}")
            {
                Subtitle = format is null ? resolution : $"{format} · {resolution}"
            };
            page.Lines.Add(new("Resolução", resolution));
            page.Lines.Add(new("Taxa de atualização em uso", MyPcFormat.Hz(m.CurrentHz)));
            page.Lines.Add(new("Máxima nesta resolução", MyPcFormat.Hz(m.MaxHz)));
            if (m.ScalePercent is { } scale) page.Lines.Add(new("Escala", $"{scale}%"));
            if (m.Adapter is { } adapter) page.Lines.Add(new("Placa de vídeo", adapter));
            if (m.MaxHz > m.CurrentHz && m.CurrentHz > 0)
                page.Notice = $"Seu monitor pode suportar mais Hz ({m.MaxHz} Hz nesta resolução). Veja em Configurações → Sistema → Tela → Tela avançada.";
            yield return page;
        }
    }

    // ---------- Ao vivo ----------

    /// <summary>Chamado na thread da interface com a amostra que o serviço de sensores leu em segundo plano.</summary>
    public void OnSnapshot(HardwareSnapshot snapshot)
    {
        var s = HardwareSummary.From(snapshot);
        if (Cpu.Current is { } cpu && cpu.Rings.Count == 4)
        {
            cpu.Rings[0].Set(s.CpuLoad);
            cpu.Rings[1].Set(s.CpuTemp);
            cpu.Rings[2].Set(s.CpuClock);
            cpu.Rings[3].Set(s.CpuPower);
            cpu.PushHistory(s.CpuLoad);
            if (s.CpuClock is { } clock && float.IsFinite(clock) && clock > 0)
            {
                _maxCpuClock = Math.Max(_maxCpuClock, clock);
                cpu.SetLine("Maior clock lido nesta sessão", MyPcFormat.Clock(_maxCpuClock));
                if (MyPcFormat.EstimatedMultiplier(clock, _extClock) is { } mult)
                    cpu.SetLine("Multiplicador (estimado)", $"{mult.ToString("0.#", Inv)}× (clock atual ÷ {(_extClock is >= 50 and <= 200 ? _extClock : 100)} MHz)");
            }
        }

        var gpuGroups = snapshot.Groups.Where(g => g.Kind == HardwareKind.Gpu).ToList();
        foreach (var page in Gpu.Pages)
        {
            if (page.SensorKey is null || page.Rings.Count != 4) continue;
            var group = gpuGroups.FirstOrDefault(g => GpuLive.SameDevice(page.SensorKey, g.Name));
            var live = group is null ? new GpuLive(null, null, null, null, null, null) : GpuLive.From(group.Readings);
            page.Rings[0].Set(live.Load);
            page.Rings[1].Set(live.Temp);
            page.Rings[2].Set(live.Clock);
            page.Rings[3].Set(live.Power);
            page.PushHistory(live.Load);
            if (live.MemUsedMb is { } used && live.MemTotalMb is { } total
                && MyPcFormat.UsedOf(used * 1024d * 1024, total * 1024d * 1024) is { } u)
                page.SetLine("Memória de vídeo em uso", u.Text);
        }

        if (Memory.Current is { } mem && mem.Rings.Count == 1)
        {
            mem.Rings[0].Set(s.RamLoad);
            if (s.RamUsedGb is { } usedGb && s.RamAvailableGb is { } availGb)
            {
                double total = _totalRam > 0 ? _totalRam : (usedGb + availGb) * 1024d * 1024 * 1024;
                if (MyPcFormat.UsedOf(usedGb * 1024d * 1024 * 1024, total) is { } u) mem.SetLine("Em uso", u.Text);
            }
        }
    }
}
