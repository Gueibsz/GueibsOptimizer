using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>Traduções: as três línguas com as mesmas chaves, nenhuma vazia e nenhuma sobrando (chave que o código não usa mais).</summary>
public class TraducoesTests
{
    /// <summary>
    /// Chaves montadas em tempo de execução, conferidas à mão: casam com o texto por modelo {0}, mas as partes fixas
    /// não aparecem juntas no código (ex.: "Recurso ativado." + " Reinicie o PC para concluir.").
    /// </summary>
    private static readonly string[] RuntimeKeys =
    [
        "Automático (DHCP): {0}", "Ativando {0}...", "Desativando {0}...",
        "Recurso ativado. Reinicie o PC para concluir.", "Recurso desativado. Reinicie o PC para concluir.",
        "{0} de {1} etapa(s) concluídas. Reinicie o PC para concluir.",
        "Concluído com problemas: veja cada etapa. Reinicie o PC.", "Concluído: reparos feitos. Reinicie o PC.",
        "{0} · {1} núcleos / {2} threads · {3} · {4} GB de RAM a {5} MT/s · {6}",
        "{0} · {1} núcleos / {2} threads · {3} · {4} GB de RAM · {5}",
    ];

    private static readonly string[] RuntimePrefixes = ["{0}: PCIe {1}.0 x{2} (máximo PCIe {3}.0 x{4})."];

    private static string SourceCorpus()
    {
        var src = Regressao.Repo.Src();
        var sb = new StringBuilder();
        foreach (var file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}bin{sep}") || file.Contains($"{sep}i18n{sep}")) continue;
            if (Path.GetExtension(file) is not (".cs" or ".xaml" or ".json")) continue;
            var s = File.ReadAllText(file);
            var decoded = WebUtility.HtmlDecode(s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n").Replace("\\'", "'"));
            sb.Append(s).Append('\n').Append(decoded).Append('\n')
              .Append(Regex.Replace(decoded, @"""\s*\+\s*\$?@?""", string.Empty)).Append('\n');
        }
        return sb.ToString();
    }

    private static bool IsUsed(string key, string corpus)
    {
        if (RuntimeKeys.Contains(key) || RuntimePrefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))) return true;
        if (key.Contains('\n') || key.StartsWith("• ", StringComparison.Ordinal)) return true; // linhas de lista e blocos: traduzidos linha a linha
        var fragments = Regex.Split(key, @"\{\d+(?::[^}]*)?\}").Where(f => f.Trim().Length >= 3).ToList();
        return fragments.Count == 0 || fragments.All(f => corpus.Contains(f, StringComparison.Ordinal));
    }

    [Fact]
    public void NenhumaTraducaoSobrando()
    {
        var corpus = SourceCorpus();
        var leftovers = LocalizationService.LoadEmbedded(LocalizationService.English).Keys
            .Where(k => !IsUsed(k, corpus)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.True(leftovers.Count == 0, "Chaves que o código não usa mais (apague de en e es):\n" + string.Join("\n", leftovers));
    }

    [Theory]
    [InlineData(LocalizationService.English)]
    [InlineData(LocalizationService.Spanish)]
    public void NenhumaTraducaoVaziaOuIgualAoPortuguesEmTextoLongo(string lang)
    {
        var table = LocalizationService.LoadEmbedded(lang);
        Assert.All(table, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        // Frase longa idêntica ao português = tradução esquecida (nomes curtos, siglas e comandos podem repetir).
        var same = table.Where(kv => kv.Key == kv.Value && kv.Key.Split(' ').Length >= 6 && ScreenshotLikePortuguese(kv.Key)).Select(kv => kv.Key).ToList();
        Assert.Empty(same);
    }

    private static bool ScreenshotLikePortuguese(string text) => GueibsOptimizer.Views.ScreenshotRunner.LooksPortuguese(text);

    [Fact]
    public void ModelosTemOsMesmosMarcadoresNasTresLinguas()
    {
        var problems = new List<string>();
        foreach (var lang in new[] { LocalizationService.English, LocalizationService.Spanish })
            foreach (var (k, v) in LocalizationService.LoadEmbedded(lang))
            {
                var holes = Regex.Matches(k, @"\{\d+\}").Select(m => m.Value).Distinct().Order();
                var trHoles = Regex.Matches(v, @"\{\d+\}").Select(m => m.Value).Distinct().Order();
                if (!holes.SequenceEqual(trHoles)) problems.Add($"{lang}: {k} → {v}");
            }
        Assert.Empty(problems);
    }
}
