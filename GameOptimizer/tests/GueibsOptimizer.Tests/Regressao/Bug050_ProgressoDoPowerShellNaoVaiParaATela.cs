using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-050: no teste real do BUG-049, o painel de saída da Manutenção mostrava um bloco "#&lt; CLIXML ..." com as barras
/// de progresso do Repair-Volume. Com a saída de erro redirecionada, o PowerShell serializa o progresso em XML. O script
/// que tem a saída mostrada na tela desliga o progresso antes de qualquer comando.
/// </summary>
public sealed class Bug050_ProgressoDoPowerShellNaoVaiParaATela
{
    [Fact]
    public void ScriptDaVerificacaoDesligaOProgressoAntesDoRepairVolume()
    {
        var script = IntegrityCommands.StorageScanScript('C');
        int progress = script.IndexOf("$ProgressPreference = 'SilentlyContinue'", StringComparison.Ordinal);
        Assert.True(progress >= 0, "O script precisa desligar o progresso do PowerShell.");
        Assert.True(progress < script.IndexOf("Repair-Volume", StringComparison.Ordinal));
    }
}
