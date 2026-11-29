using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>
/// "Iniciar com o Windows" (Configurações, desligado por padrão). Versão 2.6: voltou a pedido do usuário.
/// É uma tarefa agendada visível, GueibsOptimizerAutoStart, com gatilho de logon do usuário atual e RunLevel
/// Highest: o app abre como administrador e minimizado, sem o aviso do UAC. Nada fica oculto: a tarefa aparece
/// no Agendador de Tarefas, é desligada pela mesma chave e apagada na desinstalação.
/// </summary>
public sealed class AutoStartService(Logger logger, bool dryRun)
{
    public const string TaskName = "GueibsOptimizerAutoStart";
    /// <summary>Nome usado quando o app se chamava GameOptimizer (até a 2.0).</summary>
    public const string LegacyTaskName = "GameOptimizerAutoStart";
    public const string StartArgument = "--autostart";

    public static IReadOnlyList<string> TaskNames { get; } = [TaskName, LegacyTaskName];

    // Constantes do Agendador de Tarefas (taskschd.h).
    private const int TriggerLogon = 9;
    private const int ActionExec = 0;
    private const int CreateOrUpdate = 6;
    private const int LogonInteractiveToken = 3;
    private const int RunLevelHighest = 1;

    public static string CurrentUser => WindowsIdentity.GetCurrent().Name;

    /// <summary>Estado real: a tarefa existe e está habilitada.</summary>
    public bool IsEnabled() => TaskSchedulerCom.IsEnabled("\\", TaskName) == true;

    /// <summary>Executável para o qual a tarefa aponta (null se a tarefa não existe ou não pôde ser lida).</summary>
    public string? ConfiguredExecutable()
    {
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type is null) return null;
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            dynamic task = service.GetFolder("\\").GetTask(TaskName);
            foreach (dynamic action in task.Definition.Actions)
                if ((int)action.Type == ActionExec) return (string)action.Path;
            return null;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or FileNotFoundException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return null;
        }
    }

    /// <summary>A tarefa existe mas aponta para outro lugar (o app foi movido ou reinstalado em outra pasta).</summary>
    public static bool PointsElsewhere(string? configuredExe, string currentExe) =>
        configuredExe is not null &&
        !string.Equals(Path.GetFullPath(configuredExe.Trim('"')), Path.GetFullPath(currentExe), StringComparison.OrdinalIgnoreCase);

    /// <summary>Cria ou atualiza a tarefa. Retorna null se deu certo, ou a mensagem de erro.</summary>
    public string? Enable(string exePath)
    {
        if (!File.Exists(exePath)) return $"Executável não encontrado: {exePath}";
        if (dryRun)
        {
            logger.Simulated($"Criar tarefa {TaskName}: logon de {CurrentUser}, RunLevel Highest, \"{exePath}\" {StartArgument}");
            return null;
        }
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Agendador de Tarefas indisponível.");
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            dynamic def = service.NewTask(0);
            def.RegistrationInfo.Description = "Abre o Gueibs Optimizer como administrador ao entrar no Windows (criado pelo próprio app; desligue em Configurações > Iniciar com o Windows).";
            def.Principal.UserId = CurrentUser;
            def.Principal.LogonType = LogonInteractiveToken;
            def.Principal.RunLevel = RunLevelHighest;
            def.Settings.DisallowStartIfOnBatteries = false;
            def.Settings.StopIfGoingOnBatteries = false;
            def.Settings.ExecutionTimeLimit = "PT0S";
            def.Settings.Enabled = true;

            dynamic trigger = def.Triggers.Create(TriggerLogon);
            trigger.UserId = CurrentUser;
            trigger.Delay = "PT15S"; // deixa o Windows terminar de carregar a área de trabalho

            dynamic action = def.Actions.Create(ActionExec);
            action.Path = exePath;
            action.Arguments = StartArgument;
            action.WorkingDirectory = Path.GetDirectoryName(exePath);

            service.GetFolder("\\").RegisterTaskDefinition(TaskName, def, CreateOrUpdate, null, null, LogonInteractiveToken);
            logger.Info($"Iniciar com o Windows ativado para {CurrentUser} (tarefa {TaskName}).");
            return null;
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or InvalidOperationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            logger.Error("Não foi possível criar a tarefa de início com o Windows", ex);
            return ex.Message;
        }
    }

    /// <summary>Apaga as tarefas de início (a atual e a do nome antigo). Retorna null se deu certo, ou a mensagem de erro.</summary>
    public string? Disable() => Remove(TaskNames);

    /// <summary>Só a tarefa do nome antigo (GameOptimizer), usada ao atualizar: a opção atual do usuário é mantida.</summary>
    public string? RemoveLegacy() => Remove([LegacyTaskName]);

    /// <summary>Atualização para outra pasta: a tarefa ligada passa a apontar para o exe novo.</summary>
    public void RepointIfMoved(string exePath)
    {
        if (!IsEnabled() || !PointsElsewhere(ConfiguredExecutable(), exePath)) return;
        if (Enable(exePath) is null) logger.Info($"Iniciar com o Windows: tarefa atualizada para {exePath}.");
    }

    private string? Remove(IEnumerable<string> names)
    {
        string? error = null;
        foreach (var name in names)
        {
            if (TaskSchedulerCom.IsEnabled("\\", name) is null) continue;
            if (dryRun)
            {
                logger.Simulated($"Apagar tarefa {name}");
                continue;
            }
            if (TaskSchedulerCom.DeleteTask("\\", name)) logger.Info($"Tarefa de início com o Windows removida ({name}).");
            else error = $"Não foi possível apagar a tarefa {name}.";
        }
        if (error is not null) logger.Warn(error);
        return error;
    }
}
