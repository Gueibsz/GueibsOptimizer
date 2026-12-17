using System.IO;

namespace GueibsOptimizer.Services;

/// <summary>Fase 15.10/15.11: acrescenta às abas da Fase 8.6 o que os cards leem a mais, e escolhe o formato do relatório.</summary>
public static class MyPcReport
{
    /// <summary>Abas da Fase 8.6 mais os campos novos (arquitetura, núcleos P/E, firmware, Secure Boot, TPM, formato e escala do monitor).</summary>
    public static IReadOnlyList<PcSection> Augment(IReadOnlyList<PcSection> sections, MyPcExtras x)
    {
        var list = new List<PcSection>();
        foreach (var s in sections)
        {
            var fields = s.Fields.ToList();
            switch (s.Key)
            {
                case "cpu":
                    if (x.Architecture is { } arch) fields.Add(new("Arquitetura", arch));
                    if (x.HybridCores is { } h) fields.Add(new("Núcleos de desempenho / eficiência", $"{h.P}P + {h.E}E"));
                    break;
                case "board":
                    fields.Add(new("Firmware", x.FirmwareType ?? "não foi possível ler"));
                    fields.Add(new("Secure Boot", x.SecureBoot switch { true => "ativado", false => "desativado", _ => "não foi possível ler" }));
                    fields.Add(new("TPM", x.Tpm ?? "não foi possível ler"));
                    break;
                case "gpu":
                    int n = 0;
                    foreach (var m in x.Monitors.OrderByDescending(m => m.Primary))
                    {
                        n++;
                        if (MyPcFormat.ResolutionName(m.Width, m.Height) is { } name) fields.Add(new($"Formato do monitor {n}", name));
                        if (m.ScalePercent is { } scale) fields.Add(new($"Escala do monitor {n}", $"{scale}%"));
                    }
                    break;
                case "storage":
                    foreach (var d in x.Disks)
                        fields.Add(new($"Tipo: {(string.IsNullOrWhiteSpace(d.Model) ? "disco" : d.Model)}", d.Kind));
                    break;
            }
            list.Add(s with { Fields = fields });
        }
        return list;
    }

    /// <summary>Formato pela extensão que a pessoa escolheu no "Salvar como"; qualquer outra vira texto.</summary>
    public static string FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" or ".htm" => "html",
        ".json" => "json",
        _ => "txt"
    };

    public static string Render(IReadOnlyList<PcSection> sections, string format, bool includeIdentifiers, DateTime now) => format switch
    {
        "html" => PcDetailsLogic.ToHtml(sections, includeIdentifiers, now),
        "json" => PcDetailsLogic.ToJson(sections, includeIdentifiers, now),
        _ => PcDetailsLogic.ToText(sections, includeIdentifiers, now)
    };

    public const string SaveFilter = "Texto (*.txt)|*.txt|Página HTML (*.html)|*.html|JSON (*.json)|*.json";
}
