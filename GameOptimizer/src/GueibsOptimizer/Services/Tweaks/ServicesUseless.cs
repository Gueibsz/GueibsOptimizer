using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services.Tweaks;

/// <summary>Serviço da lista que já é coberto por um ajuste existente (não é duplicado).</summary>
public sealed class LinkedService
{
    public string Name { get; set; } = string.Empty;
    public string Tweak { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

public sealed class ServicesUselessFile
{
    public int Version { get; set; } = 1;
    public string Notes { get; set; } = string.Empty;
    public List<LinkedService> Linked { get; set; } = [];
    public List<DeclarativeDefinition> Tweaks { get; set; } = [];
}

/// <summary>
/// 13.2: "Serviços pouco usados", lista fechada em Data/services-useless.json. Cada grupo vira um ajuste declarativo
/// (backup do tipo de inicialização REAL, inclusive início atrasado; serviço que não existe = não aplicável).
/// Só serviços desta lista; o Spooler é a única exceção à lista de protegidos e exige risco Alto (confirmação dupla).
/// Windows Search nunca entra. Serviços já cobertos por outro ajuste ficam em "linked" e não são duplicados.
/// </summary>
public static class ServicesUseless
{
    /// <summary>Todos os serviços que esta lista pode conter (lista fechada).</summary>
    public static readonly HashSet<string> Candidates = new(StringComparer.OrdinalIgnoreCase)
    {
        "Fax", "RetailDemo", "SCardSvr", "Spooler",
        "XblAuthManager", "XblGameSave", "XboxGipSvc", "XboxNetApiSvc"
    };

    /// <summary>Exigem confirmação dupla (risco Alto): quebram impressão ou Xbox/Game Pass.</summary>
    public static readonly HashSet<string> NeedConfirmation = new(StringComparer.OrdinalIgnoreCase)
    {
        "Spooler", "XblAuthManager", "XblGameSave", "XboxGipSvc", "XboxNetApiSvc"
    };

    private static readonly ISet<string> AllowedProtected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Spooler" };

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static ServicesUselessFile Parse(string json, IEnumerable<string>? existingIds = null)
    {
        ServicesUselessFile? file;
        try { file = JsonSerializer.Deserialize<ServicesUselessFile>(json, Options); }
        catch (JsonException ex) { throw new DeclarativeValidationException([$"services-useless.json inválido: {ex.Message}"]); }
        if (file is null) throw new DeclarativeValidationException(["services-useless.json vazio"]);

        var errors = new List<string>();
        var ids = new HashSet<string>(existingIds ?? [], StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in file.Tweaks)
        {
            DeclarativeTweakLoader.Validate(d, ids, errors, AllowedProtected);
            if (!d.Id.StartsWith("services.", StringComparison.Ordinal)) errors.Add($"{d.Id}: id deve começar com services.");
            if (d.Registry.Count + d.ScheduledTasks.Count + d.Commands.Count > 0 || d.Services.Count == 0)
                errors.Add($"{d.Id}: só serviços");
            if (d.InBoost || d.Points != 0) errors.Add($"{d.Id}: fica fora do Boost e da pontuação");
            // BUG-055: risco Alto só no nível Extremo, como todo o catálogo.
            if (d.Risk == "High" && d.Level != "Extremo") errors.Add($"{d.Id}: risco High exige nível Extremo");
            foreach (var s in d.Services)
            {
                if (!Candidates.Contains(s.Name)) errors.Add($"{d.Id}: {s.Name} não está na lista fechada");
                if (!seen.Add(s.Name)) errors.Add($"{d.Id}: {s.Name} repetido");
                // BUG-054: gravar o próprio padrão do Windows não muda nada e aparece "aplicado" num Windows padrão.
                if (string.Equals(s.Startup, s.Default, StringComparison.OrdinalIgnoreCase)) errors.Add($"{d.Id}: {s.Name} já é {s.Default} por padrão");
                if (NeedConfirmation.Contains(s.Name) && d.Risk != "High") errors.Add($"{d.Id}: {s.Name} exige risco High (confirmação dupla)");
            }
        }
        foreach (var l in file.Linked)
            if (seen.Contains(l.Name) || Candidates.Contains(l.Name)) errors.Add($"linked: {l.Name} já é um ajuste desta lista");
        if (errors.Count > 0) throw new DeclarativeValidationException(errors);
        return file;
    }

    public static string ReadEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().First(n => n.EndsWith(".Data.services-useless.json", StringComparison.OrdinalIgnoreCase));
        using var reader = new StreamReader(asm.GetManifestResourceStream(res)!);
        return reader.ReadToEnd();
    }

    public static IReadOnlyList<DeclarativeTweak> CreateDefault(TweakContext ctx, IEnumerable<string> existingIds) =>
        Parse(ReadEmbedded(), existingIds).Tweaks.Select(d => new DeclarativeTweak(d, ctx)).ToList();
}
