using GueibsOptimizer.Core;

namespace GueibsOptimizer.Tests.Fakes;

/// <summary>Agendador em memória: toda tarefa pedida "existe" e começa habilitada, como num Windows recém-instalado.</summary>
public sealed class FakeTaskScheduler : ITaskSchedulerBackend
{
    private readonly Dictionary<string, bool> _state = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Changes { get; } = [];

    private static string Key(string folder, string name) => folder.TrimEnd('\\') + "\\" + name;

    public bool? IsEnabled(string folderPath, string taskName) =>
        _state.TryGetValue(Key(folderPath, taskName), out var v) ? v : true;

    public bool SetEnabled(string folderPath, string taskName, bool enabled)
    {
        _state[Key(folderPath, taskName)] = enabled;
        Changes.Add($"{Key(folderPath, taskName)} = {(enabled ? "habilitada" : "desabilitada")}");
        return true;
    }

    /// <summary>Só as tarefas fora do padrão (desabilitadas).</summary>
    public string Snapshot() => string.Join("\n", _state.Where(s => !s.Value).Select(s => s.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
}
