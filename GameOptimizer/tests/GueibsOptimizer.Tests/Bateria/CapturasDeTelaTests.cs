using System.Diagnostics;
using System.IO;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>
/// Abre o exe com --screenshots (simulação): todas as páginas, nos 3 idiomas e 2 temas. Reprova com erro de binding do
/// WPF ou com texto em português visível nas telas em inglês/espanhol. Abre janela e pede administrador: fora da CI.
/// </summary>
[Trait("Category", "RequiresHardware")]
public class CapturasDeTelaTests
{
    [Fact]
    public void TelasSemErroDeBindingESemPortuguesNoInglesENoEspanhol()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        var exe = Path.Combine(Regressao.Repo.Src(), "bin", dir.Parent!.Name, "net8.0-windows", "GueibsOptimizer.exe");
        var output = Path.Combine(Path.GetTempPath(), $"gueibs-telas-{Guid.NewGuid():N}");
        using (var p = Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "--screenshots", output }, UseShellExecute = false })!)
            Assert.True(p.WaitForExit(TimeSpan.FromMinutes(8)), "as capturas passaram de 8 minutos");

        Assert.True(Directory.EnumerateFiles(output, "*.png").Count() >= 140, "faltam capturas");
        var bindings = File.ReadAllLines(Path.Combine(output, "erros-de-binding.txt"));
        var portuguese = File.ReadAllLines(Path.Combine(output, "textos-sem-traducao.txt"))
            .Where(l => !l.Contains("| Restauração |", StringComparison.Ordinal) || !l.Contains("HK", StringComparison.Ordinal)).ToArray();
        Assert.True(bindings.Length == 0, "Erros de binding:\n" + string.Join("\n", bindings));
        Assert.True(portuguese.Length == 0, "Português nas telas em inglês/espanhol:\n" + string.Join("\n", portuguese));
    }
}
