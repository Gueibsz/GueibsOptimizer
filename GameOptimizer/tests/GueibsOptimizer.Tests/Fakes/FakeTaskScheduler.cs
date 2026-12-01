using GueibsOptimizer.Core;

namespace GueibsOptimizer.Tests.Fakes;

/// <summary>
/// Agendador em memória: toda tarefa pedida "existe" e começa habilitada, como num Windows recém-instalado,
/// a menos que esteja em <see cref="Missing"/> (não existe) ou em <see cref="Protected"/> (o Windows nega o acesso).
/// </summary>
public sealed class FakeTaskScheduler : ITaskSchedulerBackend
{
    private readonly Dictionary<string, bool> _state = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Changes { get; } = [];

    /// <summary>Tarefas que não existem neste "Windows" (caminho completo).</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tarefas protegidas: ler funciona, mudar devolve acesso negado.</summary>
    public HashSet<string> Protected { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static string Key(string folder, string name) => folder.TrimEnd('\\') + "\\" + name;

    /// <summary>Define o estado inicial de uma tarefa (sem contar como mudança feita pelo app).</summary>
    public void Seed(string folder, string name, bool enabled) => _state[Key(folder, name)] = enabled;

    public bool? IsEnabled(string folderPath, string taskName)
    {
        string key = Key(folderPath, taskName);
        if (Missing.Contains(key)) return null;
        return _state.TryGetValue(key, out var v) ? v : true;
    }

    public bool SetEnabled(string folderPath, string taskName, bool enabled) =>
        TrySetEnabled(folderPath, taskName, enabled) == TaskWriteResult.Ok;

    public TaskWriteResult TrySetEnabled(string folderPath, string taskName, bool enabled)
    {
        string key = Key(folderPath, taskName);
        if (Missing.Contains(key)) return TaskWriteResult.NotFound;
        if (Protected.Contains(key)) return TaskWriteResult.AccessDenied;
        _state[key] = enabled;
        Changes.Add($"{key} = {(enabled ? "habilitada" : "desabilitada")}");
        return TaskWriteResult.Ok;
    }

    /// <summary>Só as tarefas fora do padrão (desabilitadas).</summary>
    public string Snapshot() => string.Join("\n", _state.Where(s => !s.Value).Select(s => s.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
}
