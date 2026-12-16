using System.IO;
using System.Management;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GueibsOptimizer.Services;

public sealed record PeripheralVendor(string Vid, string Name, string Software, string Url);
public sealed record OpenMouseInfo(string Url, string License, string Note);

public sealed class PeripheralSourcesFile
{
    public int Version { get; set; } = 1;
    public string Notes { get; set; } = string.Empty;
    public List<string> Hosts { get; set; } = [];
    public List<PeripheralVendor> Vendors { get; set; } = [];
    public OpenMouseInfo? OpenMouse { get; set; }
}

/// <summary>Um mouse visto pelo Windows (VID/PID do PNPDeviceID).</summary>
public sealed record DetectedMouse(string Vid, string Pid, PeripheralVendor? Vendor);

/// <summary>
/// 13.16: identifica o fabricante do mouse pelo VID e aponta o software oficial (Data/peripheral-sources.json).
/// Só lê o que o Windows já sabe do dispositivo; nunca grava no mouse e não usa WebHID.
/// </summary>
public static partial class PeripheralSources
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static readonly Lazy<PeripheralSourcesFile> Lazy = new(() =>
    {
        var f = Parse(SafeLinks.ReadEmbedded("peripheral-sources.json"));
        SafeLinks.AddHosts(f.Hosts);
        return f;
    });

    public static PeripheralSourcesFile Default => Lazy.Value;

    [GeneratedRegex(@"^[0-9A-F]{4}$")]
    private static partial Regex Hex4();

    [GeneratedRegex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPid();

    /// <summary>Schema fechado; VIDs únicos; todo link é https de um host da própria lista.</summary>
    public static PeripheralSourcesFile Parse(string json)
    {
        PeripheralSourcesFile? f;
        try { f = JsonSerializer.Deserialize<PeripheralSourcesFile>(json, Options); }
        catch (JsonException ex) { throw new InvalidDataException($"peripheral-sources.json inválido: {ex.Message}"); }
        if (f is null || f.OpenMouse is null) throw new InvalidDataException("peripheral-sources.json incompleto");
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in f.Hosts)
            if (h.Length == 0 || h.Contains('/') || h.Contains(':') || h.Contains('*') || !hosts.Add(h)) throw new InvalidDataException($"host inválido ou repetido: {h}");
        var vids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in f.Vendors)
        {
            if (!Hex4().IsMatch(v.Vid) || !vids.Add(v.Vid)) throw new InvalidDataException($"VID inválido ou repetido: {v.Vid}");
            if (string.IsNullOrWhiteSpace(v.Name) || string.IsNullOrWhiteSpace(v.Software)) throw new InvalidDataException($"{v.Vid}: sem nome");
            CheckUrl(v.Url, hosts);
        }
        CheckUrl(f.OpenMouse.Url, ["github.com"]);
        return f;
    }

    private static void CheckUrl(string url, ICollection<string> hosts)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo) || !hosts.Contains(u.Host))
            throw new InvalidDataException($"link fora da allowlist: {url}");
    }

    /// <summary>VID/PID de um PNPDeviceID ("HID\VID_046D&amp;PID_C08B&amp;MI_00\...").</summary>
    public static (string Vid, string Pid)? ParseDeviceId(string? pnpId)
    {
        var m = VidPid().Match(pnpId ?? string.Empty);
        return m.Success ? (m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant()) : null;
    }

    public static IReadOnlyList<DetectedMouse> Identify(IEnumerable<string?> pnpIds, PeripheralSourcesFile file) =>
        pnpIds.Select(ParseDeviceId).Where(x => x is not null).Select(x => x!.Value).Distinct()
            .Select(x => new DetectedMouse(x.Vid, x.Pid, file.Vendors.FirstOrDefault(v => v.Vid == x.Vid))).ToList();

    /// <summary>PNPDeviceID dos dispositivos apontadores (Win32_PointingDevice), só leitura.</summary>
    public static IReadOnlyList<string?> ReadPointingDevices()
    {
        var list = new List<string?>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_PointingDevice");
            foreach (ManagementObject o in s.Get()) using (o) list.Add(o["PNPDeviceID"]?.ToString());
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
        return list;
    }
}
