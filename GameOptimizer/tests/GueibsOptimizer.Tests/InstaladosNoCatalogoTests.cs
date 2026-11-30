using System.IO;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.Services;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Tests;

/// <summary>Instalar Apps marca o que já está instalado, lendo o JSON do "winget export" (nada é executado de verdade).</summary>
public class InstaladosNoCatalogoTests
{
    private const string Export = """
        {
          "$schema": "https://aka.ms/winget-packages.schema.2.0.json",
          "CreationDate": "2026-11-29T18:00:00.000-00:00",
          "Sources": [
            {
              "Packages": [ { "PackageIdentifier": "7zip.7zip" }, { "PackageIdentifier": "Valve.Steam" }, { "PackageIdentifier": "id inválido; rm" } ],
              "SourceDetails": { "Argument": "https://cdn.winget.microsoft.com/cache", "Identifier": "Microsoft.Winget.Source_8wekyb3d8bbwe", "Name": "winget", "Type": "Microsoft.PreIndexed.Package" }
            }
          ],
          "WinGetVersion": "1.9.25200"
        }
        """;

    [Fact]
    public void LeOsIdsDoExportEIgnoraIdInvalido()
    {
        var ids = WingetService.ParseExport(Export);
        Assert.NotNull(ids);
        Assert.Equal(2, ids!.Count);
        Assert.Contains("7ZIP.7ZIP", ids); // o winget não diferencia maiúsculas
        Assert.Contains("Valve.Steam", ids);
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("{\"Pacotes\": []}")]
    public void FormatoInesperadoDevolveNull(string json) => Assert.Null(WingetService.ParseExport(json));

    [Fact]
    public void MarcaSoOsInstalados()
    {
        var apps = new[] { "7zip.7zip", "Valve.Steam", "Discord.Discord" }
            .Select(id => new AppItemViewModel(new AppItem(id, id, "Utilitários", ""))).ToList();
        apps[2].IsInstalled = true; // desinstalado depois: a nova verificação desmarca
        int count = InstallAppsViewModel.MarkInstalled(apps, new HashSet<string>(["7zip.7zip", "Valve.Steam"], StringComparer.OrdinalIgnoreCase));
        Assert.Equal(2, count);
        Assert.Equal([true, true, false], apps.Select(a => a.IsInstalled));
    }

    /// <summary>O winget falso escreve o arquivo pedido em "-o"; o serviço lê e apaga a pasta temporária.</summary>
    private sealed class WingetExportFake(string? content) : IProcessRunner
    {
        public IReadOnlyList<string>? Args { get; private set; }

        public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
        {
            Assert.Equal("winget.exe", fileName);
            Args = arguments;
            if (content is not null) File.WriteAllText(arguments[arguments.ToList().IndexOf("-o") + 1], content);
            return Task.FromResult(new ShellResult(content is null ? -1 : 0, string.Empty, string.Empty, false));
        }
    }

    [Fact]
    public async Task ExportaParaPastaTemporariaPropriaEApagaDepois()
    {
        var fake = new WingetExportFake(Export);
        var logger = new Logger(null);
        var winget = new WingetService(new Shell(logger, dryRun: true, fake), logger);
        var ids = await winget.ListInstalledIdsAsync();
        Assert.Equal(2, ids!.Count);
        Assert.Equal("export", fake.Args![0]);
        Assert.Contains("--disable-interactivity", fake.Args);
        string file = fake.Args[fake.Args.ToList().IndexOf("-o") + 1];
        Assert.StartsWith(Path.GetTempPath(), file, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.GetDirectoryName(file)), "a pasta temporária do export ficou para trás");
    }

    [Fact]
    public async Task SemArquivoDevolveNullEmVezDeNenhumInstalado()
    {
        var logger = new Logger(null);
        var winget = new WingetService(new Shell(logger, dryRun: true, new WingetExportFake(null)), logger);
        Assert.Null(await winget.ListInstalledIdsAsync());
    }
}
