using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte atualizacao: o caminho do botão "Procurar e instalar atualização" de ponta a ponta, com a release publicada no
/// GitHub. Procura a última versão, baixa, confere o SHA-256 e roda o instalador com os mesmos argumentos silenciosos,
/// esperando ele terminar. Só roda se o Gueibs Optimizer já estiver instalado (senão é Pulado). Quando a versão
/// instalada já é a última, reinstala a mesma versão por cima, que é o que o instalador faz numa atualização.
/// </summary>
public sealed partial class SelfTestRunner
{
    public const string InstalledAppKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7C1E2B54-3F8A-4D6B-9E21-5A0C8D4F6B13}_is1";

    private async Task AtualizacaoSuiteAsync()
    {
        int? installerExit = null;
        var updates = new UpdateService(_logger, _options.DryRun)
        {
            // Mesmo Process.Start do botão, mas o autoteste espera o instalador terminar para medir o depois.
            StartProcess = psi =>
            {
                using var p = Process.Start(psi);
                if (p is null) return false;
                if (!p.WaitForExit(TimeSpan.FromMinutes(15))) return false;
                installerExit = p.ExitCode;
                return true;
            }
        };

        UpdateRelease? release = null;
        await Test("atualizacao.procurar", async r =>
        {
            var check = await updates.CheckAsync().ConfigureAwait(false);
            r.Evidence["versao_em_uso"] = UpdateService.Display(check.Current);
            r.Evidence["ultima_no_github"] = check.Release?.Tag ?? "nenhuma";
            r.Evidence["resultado"] = $"{check.Outcome}: {check.Message}";
            r.Evidence["digest_do_github"] = check.Release?.ApiDigest ?? "não informado";
            release = check.Release;
            if (check.Outcome == UpdateCheckOutcome.Failed || release is null) r.Fail("Não achei a última release com instalador e .sha256.");
        }).ConfigureAwait(false);
        if (release is null) return;

        string? installedBefore = InstalledVersion();
        if (installedBefore is null)
        {
            Skip("atualizacao.instalar", SelfTestStatus.Pulado, "O Gueibs Optimizer não está instalado neste PC: o autoteste não instala nada que a pessoa não tinha.");
            return;
        }

        string? setup = null;
        await Test("atualizacao.baixar-conferir", async r =>
        {
            setup = await updates.DownloadAsync(release, null).ConfigureAwait(false);
            r.Evidence["arquivo"] = setup is null ? "(simulação)" : Path.GetFileName(setup);
            if (setup is null) { r.Note("Simulação: nada foi baixado."); return; }
            r.Evidence["tamanho_bytes"] = new FileInfo(setup).Length;
            r.Evidence["sha256"] = Sha256Of(setup);
            if (release.ApiDigest is { } d && d != Sha256Of(setup)) r.Fail("O arquivo entregue não tem o SHA-256 informado pelo GitHub.");
        }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        if (setup is null && !_options.DryRun) return;

        await Test("atualizacao.instalar", async r =>
        {
            await Task.Yield();
            string exe = Path.Combine(InstallLocation() ?? "", "GueibsOptimizer.exe");
            r.Evidence["versao_instalada_antes"] = installedBefore;
            r.Evidence["exe_antes"] = Describe(exe);
            r.Evidence["argumentos"] = string.Join(' ', UpdateService.SilentArguments);
            bool started = updates.StartInstaller(setup);
            if (_options.DryRun) { r.Note("Simulação: o instalador não foi executado."); return; }
            r.Evidence["instalador_terminou"] = started;
            r.Evidence["codigo_de_saida"] = installerExit?.ToString() ?? "sem código";
            string? after = InstalledVersion();
            r.Evidence["versao_instalada_depois"] = after ?? "não instalado";
            r.Evidence["exe_depois"] = Describe(exe);
            r.Evidence["sha256_do_exe_depois"] = File.Exists(exe) ? Sha256Of(exe) : "ausente";
            r.Evidence["app_aberto_depois"] = Process.GetProcessesByName("GueibsOptimizer").Any(p => SamePath(p, exe));
            if (!started) r.Fail("O instalador não abriu ou passou de 15 minutos.");
            else if (installerExit != 0) r.Fail($"O instalador terminou com o código {installerExit}.");
            if (after is null || UpdateService.ParseTag(after) != release.Version)
                r.Fail($"Depois do instalador, a versão registrada é {after ?? "nenhuma"} em vez de {UpdateService.Display(release.Version)}.");
            if (!File.Exists(exe)) r.Fail("O executável instalado sumiu.");
        }, TimeSpan.FromMinutes(16)).ConfigureAwait(false);
    }

    private static string? InstalledVersion() => ReadInstalled("DisplayVersion");
    private static string? InstallLocation() => ReadInstalled("InstallLocation");

    private static string? ReadInstalled(string name)
    {
        using var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
            .OpenSubKey(InstalledAppKey);
        return key?.GetValue(name) as string;
    }

    private static string Sha256Of(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    private static string Describe(string exe) =>
        File.Exists(exe) ? $"{new FileInfo(exe).Length} bytes, gravado {File.GetLastWriteTime(exe):yyyy-MM-dd HH:mm:ss}" : "ausente";

    private static bool SamePath(Process p, string exe)
    {
        try { return string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
        finally { p.Dispose(); }
    }
}
