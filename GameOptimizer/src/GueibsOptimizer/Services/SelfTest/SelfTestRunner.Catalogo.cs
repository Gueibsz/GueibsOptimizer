using System.IO;
using GueibsOptimizer.Core;
using GueibsOptimizer.Models;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Services.SelfTest;

/// <summary>
/// Suíte catalogo: o ciclo dos botões do catálogo com um programa JÁ instalado (o 7-Zip), pelos mesmos caminhos da
/// tela: reconhecer como instalado, "Atualizar app", "Desinstalar" e reinstalar. Só roda se o 7-Zip já estava
/// instalado (senão é Pulado) e, aconteça o que acontecer, termina com ele instalado de novo.
/// </summary>
public sealed partial class SelfTestRunner
{
    public const string CatalogTestId = "7zip.7zip";

    private async Task CatalogoSuiteAsync()
    {
        var winget = new WingetService(_ctx.Shell, _logger);
        if (!await winget.IsAvailableAsync().ConfigureAwait(false)) { Skip("catalogo", SelfTestStatus.NaoAplicavel, "winget não encontrado."); return; }

        var app = CatalogService.Apps.FirstOrDefault(a => a.WingetId == CatalogTestId);
        if (app is null) { Skip("catalogo", SelfTestStatus.Falhou, $"{CatalogTestId} não está no catálogo."); return; }
        var row = new AppItemViewModel(app);

        async Task<bool?> Detected()
        {
            var ids = await winget.ListInstalledIdsAsync().ConfigureAwait(false);
            if (ids is null) return null;
            InstallAppsViewModel.MarkInstalled([row], ids);
            return row.IsInstalled;
        }

        // Só leitura. O instalador .exe do 7-Zip registra a chave "7-Zip"; o MSI (que o winget pode escolher ao reinstalar)
        // registra um código {GUID}. Procura pelo nome exibido nos dois casos.
        static string Location()
        {
            using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                .OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root is null) return "(sem chave de desinstalação)";
            var found = new List<string>();
            foreach (var name in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(name);
                if (k?.GetValue("DisplayName") is string display && display.StartsWith("7-Zip", StringComparison.OrdinalIgnoreCase))
                    found.Add($"{display} (chave {name}, versão {k.GetValue("DisplayVersion")})");
            }
            bool exe = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7zFM.exe"));
            return (found.Count == 0 ? "não registrado" : string.Join("; ", found)) + $"; 7zFM.exe em Program Files: {(exe ? "sim" : "não")}";
        }

        bool wasInstalled = false;
        await Test("catalogo.reconhece-instalado", async r =>
        {
            var detected = await Detected().ConfigureAwait(false);
            r.Evidence["reconhecido_pelo_app"] = detected?.ToString() ?? "winget não respondeu";
            r.Evidence["registro_antes"] = Location();
            if (detected is null) { r.Fail("O winget não devolveu a lista de instalados."); return; }
            wasInstalled = detected.Value;
            if (!wasInstalled) { r.Status = SelfTestStatus.Pulado; r.Note("O 7-Zip não estava instalado: o ciclo não roda (o autoteste não instala nada que a pessoa não tinha)."); }
        }).ConfigureAwait(false);
        if (!wasInstalled) return;

        try
        {
            await Test("catalogo.atualizar", async r =>
            {
                var result = await winget.UpgradeAsync(CatalogTestId).ConfigureAwait(false);
                InstallAppsViewModel.ApplyActionResult(row, result);
                r.Evidence["resultado"] = $"{result.OutcomeText}: {result.Message} (código 0x{result.ExitCode:X8})";
                r.Evidence["status_na_linha"] = row.Status;
                r.Evidence["registro_depois"] = Location();
                if (result.Outcome is not (InstallOutcome.Updated or InstallOutcome.UpToDate or InstallOutcome.RebootRequired))
                    r.Fail("A atualização não terminou como Atualizado ou Já atualizado.");
                if (await Detected().ConfigureAwait(false) != true) r.Fail("Depois de atualizar, o app não reconhece mais o 7-Zip como instalado.");
                if (!row.IsInstalled) r.Fail("A linha deixou de mostrar Atualizar/Desinstalar depois de atualizar.");
            }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);

            await Test("catalogo.desinstalar", async r =>
            {
                var result = WingetService.ClassifyUninstall(CatalogTestId, await winget.UninstallAsync(CatalogTestId).ConfigureAwait(false));
                InstallAppsViewModel.ApplyActionResult(row, result);
                r.Evidence["resultado"] = $"{result.OutcomeText}: {result.Message} (código 0x{result.ExitCode:X8})";
                r.Evidence["status_na_linha"] = row.Status;
                r.Evidence["seletor_de_volta"] = !row.IsInstalled;
                if (result.Outcome != InstallOutcome.Uninstalled) r.Fail("A desinstalação não terminou como Desinstalado.");
                var detected = await Detected().ConfigureAwait(false);
                r.Evidence["reconhecido_depois"] = detected?.ToString() ?? "winget não respondeu";
                r.Evidence["registro_depois"] = Location();
                if (detected != false) r.Fail("Depois de desinstalar, o winget ainda lista o 7-Zip.");
            }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        }
        finally
        {
            // Sempre devolve o 7-Zip: reinstala se ele não estiver mais instalado (inclusive depois de uma falha no meio).
            await Test("catalogo.reinstalar", async r =>
            {
                var before = await Detected().ConfigureAwait(false);
                if (before == true) { r.Note("O 7-Zip já estava instalado: nada a reinstalar."); return; }
                var result = await winget.InstallAsync(CatalogTestId).ConfigureAwait(false);
                r.Evidence["resultado"] = $"{result.OutcomeText}: {result.Message} (código 0x{result.ExitCode:X8})";
                if (result.Outcome is not (InstallOutcome.Installed or InstallOutcome.AlreadyInstalled or InstallOutcome.RebootRequired))
                    r.Fail("A reinstalação falhou: instale o 7-Zip de novo pelo catálogo.");
                var after = await Detected().ConfigureAwait(false);
                r.Evidence["reconhecido_depois"] = after?.ToString() ?? "winget não respondeu";
                r.Evidence["registro_depois"] = Location();
                if (after != true) r.Fail("Depois de reinstalar, o app não reconhece o 7-Zip como instalado.");
            }, TimeSpan.FromMinutes(10)).ConfigureAwait(false);
        }
    }
}
