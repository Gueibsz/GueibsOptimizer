using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Fakes;

/// <summary>
/// Um "Windows" inteiro em memória (registro, powercfg, sc, PowerShell, Agendador) com o TweakRegistry real por cima.
/// Nenhum ajuste chega ao sistema de verdade.
/// </summary>
public sealed class FakeSystem : IDisposable
{
    private const string ServicesRoot = @"SYSTEM\CurrentControlSet\Services\";
    private readonly string _backupFile = Path.Combine(Path.GetTempPath(), $"gueibs-fake-{Guid.NewGuid():N}.json");

    public const string FakeBootEntry = "{11111111-2222-3333-4444-555555555555}";
    public InMemoryRegistry Registry { get; } = new();
    public FakeProcessRunner Processes { get; }
    public FakeTaskScheduler Tasks { get; } = new();
    public TweakContext Context { get; }
    public TweakRegistry Tweaks { get; }

    public FakeSystem(bool dryRun = false)
    {
        Processes = FakeProcessRunner.WithWindowsDefaults(Registry);
        Processes.RecallState = "Enabled"; // o recurso só conta onde a versão do Windows permite (OsInfo.Supports)
        var logger = new Logger(null);
        Context = new TweakContext(logger, new BackupStore(_backupFile), dryRun, Registry, Processes, Tasks);
        Tweaks = TweakRegistry.CreateDefault(Context);
        SeedServices();
        // BCD como o Windows monta no registro: entrada padrão sem bootmenupolicy (o Windows usa standard).
        Registry.Seed(RegHive.LocalMachine, BootMenuTweak.BootManager, "Element", RegistryValueData.String(FakeBootEntry));
        // Edge instalado como o instalador dele registra (a entrada de desinstalação fica na visão de 32 bits).
        Registry.Seed(RegHive.LocalMachine, EdgeRemoveTweak.UninstallKey, "DisplayVersion", RegistryValueData.String("131.0.2903.112"));
        Registry.Seed(RegHive.LocalMachine, EdgeRemoveTweak.UninstallKey, "InstallLocation", RegistryValueData.String(@"C:\Program Files (x86)\Microsoft\Edge\Application"));
        Registry.Seed(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive",
            RegistryValueData.String(@"""C:\Users\teste\AppData\Local\Microsoft\OneDrive\OneDrive.exe"" /background"));
    }

    /// <summary>Cria a chave de cada serviço que os ajustes tocam, com o tipo de inicialização padrão do Windows.</summary>
    private void SeedServices()
    {
        Seed("DiagTrack", "Automatic");
        Seed("dmwappushservice", "Manual");
        foreach (var t in Tweaks.All.OfType<DeclarativeTweak>())
            foreach (var s in t.Definition.Services)
                Seed(s.Name, s.Default);
    }

    private void Seed(string service, string startup)
    {
        var (start, delayed) = DeclarativeTweak.StartupValues(startup);
        Registry.Seed(RegHive.LocalMachine, ServicesRoot + service, "Start", RegistryValueData.DWord(start));
        if (delayed is { } d) Registry.Seed(RegHive.LocalMachine, ServicesRoot + service, "DelayedAutostart", RegistryValueData.DWord(d));
    }

    /// <summary>Foto de tudo o que um ajuste pode mudar.</summary>
    public string Snapshot() =>
        "== registro ==\n" + Registry.Snapshot() + "\n== energia ==\n" + Processes.PowerSnapshot() + "\n== tarefas ==\n" + Tasks.Snapshot();

    public void Dispose()
    {
        try { File.Delete(_backupFile); } catch (IOException) { }
    }
}
