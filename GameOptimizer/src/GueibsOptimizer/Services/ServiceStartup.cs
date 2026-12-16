using System.IO;

namespace GueibsOptimizer.Services;

/// <summary>
/// Regras de quais serviços aparecem na Inicialização (3.6). Só serviços de programas (não drivers) de outros
/// fabricantes com início Automático. Fora da lista para sempre: tudo da Microsoft, segurança (antivírus, firewall),
/// anti-cheat, acesso remoto (do Windows ou de outros fabricantes) e os serviços de rede que o dono do PC proibiu de tocar.
/// </summary>
public static class ServiceStartup
{
    public const int Automatic = 2;
    public const int Manual = 3;

    private const int Win32OwnProcess = 0x10, Win32ShareProcess = 0x20, UserService = 0x40;

    public static readonly IReadOnlySet<string> Forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Proibidos pelo dono do PC (rede e acesso remoto).
        "TermService", "UmRdpService", "SessionEnv", "Dnscache", "Dhcp", "NlaSvc", "LanmanWorkstation", "Netman", "wlansvc",
        "Tcpip", "RemoteAccess",
        // Segurança e atualização do Windows.
        "WinDefend", "MpsSvc", "wuauserv", "SecurityHealthService", "WdNisSvc", "Sense",
        // Anti-cheat: sem eles o jogo não abre ou a conta é marcada.
        "vgc", "vgk", "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "FACEIT", "FACEITService", "ESEADriver2",
        "PnkBstrA", "PnkBstrB", "mhyprot", "mhyprot2", "mhyprot3", "EAAntiCheatService", "nProtect", "GameGuard", "xhunter1",
        "ACE-BASE", "AntiCheatExpert",
        // Acesso remoto de outros fabricantes: desligar pode cortar o acesso a este PC.
        "Parsec", "AnyDesk", "TeamViewer", "RustDesk", "chromoting", "SplashtopRemoteService", "vncserver", "tvnserver",
        "uvnc_service", "nxservice", "ZeroTierOneService", "Tailscale", "LogMeIn", "ScreenConnect", "Sunshine", "MeshAgent"
    };

    private static readonly string[] BlockedWords =
        ["anticheat", "anti-cheat", "anti cheat", "antivirus", "anti-virus", "antimalware", "anti-malware", "firewall", "defender", "security", "endpoint", "vanguard", "remote", "vnc"];

    /// <summary>Serviço de programa (próprio ou compartilhado, não de usuário) com início Automático ou já passado para Manual.</summary>
    public static bool IsKind(int start, int type) =>
        start is Automatic or Manual && (type & (Win32OwnProcess | Win32ShareProcess)) != 0 && (type & UserService) == 0 && (type & 0x0F) == 0;

    public static bool Blocked(string name, string displayName) =>
        Forbidden.Contains(name) ||
        BlockedWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase) || displayName.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>De outro fabricante: assinado por alguém que não é a Microsoft, ou sem assinatura e fora da pasta do Windows.</summary>
    public static bool IsThirdParty(string? publisher, string? executable, string? windowsDir = null)
    {
        if (publisher is { Length: > 0 }) return !publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(executable)) return false;
        windowsDir ??= Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var full = Path.GetFullPath(executable);
        return !full.StartsWith(Path.TrimEndingDirectorySeparator(windowsDir) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
