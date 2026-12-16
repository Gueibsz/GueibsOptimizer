using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed record NetAdapterInfo(string Name, string Description, int IfIndex, bool IsDefaultRoute);

/// <summary>Uma propriedade avançada do driver (Get-NetAdapterAdvancedProperty).</summary>
public sealed record NetAdapterProperty(string Keyword, string DisplayName, string Value, string DisplayValue, IReadOnlyList<string> ValidValues);

/// <summary>Uma mudança proposta ou feita: valor de antes e de depois (o "de antes" é o que o desfazer devolve).</summary>
public sealed record NetAdapterChange(string Keyword, string DisplayName, string From, string To);

/// <summary>
/// 13.6: propriedades do adaptador de rede. Só as da lista fechada, só se o driver expõe e aceita o valor,
/// nunca velocidade/duplex. Os valores originais ficam guardados em arquivo antes de qualquer mudança.
/// </summary>
public static partial class NetworkAdapterTuning
{
    /// <summary>Palavra-chave especial para "Permitir que o computador desligue este dispositivo".</summary>
    public const string PowerKeyword = "PowerManagement:AllowComputerToTurnOffDevice";

    /// <summary>Palavra-chave → valor desligado. *LsoV2*/*EEE são palavras-chave padrão da Microsoft (NDIS);
    /// as outras duas são de fabricantes e só aparecem se o driver as expõe.</summary>
    public static readonly IReadOnlyDictionary<string, string> Allowed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["*LsoV2IPv4"] = "0",
        ["*LsoV2IPv6"] = "0",
        ["*EEE"] = "0",
        ["EnableGreenEthernet"] = "0",
        ["PowerSavingMode"] = "0",
    };

    /// <summary>Nunca mexidas: velocidade e duplex podem derrubar o link.</summary>
    public static readonly IReadOnlySet<string> Forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "*SpeedDuplex", "SpeedDuplex", "*PhyType" };

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    [GeneratedRegex(@"^-?\d{1,6}$")]
    private static partial Regex NumericValue();

    public static bool IsSafeValue(string keyword, string value) =>
        keyword == PowerKeyword ? value is "Enabled" or "Disabled" : NumericValue().IsMatch(value);

    // ---------- leitura (parsers) ----------

    private sealed record RawAdapter(string? Name, string? Description, int IfIndex, bool IsDefaultRoute);
    private sealed record RawProperty(string? Keyword, string? Name, string? Value, string? Display, JsonElement Valid);
    private sealed record RawRead(JsonElement Properties, string? AllowTurnOff);

    public static IReadOnlyList<NetAdapterInfo> ParseAdapters(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        using var doc = JsonDocument.Parse(json);
        var items = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return items.Where(e => e.ValueKind == JsonValueKind.Object)
            .Select(e => e.Deserialize<RawAdapter>(Json)!)
            .Where(a => !string.IsNullOrWhiteSpace(a.Name) && a.IfIndex > 0)
            .Select(a => new NetAdapterInfo(a.Name!, a.Description ?? string.Empty, a.IfIndex, a.IsDefaultRoute))
            .ToList();
    }

    public static (IReadOnlyList<NetAdapterProperty> Properties, string? AllowTurnOff) ParseProperties(string json)
    {
        var raw = JsonSerializer.Deserialize<RawRead>(json, Json) ?? throw new InvalidDataException("Saída vazia.");
        var list = new List<NetAdapterProperty>();
        var props = raw.Properties.ValueKind switch
        {
            JsonValueKind.Array => raw.Properties.EnumerateArray().ToList(),
            JsonValueKind.Object => [raw.Properties],
            _ => []
        };
        foreach (var e in props)
        {
            var p = e.Deserialize<RawProperty>(Json)!;
            if (string.IsNullOrWhiteSpace(p.Keyword)) continue;
            var valid = p.Valid.ValueKind switch
            {
                JsonValueKind.Array => p.Valid.EnumerateArray().Select(v => v.ToString()).ToList(),
                JsonValueKind.String or JsonValueKind.Number => [p.Valid.ToString()],
                _ => new List<string>()
            };
            list.Add(new NetAdapterProperty(p.Keyword!, p.Name ?? p.Keyword!, p.Value ?? string.Empty, p.Display ?? string.Empty, valid));
        }
        string? turnOff = raw.AllowTurnOff is "Enabled" or "Disabled" ? raw.AllowTurnOff : null;
        return (list, turnOff);
    }

    /// <summary>O que seria mudado: só propriedades da lista, expostas pelo driver, que aceitam o valor desligado e ainda não estão nele.</summary>
    public static IReadOnlyList<NetAdapterChange> Plan(IReadOnlyList<NetAdapterProperty> properties, string? allowTurnOff)
    {
        var changes = new List<NetAdapterChange>();
        foreach (var p in properties)
        {
            if (Forbidden.Contains(p.Keyword) || !Allowed.TryGetValue(p.Keyword, out var off)) continue;
            if (p.ValidValues.Count == 0 || !p.ValidValues.Contains(off)) continue;
            if (p.Value == off || !IsSafeValue(p.Keyword, p.Value)) continue;
            changes.Add(new NetAdapterChange(p.Keyword, p.DisplayName, p.Value, off));
        }
        if (allowTurnOff == "Enabled")
            changes.Add(new NetAdapterChange(PowerKeyword, "Permitir que o computador desligue este dispositivo para economizar energia", "Enabled", "Disabled"));
        return changes;
    }

    // ---------- scripts (nome sempre por PsQuote e -eq; números conferidos) ----------

    private const string Header = "$ProgressPreference = 'SilentlyContinue'\n$ErrorActionPreference = 'Stop'\n";

    public static string ListScript() => Header + """
        $def = @(Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty InterfaceIndex)
        $a = @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' } | ForEach-Object {
            [pscustomobject]@{ name = $_.Name; description = $_.InterfaceDescription; ifIndex = [int]$_.ifIndex; isDefaultRoute = ($def -contains $_.ifIndex) } })
        ConvertTo-Json -InputObject $a -Compress
        """;

    private static string Resolve(string adapterName) =>
        $"$ad = @(Get-NetAdapter -ErrorAction Stop | Where-Object {{ $_.Name -eq {Shell.PsQuote(adapterName)} }})\n" +
        "if ($ad.Count -ne 1) { throw 'Adaptador não encontrado.' }\n" +
        "$n = [System.Management.Automation.WildcardPattern]::Escape($ad[0].Name)\n";

    public static string ReadScript(string adapterName) => Header + Resolve(adapterName) + """
        $p = @(Get-NetAdapterAdvancedProperty -Name $n -ErrorAction SilentlyContinue | ForEach-Object {
            [pscustomobject]@{ keyword = $_.RegistryKeyword; name = $_.DisplayName; value = [string]($_.RegistryValue -join ','); display = $_.DisplayValue; valid = @($_.ValidRegistryValues | ForEach-Object { [string]$_ }) } })
        $pm = Get-NetAdapterPowerManagement -Name $n -ErrorAction SilentlyContinue
        [pscustomobject]@{ properties = $p; allowTurnOff = [string]$pm.AllowComputerToTurnOffDevice } | ConvertTo-Json -Depth 4 -Compress
        """;

    /// <summary>Script que deixa cada propriedade no valor <paramref name="useTo"/> (true = aplicar, false = voltar ao original).</summary>
    public static string WriteScript(string adapterName, IReadOnlyList<NetAdapterChange> changes, bool useTo)
    {
        var sb = new System.Text.StringBuilder(Header + Resolve(adapterName));
        foreach (var c in changes)
        {
            string value = useTo ? c.To : c.From;
            if (c.Keyword == PowerKeyword)
            {
                if (!IsSafeValue(c.Keyword, value)) throw new InvalidDataException($"Valor recusado: {value}");
                sb.Append($"Set-NetAdapterPowerManagement -Name $n -AllowComputerToTurnOffDevice {Shell.PsQuote(value)}\n");
                continue;
            }
            if (Forbidden.Contains(c.Keyword) || !Allowed.ContainsKey(c.Keyword)) throw new InvalidDataException($"Propriedade fora da lista: {c.Keyword}");
            if (!IsSafeValue(c.Keyword, value)) throw new InvalidDataException($"Valor recusado: {value}");
            sb.Append($"Set-NetAdapterAdvancedProperty -Name $n -RegistryKeyword {Shell.PsQuote(c.Keyword)} -RegistryValue {Shell.PsQuote(value)}\n");
        }
        return sb.ToString();
    }

    // ---------- sessão remota ----------

    private const int SM_REMOTESESSION = 0x1000;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    /// <summary>true numa sessão de Área de Trabalho Remota (SM_REMOTESESSION).</summary>
    public static bool IsRemoteSession() => GetSystemMetrics(SM_REMOTESESSION) != 0;
}

/// <summary>Originais guardados por adaptador (arquivo JSON). O primeiro valor visto é o que fica: reaplicar não troca o original.</summary>
public sealed class NetAdapterBackupStore(string path)
{
    public static string DefaultPath => Path.Combine(AppPaths.DataDirectory, "network-adapter-backup.json");

    public Dictionary<string, List<NetAdapterChange>> Load()
    {
        if (!File.Exists(path)) return new(StringComparer.Ordinal);
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, List<NetAdapterChange>>>(File.ReadAllText(path)) is { } d
                ? new(d, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        }
        catch (JsonException) { return new(StringComparer.Ordinal); }
    }

    public IReadOnlyList<NetAdapterChange> Get(string adapter) => Load().GetValueOrDefault(adapter) ?? [];

    public void Remember(string adapter, IEnumerable<NetAdapterChange> changes)
    {
        var all = Load();
        var list = all.GetValueOrDefault(adapter) ?? [];
        foreach (var c in changes)
        {
            int i = list.FindIndex(x => x.Keyword == c.Keyword);
            if (i < 0) list.Add(c);
            else list[i] = list[i] with { To = c.To }; // o original (From) não muda
        }
        all[adapter] = list;
        Save(all);
    }

    public void Forget(string adapter)
    {
        var all = Load();
        if (all.Remove(adapter)) Save(all);
    }

    private void Save(Dictionary<string, List<NetAdapterChange>> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>
/// Proteção de 60 s: depois de aplicar, espera a pessoa confirmar. Sem confirmação (por exemplo, a rede caiu e ela
/// não consegue clicar, ou está num acesso remoto que caiu), volta tudo ao original sozinho. O relógio é injetado.
/// </summary>
public sealed class RevertGuard(Func<TimeSpan, CancellationToken, Task> delay)
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private TaskCompletionSource<bool>? _confirm;

    public bool IsWaiting => _confirm is { Task.IsCompleted: false };

    /// <summary>true se a pessoa confirmou dentro do prazo; false se o prazo acabou (ou foi recusado).</summary>
    public async Task<bool> WaitAsync(CancellationToken ct = default)
    {
        _confirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = delay(Window, cts.Token);
        var done = await Task.WhenAny(_confirm.Task, timer).ConfigureAwait(false);
        cts.Cancel();
        bool kept = done == _confirm.Task && _confirm.Task.Result;
        _confirm.TrySetResult(false);
        return kept;
    }

    public void Confirm() => _confirm?.TrySetResult(true);
    public void Reject() => _confirm?.TrySetResult(false);
}

/// <summary>Executor do PowerShell (os testes trocam por um fake; nada roda no PC durante o dotnet test).</summary>
public interface INetAdapterShell
{
    Task<ShellResult> ReadAsync(string script);
    Task<ShellResult> WriteAsync(string description, string script);
}

public sealed class NetAdapterShell(Shell shell) : INetAdapterShell
{
    public Task<ShellResult> ReadAsync(string script) => shell.RunPowerShellAsync(script, TimeSpan.FromSeconds(60));
    public Task<ShellResult> WriteAsync(string description, string script) =>
        shell.RunPowerShellMutatingAsync(description, script, TimeSpan.FromSeconds(90));
}
