using System.IO;
using System.Globalization;
using System.Text;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services.Tweaks;

namespace GueibsOptimizer.Tests.Fakes;

/// <summary>
/// Simula os programas que os ajustes chamam, sem executar nada de verdade:
/// powercfg (planos, valores AC/DC, hibernação), sc.exe e o PowerShell do recurso Recall.
/// Qualquer outro executável fica em <see cref="Unexpected"/> e devolve erro.
/// </summary>
public sealed class FakeProcessRunner(InMemoryRegistry registry) : IProcessRunner
{
    public sealed class Scheme
    {
        public required string Guid { get; init; }
        public required string Name { get; set; }
        public Dictionary<string, (string Sub, uint Ac, uint Dc)> Settings { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public List<(string File, IReadOnlyList<string> Args)> Calls { get; } = [];
    public List<string> Unexpected { get; } = [];

    /// <summary>Planos visíveis em "powercfg /list".</summary>
    public Dictionary<string, Scheme> Schemes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Modelos que o Windows sabe duplicar mesmo ocultos (Desempenho Máximo).</summary>
    public Dictionary<string, Scheme> Templates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Active { get; set; } = PowerPlanTweak.BalancedGuid;

    /// <summary>Estado do recurso opcional Recall ("Enabled"/"Disabled"); null = não existe nesta versão.</summary>
    public string? RecallState { get; set; }

    private int _next;

    public static FakeProcessRunner WithWindowsDefaults(InMemoryRegistry registry)
    {
        var r = new FakeProcessRunner(registry);
        r.Schemes[PowerPlanTweak.BalancedGuid] = NewScheme(PowerPlanTweak.BalancedGuid, "Balanced");
        r.Schemes[PowerPlanTweak.HighPerformanceGuid] = NewScheme(PowerPlanTweak.HighPerformanceGuid, "High performance");
        r.Templates[PowerPlanTweak.UltimateGuid] = NewScheme(PowerPlanTweak.UltimateGuid, "Ultimate Performance");
        registry.Seed(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", RegistryValueData.DWord(1));
        return r;
    }

    /// <summary>Valores típicos de fábrica: nenhum igual ao alvo do app, para o teste ver a mudança e a volta.</summary>
    private static Scheme NewScheme(string guid, string name)
    {
        var s = new Scheme { Guid = guid, Name = name };
        foreach (var def in PowerPlanSettings.All)
        {
            uint initial = def.Timeout ? 600u : def.AtLeast ? 1u : def.Value == 0 ? 3u : 0u;
            s.Settings[def.Setting] = (def.Subgroup, initial, def.Timeout ? 300u : initial);
        }
        // C-states: presentes para o teste garantir que nunca mudam.
        s.Settings[PowerPlanSettings.ProcessorIdleDisable] = (PowerPlanSettings.SubProcessor, 0, 0);
        return s;
    }

    public Task<ShellResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, Encoding? outputEncoding, CancellationToken ct)
    {
        Calls.Add((fileName, arguments));
        string exe = Path.GetFileName(fileName).ToLowerInvariant();
        return Task.FromResult(exe switch
        {
            "powercfg.exe" or "powercfg" => PowerCfg(arguments),
            "sc.exe" or "sc" => Ok(),
            "bcdedit.exe" or "bcdedit" => BcdEdit(arguments),
            "powershell.exe" or "powershell" => PowerShell(arguments),
            _ => UnexpectedCall(fileName, arguments)
        });
    }

    /// <summary>16.6: bcdedit na entrada padrão, gravando no BCD do registro em memória como o Windows faria.</summary>
    private ShellResult BcdEdit(IReadOnlyList<string> a)
    {
        var entry = registry.GetValue(RegHive.LocalMachine, BootMenuTweak.BootManager, "Element")?.Text;
        if (entry is null || a.Count < 3 || a[1] != "{default}" || a[2] != "bootmenupolicy") return UnexpectedCall("bcdedit.exe", a);
        string path = $@"BCD00000000\Objects\{entry}\Elements\{BootMenuTweak.PolicyElement}";
        if (a[0] == "/deletevalue")
        {
            // O bcdedit apaga o elemento inteiro; a entrada some do registro montado quando fica vazia.
            registry.DeleteValue(RegHive.LocalMachine, path, "Element");
            foreach (var k in new[] { path, $@"BCD00000000\Objects\{entry}\Elements", $@"BCD00000000\Objects\{entry}" })
                if (registry.KeyExists(RegHive.LocalMachine, k) && registry.IsKeyEmpty(RegHive.LocalMachine, k)) registry.DeleteEmptyKey(RegHive.LocalMachine, k);
            return Ok();
        }
        if (a[0] == "/set" && a.Count == 4 && a[3] is "legacy" or "standard")
        {
            byte[] bytes = new byte[8];
            if (a[3] == "standard") bytes[0] = 1;
            registry.Seed(RegHive.LocalMachine, path, "Element", RegistryValueData.FromObject(bytes, Microsoft.Win32.RegistryValueKind.Binary));
            return Ok();
        }
        return UnexpectedCall("bcdedit.exe", a);
    }

    private ShellResult UnexpectedCall(string fileName, IReadOnlyList<string> args)
    {
        Unexpected.Add($"{fileName} {string.Join(' ', args)}");
        return new ShellResult(1, string.Empty, "executável não simulado", false);
    }

    private static ShellResult Ok(string output = "") => new(0, output, string.Empty, false);
    private static ShellResult Fail(string error) => new(1, string.Empty, error, false);

    private string Resolve(string scheme) => scheme.Equals("SCHEME_CURRENT", StringComparison.OrdinalIgnoreCase) ? Active : scheme.ToLowerInvariant();

    private ShellResult PowerCfg(IReadOnlyList<string> a)
    {
        if (a.Count == 0) return Fail("sem argumentos");
        string cmd = a[0].ToLowerInvariant().Replace('-', '/');
        switch (cmd)
        {
            case "/list":
            case "/l":
            {
                var sb = new StringBuilder("Existing Power Schemes (* Active)\n-----------------------------------\n");
                foreach (var s in Schemes.Values)
                    sb.Append($"Power Scheme GUID: {s.Guid}  ({s.Name}){(s.Guid.Equals(Active, StringComparison.OrdinalIgnoreCase) ? " *" : string.Empty)}\n");
                return Ok(sb.ToString());
            }
            case "/qh":
            case "/q":
            {
                var guid = Resolve(a.Count > 1 ? a[1] : "SCHEME_CURRENT");
                if (!Schemes.TryGetValue(guid, out var s)) return Fail("plano inexistente");
                var sb = new StringBuilder($"Power Scheme GUID: {s.Guid}  ({s.Name})\n");
                foreach (var group in s.Settings.GroupBy(x => x.Value.Sub))
                {
                    sb.Append($"  Subgroup GUID: {group.Key}  (Subgrupo)\n");
                    foreach (var (setting, v) in group)
                        sb.Append($"    Power Setting GUID: {setting}  (Config)\n")
                          .Append($"    Current AC Power Setting Index: 0x{v.Ac:x8}\n")
                          .Append($"    Current DC Power Setting Index: 0x{v.Dc:x8}\n");
                }
                return Ok(sb.ToString());
            }
            case "/duplicatescheme":
            {
                var src = a.Count > 1 ? a[1].ToLowerInvariant() : string.Empty;
                var from = Schemes.GetValueOrDefault(src) ?? Templates.GetValueOrDefault(src);
                if (from is null) return Fail("modelo inexistente");
                var guid = $"aaaaaaaa-0000-4000-8000-{++_next:000000000000}";
                Schemes[guid] = new Scheme
                {
                    Guid = guid, Name = from.Name,
                    Settings = new Dictionary<string, (string, uint, uint)>(from.Settings, StringComparer.OrdinalIgnoreCase)
                };
                return Ok($"Power Scheme GUID: {guid}  ({from.Name})\n");
            }
            case "/changename":
                if (a.Count < 3 || !Schemes.TryGetValue(a[1], out var renamed)) return Fail("plano inexistente");
                renamed.Name = a[2];
                return Ok();
            case "/setactive":
            case "/s":
            {
                var guid = Resolve(a.Count > 1 ? a[1] : string.Empty);
                if (!Schemes.ContainsKey(guid)) return Fail("plano inexistente");
                Active = guid;
                return Ok();
            }
            case "/delete":
            case "/d":
                if (a.Count < 2 || !Schemes.ContainsKey(a[1])) return Fail("plano inexistente");
                if (a[1].Equals(Active, StringComparison.OrdinalIgnoreCase)) return Fail("não é possível apagar o plano ativo");
                Schemes.Remove(a[1]);
                return Ok();
            case "/setacvalueindex":
            case "/setdcvalueindex":
            {
                if (a.Count < 5) return Fail("argumentos insuficientes");
                var guid = Resolve(a[1]);
                if (!Schemes.TryGetValue(guid, out var s) || !s.Settings.TryGetValue(a[3], out var cur)) return Fail("configuração inexistente");
                uint value = uint.Parse(a[4], CultureInfo.InvariantCulture);
                s.Settings[a[3]] = cmd == "/setacvalueindex" ? (cur.Sub, value, cur.Dc) : (cur.Sub, cur.Ac, value);
                return Ok();
            }
            case "/hibernate":
            case "/h":
            {
                bool on = a.Count > 1 && a[1].Equals("on", StringComparison.OrdinalIgnoreCase);
                registry.Seed(RegHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled", RegistryValueData.DWord(on ? 1u : 0u));
                return Ok();
            }
            default:
                Unexpected.Add("powercfg " + string.Join(' ', a));
                return Fail("comando do powercfg não simulado");
        }
    }

    private ShellResult PowerShell(IReadOnlyList<string> a)
    {
        int i = a.ToList().FindIndex(x => x.Equals("-EncodedCommand", StringComparison.OrdinalIgnoreCase));
        string script = i >= 0 && i + 1 < a.Count ? Encoding.Unicode.GetString(Convert.FromBase64String(a[i + 1])) : string.Join(' ', a);
        if (script.Contains("'Recall'", StringComparison.Ordinal))
        {
            if (script.Contains("Disable-WindowsOptionalFeature", StringComparison.Ordinal)) { RecallState = "Disabled"; return Ok(); }
            if (script.Contains("Enable-WindowsOptionalFeature", StringComparison.Ordinal)) { RecallState = "Enabled"; return Ok(); }
            return Ok(RecallState ?? string.Empty);
        }
        Unexpected.Add("powershell " + script.ReplaceLineEndings(" "));
        return Fail("script não simulado");
    }

    /// <summary>Foto do estado de energia: plano ativo e todos os valores de cada plano.</summary>
    public string PowerSnapshot()
    {
        var sb = new StringBuilder($"ativo={Active}\n");
        foreach (var s in Schemes.Values.OrderBy(s => s.Guid, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append($"[{s.Guid}] {s.Name}\n");
            foreach (var (k, v) in s.Settings.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                sb.Append($"  {k} ac={v.Ac} dc={v.Dc}\n");
        }
        sb.Append($"recall={RecallState ?? "-"}\n");
        return sb.ToString();
    }
}
