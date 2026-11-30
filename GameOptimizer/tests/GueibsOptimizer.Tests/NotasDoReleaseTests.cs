using System.IO;
using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests;

/// <summary>Toda versão publicada tem notas completas em release-notes/v&lt;versão&gt;.md, que o release.yml usa no GitHub.</summary>
public class NotasDoReleaseTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".github"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void VersaoAtualTemNotasComOAvisoEOHashCerto()
    {
        string root = Root();
        string csproj = File.ReadAllText(Path.Combine(root, "GameOptimizer", "src", "GueibsOptimizer", "GueibsOptimizer.csproj"));
        string version = Regex.Match(csproj, @"<Version>([^<]+)</Version>").Groups[1].Value;
        string iss = File.ReadAllText(Path.Combine(root, "GameOptimizer", "installer", "GueibsOptimizer.iss"));
        Assert.Contains($"#define AppVersion \"{version}\"", iss);

        string notes = File.ReadAllText(Path.Combine(root, "release-notes", $"v{version}.md"));
        Assert.StartsWith($"Gueibs Optimizer v{version} ", notes);
        Assert.Contains("não tem assinatura de código", notes);
        Assert.Contains($@"Get-FileHash .\GueibsOptimizer-Setup-{version}.exe -Algorithm SHA256", notes);
        Assert.Contains($"GueibsOptimizer-Setup-{version}.exe -Algorithm SHA256", File.ReadAllText(Path.Combine(root, "README.md")));

        string workflow = File.ReadAllText(Path.Combine(root, ".github", "workflows", "release.yml"));
        Assert.Contains("$custom = \"../release-notes/$env:TAG.md\"", workflow);
    }
}
