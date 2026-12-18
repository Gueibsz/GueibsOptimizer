using System.IO;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed record IsoBuildResult(bool Success, bool Simulated, string Message);

/// <summary>
/// Fase 17 (página "Por sua conta"): gera uma cópia de um ISO oficial do Windows 11 com um autounattend.xml que pula as
/// verificações de TPM, Inicialização Segura e memória e libera a conta local na instalação. O ISO original não é
/// alterado. A imagem (install.wim) não é mexida: os apps se tiram depois pelo Debloat. Gerar o ISO usa o oscdimg do
/// Windows ADK (Ferramentas de Implantação), que o app não instala.
/// </summary>
public sealed class IsoBuilder(TweakContext ctx)
{
    public static readonly string[] OscdimgCandidates =
    [
        @"Windows Kits\10\Assessment and Deployment Kit\Deployment Tools\amd64\Oscdimg\oscdimg.exe",
        @"Windows Kits\10\Assessment and Deployment Kit\Deployment Tools\x86\Oscdimg\oscdimg.exe"
    ];

    public static string? FindOscdimg()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            foreach (var rel in OscdimgCandidates)
                if (root.Length > 0 && File.Exists(Path.Combine(root, rel))) return Path.Combine(root, rel);
        return null;
    }

    /// <summary>Arquivos que um ISO de instalação do Windows precisa ter para dar boot em BIOS e UEFI.</summary>
    public static readonly string[] RequiredFiles = [@"boot\etfsboot.com", @"efi\microsoft\boot\efisys.bin", @"sources\boot.wim"];

    public static string? MissingFile(string root) =>
        RequiredFiles.FirstOrDefault(f => !File.Exists(Path.Combine(root, f)))
        ?? (File.Exists(Path.Combine(root, @"sources\install.wim")) || File.Exists(Path.Combine(root, @"sources\install.esd")) ? null : @"sources\install.wim");

    public static IReadOnlyList<string> OscdimgArgs(string source, string iso) =>
    [
        "-m", "-o", "-u2", "-udfver102", "-lWIN11",
        $"-bootdata:2#p0,e,b{Path.Combine(source, "boot", "etfsboot.com")}#pEF,e,b{Path.Combine(source, "efi", "microsoft", "boot", "efisys.bin")}",
        source, iso
    ];

    private static string Command(int order, string path) =>
        $"""
                <RunSynchronousCommand wcm:action="add">
                  <Order>{order}</Order>
                  <Path>{path}</Path>
                </RunSynchronousCommand>
        """;

    /// <summary>
    /// Arquivo de respostas: na fase windowsPE grava LabConfig (pula TPM, Inicialização Segura e memória); na fase
    /// specialize grava BypassNRO (deixa criar conta local sem internet). O resto da instalação continua com as telas normais.
    /// </summary>
    public static string Autounattend()
    {
        const string lab = @"reg add HKLM\SYSTEM\Setup\LabConfig /v {0} /t REG_DWORD /d 1 /f";
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <unattend xmlns="urn:schemas-microsoft-com:unattend" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State">
              <settings pass="windowsPE">
                <component name="Microsoft-Windows-Setup" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
                  <RunSynchronous>
            {Command(1, string.Format(lab, "BypassTPMCheck"))}
            {Command(2, string.Format(lab, "BypassSecureBootCheck"))}
            {Command(3, string.Format(lab, "BypassRAMCheck"))}
                  </RunSynchronous>
                </component>
              </settings>
              <settings pass="specialize">
                <component name="Microsoft-Windows-Deployment" processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS">
                  <RunSynchronous>
            {Command(1, @"reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OOBE /v BypassNRO /t REG_DWORD /d 1 /f")}
                  </RunSynchronous>
                </component>
              </settings>
            </unattend>
            """;
    }

    public static string MountScript(string iso) =>
        "$ProgressPreference = 'SilentlyContinue'\n" +
        $"$i = Mount-DiskImage -ImagePath {Shell.PsQuote(iso)} -PassThru\n" +
        "($i | Get-Volume).DriveLetter";

    public static string DismountScript(string iso) =>
        "$ProgressPreference = 'SilentlyContinue'\n" +
        $"Dismount-DiskImage -ImagePath {Shell.PsQuote(iso)} | Out-Null";

    /// <summary>Copia o conteúdo do ISO montado e tira o "somente leitura" que os arquivos de um ISO trazem.</summary>
    private static void CopyTree(string from, string to, IProgress<string>? progress)
    {
        var files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
        for (int n = 0; n < files.Length; n++)
        {
            var rel = Path.GetRelativePath(from, files[n]);
            var dest = Path.Combine(to, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(files[n], dest, overwrite: true);
            File.SetAttributes(dest, File.GetAttributes(dest) & ~FileAttributes.ReadOnly);
            if (n % 50 == 0) progress?.Report($"Copiando os arquivos do ISO ({n * 100 / files.Length}%)");
        }
    }

    public async Task<IsoBuildResult> BuildAsync(string sourceIso, string outputIso, IProgress<string>? progress = null)
    {
        if (!File.Exists(sourceIso)) return new(false, false, "Escolha o arquivo ISO do Windows 11.");
        if (Path.GetFullPath(sourceIso).Equals(Path.GetFullPath(outputIso), StringComparison.OrdinalIgnoreCase))
            return new(false, false, "O ISO novo precisa ter outro nome: o original não é alterado.");
        var oscdimg = FindOscdimg();
        if (ctx.DryRun)
            return new(true, true, $"Simulação: o ISO seria copiado, receberia o autounattend.xml e seria gravado em {outputIso}.");
        if (oscdimg is null)
            return new(false, false, "Falta o oscdimg. Instale o Windows ADK marcando só \"Ferramentas de Implantação\" e tente de novo.");

        var work = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputIso))!, $"GueibsISO-{Guid.NewGuid():N}");
        bool mounted = false;
        try
        {
            progress?.Report("Montando o ISO");
            var m = await ctx.Shell.RunPowerShellAsync(MountScript(sourceIso), TimeSpan.FromMinutes(2)).ConfigureAwait(false);
            mounted = m.Success;
            var letter = m.StdOut.Trim().Split('\n').LastOrDefault()?.Trim();
            if (!m.Success || letter is not { Length: 1 })
                return new(false, false, $"O Windows não conseguiu montar o ISO (código {m.ExitCode}).");
            var drive = letter + @":\";
            if (MissingFile(drive) is { } missing)
                return new(false, false, $"Esse arquivo não parece um ISO de instalação do Windows (falta {missing}).");

            Directory.CreateDirectory(work);
            await Task.Run(() => CopyTree(drive, work, progress)).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(work, "autounattend.xml"), Autounattend()).ConfigureAwait(false);

            progress?.Report("Gerando o ISO novo");
            var r = await ctx.Shell.RunMutatingAsync("Gerar o ISO personalizado", oscdimg, OscdimgArgs(work, outputIso), TimeSpan.FromMinutes(40)).ConfigureAwait(false);
            if (!r.Success) return new(false, false, $"O oscdimg falhou (código {r.ExitCode}).");
            ctx.Logger.Info($"ISO personalizado gerado em {outputIso}.");
            return new(true, false, $"ISO gerado em {outputIso}. Grave num pendrive com o Rufus ou use numa máquina virtual.");
        }
        finally
        {
            if (mounted) await ctx.Shell.RunPowerShellAsync(DismountScript(sourceIso), TimeSpan.FromMinutes(2)).ConfigureAwait(false);
            if (Directory.Exists(work))
            {
                try { Directory.Delete(work, recursive: true); }
                catch (IOException ex) { ctx.Logger.Warn($"Não consegui apagar a pasta de trabalho {work}: {ex.Message}"); }
                catch (UnauthorizedAccessException ex) { ctx.Logger.Warn($"Não consegui apagar a pasta de trabalho {work}: {ex.Message}"); }
            }
        }
    }
}
