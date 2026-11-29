namespace GueibsOptimizer.Core;

/// <summary>Dependências compartilhadas pelos ajustes. DryRun propaga o modo simulação.</summary>
public sealed class TweakContext
{
    /// <param name="registry">Registro cru; null = registro real do Windows. Os testes passam um registro em memória.</param>
    /// <param name="processes">Execução de processos; null = processos reais. Os testes passam um simulador.</param>
    /// <param name="tasks">Agendador de Tarefas; null = COM real. Os testes passam um agendador em memória.</param>
    public TweakContext(Logger logger, BackupStore backup, bool dryRun,
        IRegistryBackend? registry = null, IProcessRunner? processes = null, ITaskSchedulerBackend? tasks = null)
    {
        Logger = logger;
        Backup = backup;
        DryRun = dryRun;
        Registry = new RegistryTweak(backup, logger, dryRun, registry);
        Shell = new Shell(logger, dryRun, processes);
        Tasks = tasks ?? ComTaskSchedulerBackend.Instance;
    }

    public Logger Logger { get; }
    public BackupStore Backup { get; }
    public RegistryTweak Registry { get; }
    public Shell Shell { get; }
    public ITaskSchedulerBackend Tasks { get; }
    public bool DryRun { get; }

    /// <summary>Guarda um estado não-registro (ex.: GUID do plano de energia anterior), sem sobrescrever o original.</summary>
    public void SaveCustomBackup(string tweakId, string key, string value, string description)
    {
        if (DryRun)
        {
            Logger.Simulated($"Backup de '{key}' = {value}");
            return;
        }
        Backup.AddIfAbsent(new BackupEntry
        {
            TweakId = tweakId,
            Kind = BackupKind.Custom,
            CustomKey = key,
            CustomValue = value,
            Description = description
        });
    }
}
