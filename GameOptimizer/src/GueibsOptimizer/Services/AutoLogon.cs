using System.Runtime.InteropServices;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

/// <summary>Segredos do LSA (o mesmo cofre que o Autologon da Sysinternals usa). Os testes passam um cofre em memória.</summary>
public interface ILsaSecrets
{
    /// <summary>Grava o segredo; null apaga.</summary>
    void Store(string key, string? value);
}

public sealed record AutoLogonResult(bool Success, bool Simulated, string Message);

/// <summary>
/// Fase 17 (página "Por sua conta"): entrada automática no Windows. A senha nunca vai para o registro em texto puro,
/// nem para o log ou o backup: fica no segredo "DefaultPassword" do LSA. O desfazer (IUndoProvider) volta os valores do
/// Winlogon ao que eram, apaga o segredo e devolve o Windows Hello obrigatório se ele estava ligado.
/// </summary>
public sealed class AutoLogonService(TweakContext ctx, ILsaSecrets lsa) : IUndoProvider
{
    public const string UndoId = "risco.autologon";
    public const string WinlogonKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    public const string PasswordLessKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
    public const string SecretName = "DefaultPassword";
    public const string BackupKey = "lsa-secret";

    public bool IsEnabled() => ctx.Registry.Read(RegHive.LocalMachine, WinlogonKey, "AutoAdminLogon")?.Text == "1";

    public string? CurrentUser() => ctx.Registry.Read(RegHive.LocalMachine, WinlogonKey, "DefaultUserName")?.Text;

    /// <summary>Liga a entrada automática para a conta. "domain" é o nome do PC para contas locais.</summary>
    public AutoLogonResult Enable(string user, string domain, string password)
    {
        user = user.Trim();
        if (user.Length == 0) return new(false, false, "Informe o nome da conta.");
        if (ctx.DryRun)
            return new(true, true, $"Simulação: a entrada automática seria ligada para {user}; a senha iria para o cofre do LSA.");

        ctx.Registry.Set(UndoId, RegHive.LocalMachine, WinlogonKey, "AutoAdminLogon", RegistryValueData.String("1"));
        ctx.Registry.Set(UndoId, RegHive.LocalMachine, WinlogonKey, "DefaultUserName", RegistryValueData.String(user));
        ctx.Registry.Set(UndoId, RegHive.LocalMachine, WinlogonKey, "DefaultDomainName", RegistryValueData.String(domain));
        // Senha em texto puro no registro tem prioridade sobre o LSA: sai (o backup guarda o valor antigo para o desfazer).
        if (ctx.Registry.Read(RegHive.LocalMachine, WinlogonKey, SecretName) is not null)
            ctx.Registry.DeleteValue(UndoId, RegHive.LocalMachine, WinlogonKey, SecretName);
        // Windows 11: "só Windows Hello" impede a entrada por senha.
        if (ctx.Registry.Read(RegHive.LocalMachine, PasswordLessKey, "DevicePasswordLessBuildVersion")?.Number is > 0)
            ctx.Registry.Set(UndoId, RegHive.LocalMachine, PasswordLessKey, "DevicePasswordLessBuildVersion", RegistryValueData.DWord(0));

        lsa.Store(SecretName, password);
        ctx.SaveCustomBackup(UndoId, BackupKey, "gravado", "Senha da entrada automática no cofre do LSA");
        ctx.Logger.Info($"Entrada automática ligada para {user}.");
        return new(true, false, $"Entrada automática ligada para {user}. Vale a partir da próxima vez que o PC ligar.");
    }

    public bool CanUndo(string id) => id == UndoId;

    public string DisplayName(string id) => "Entrada automática no Windows";

    public Task UndoAsync(string id)
    {
        ctx.Registry.Restore(UndoId);
        if (!ctx.DryRun)
        {
            lsa.Store(SecretName, null);
            ctx.Backup.RemoveTweak(UndoId);
        }
        return Task.CompletedTask;
    }
}

/// <summary>Cofre real: LsaStorePrivateData com POLICY_CREATE_SECRET (pede administrador).</summary>
public sealed class LsaSecrets : ILsaSecrets
{
    private const uint PolicyCreateSecret = 0x00000020;

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaUnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaObjectAttributes
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll")]
    private static extern uint LsaOpenPolicy(IntPtr systemName, ref LsaObjectAttributes attributes, uint access, out IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern uint LsaStorePrivateData(IntPtr policy, ref LsaUnicodeString keyName, IntPtr privateData);

    [DllImport("advapi32.dll")]
    private static extern uint LsaClose(IntPtr policy);

    [DllImport("advapi32.dll")]
    private static extern int LsaNtStatusToWinError(uint status);

    private const uint StatusObjectNameNotFound = 0xC0000034;

    public void Store(string key, string? value)
    {
        var attributes = new LsaObjectAttributes { Length = Marshal.SizeOf<LsaObjectAttributes>() };
        uint status = LsaOpenPolicy(IntPtr.Zero, ref attributes, PolicyCreateSecret, out var policy);
        if (status != 0) throw new InvalidOperationException($"O Windows recusou abrir o cofre do LSA (erro {LsaNtStatusToWinError(status)}).");
        var name = Alloc(key);
        var data = value is null ? (LsaUnicodeString?)null : Alloc(value);
        IntPtr dataPtr = IntPtr.Zero;
        try
        {
            if (data is { } d)
            {
                dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<LsaUnicodeString>());
                Marshal.StructureToPtr(d, dataPtr, false);
            }
            status = LsaStorePrivateData(policy, ref name, dataPtr);
            // Apagar um segredo que não existe não é erro.
            if (status != 0 && !(value is null && status == StatusObjectNameNotFound))
                throw new InvalidOperationException($"O Windows recusou gravar no cofre do LSA (erro {LsaNtStatusToWinError(status)}).");
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            Free(name);
            if (data is { } d) Free(d);
            LsaClose(policy);
        }
    }

    private static LsaUnicodeString Alloc(string s) => new()
    {
        Buffer = Marshal.StringToHGlobalUni(s),
        Length = (ushort)(s.Length * 2),
        MaximumLength = (ushort)((s.Length + 1) * 2)
    };

    /// <summary>Zera a memória antes de liberar (a senha não fica solta na memória do processo).</summary>
    private static void Free(LsaUnicodeString s)
    {
        for (int i = 0; i < s.MaximumLength; i++) Marshal.WriteByte(s.Buffer, i, 0);
        Marshal.FreeHGlobal(s.Buffer);
    }
}
