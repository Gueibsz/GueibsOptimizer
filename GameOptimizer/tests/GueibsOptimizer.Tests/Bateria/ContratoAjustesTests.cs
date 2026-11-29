using GueibsOptimizer.Core;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>
/// Contrato de TODOS os ajustes do TweakRegistry (nativos, declarativos, plano de energia), num Windows em memória:
/// Aplicar → IsApplied verdadeiro → Desfazer → estado idêntico ao original. Chave ou valor que não existia é apagado.
/// </summary>
public class ContratoAjustesTests
{
    public static readonly int[] Builds = [19045, 22631, 26100];

    public static TheoryData<int, string> TodosOsAjustes()
    {
        var data = new TheoryData<int, string>();
        using var sys = new FakeSystem();
        foreach (var build in Builds)
            foreach (var t in sys.Tweaks.All)
                data.Add(build, t.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(TodosOsAjustes))]
    public async Task AplicarEDesfazerVoltaAoEstadoOriginal(int build, string id)
    {
        using var sim = OsInfo.Simulate(build);
        using var sys = new FakeSystem();
        var tweak = sys.Tweaks.Find(id)!;

        if (!tweak.IsApplicable())
        {
            // Não aplicável nesta versão: só não pode estourar exceção.
            _ = tweak.IsApplied();
            return;
        }

        string before = sys.Snapshot();
        Assert.False(tweak.IsApplied(), $"{id} já aparece aplicado num Windows padrão");

        await tweak.ApplyAsync();
        Assert.True(tweak.IsApplied(), $"{id}: IsApplied falso logo depois de aplicar (build {build})");

        await tweak.RevertAsync();
        Assert.Equal(before, sys.Snapshot());
        Assert.False(tweak.IsApplied(), $"{id}: continua aplicado depois de desfazer");
        Assert.Empty(sys.Processes.Unexpected);
    }

    [Theory]
    [MemberData(nameof(TodosOsAjustes))]
    public async Task DesfazerDevolveOValorAnteriorExato(int build, string id)
    {
        using var sim = OsInfo.Simulate(build);

        // 1ª passada: descobre onde o ajuste escreve.
        List<InMemoryRegistry.Write> written;
        using (var probe = new FakeSystem())
        {
            var t = probe.Tweaks.Find(id)!;
            if (!t.IsApplicable()) return;
            await t.ApplyAsync();
            written = probe.Registry.Writes.Where(w => !w.IsDelete).GroupBy(w => w.Location).Select(g => g.First()).ToList();
        }
        if (written.Count == 0) return;

        // 2ª passada: esses lugares já têm um valor "de usuário" (sentinela); desfazer precisa devolvê-lo igualzinho.
        using var sys = new FakeSystem();
        foreach (var w in written)
            sys.Registry.Seed(w.Hive, w.KeyPath, w.ValueName, InMemoryRegistry.Sentinel(w.Value!.Kind));
        var tweak = sys.Tweaks.Find(id)!;
        if (!tweak.IsApplicable()) return;

        string before = sys.Snapshot();
        await tweak.ApplyAsync();
        await tweak.RevertAsync();
        Assert.Equal(before, sys.Snapshot());
    }

    [Fact]
    public void TodoAjusteTemNomeDescricaoRiscoEExplicacao()
    {
        using var sys = new FakeSystem();
        var problems = new List<string>();
        foreach (var t in sys.Tweaks.All)
        {
            if (string.IsNullOrWhiteSpace(t.Name)) problems.Add($"{t.Id}: sem nome");
            if (string.IsNullOrWhiteSpace(t.Description)) problems.Add($"{t.Id}: sem descrição");
            if (!Enum.IsDefined(t.Risk)) problems.Add($"{t.Id}: risco inválido");
            var sections = t.Info.Sections;
            if (sections.Count == 0) problems.Add($"{t.Id}: sem texto de informação");
            foreach (var s in sections)
                if (string.IsNullOrWhiteSpace(s.Text)) problems.Add($"{t.Id}: seção \"{s.Header}\" vazia");
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void OsIdsSaoUnicos()
    {
        using var sys = new FakeSystem();
        var dup = sys.Tweaks.All.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(dup);
    }
}
