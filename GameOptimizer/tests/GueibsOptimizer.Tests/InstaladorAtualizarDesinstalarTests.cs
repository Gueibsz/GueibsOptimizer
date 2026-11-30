using System.IO;
using System.Text.RegularExpressions;

namespace GueibsOptimizer.Tests;

/// <summary>
/// Instalador com o Gueibs Optimizer já instalado: na tela "Pronto pra Instalar", "Instalar" vira "Atualizar" e "Cancelar"
/// vira "Desinstalar", que abre o desinstalador oficial. O script só é compilado pelo Inno Setup no CI do release;
/// aqui o teste confere o código do [Code].
/// </summary>
public class InstaladorAtualizarDesinstalarTests
{
    private static string Iss
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GueibsOptimizer.sln"))) dir = dir.Parent;
            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir!.FullName, "installer", "GueibsOptimizer.iss"));
        }
    }

    /// <summary>Corpo de uma procedure/function do [Code] (até o "end;" no começo da linha).</summary>
    private static string Body(string header)
    {
        string iss = Iss.Replace("\r\n", "\n");
        int start = iss.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, $"não achei {header}");
        int end = iss.IndexOf("\nend;", start, StringComparison.Ordinal);
        return iss[start..end];
    }

    [Fact]
    public void SoNaTelaProntoComVersaoInstaladaOsBotoesMudam()
    {
        string page = Body("procedure CurPageChanged(CurPageID: Integer);");
        Assert.Contains("Installed := (CurPageID = wpReady) and (InstalledVersion() <> '');", page);
        Assert.Contains("WizardForm.NextButton.Caption := 'Atualizar';", page);
        // O texto acima dos botões não pode continuar mandando clicar em "Instalar".
        Assert.Contains("WizardForm.ReadyLabel.Caption := 'Clique em Atualizar", page);
        // Sem desinstalador para abrir, o Cancelar continua; nas outras telas também.
        Assert.Contains("UninstallButton.Visible := Installed and (InstalledUninstaller() <> '');", page);
        Assert.Contains("WizardForm.CancelButton.Visible := not UninstallButton.Visible;", page);
    }

    [Fact]
    public void DesinstalarFicaNoLugarDoCancelar()
    {
        string init = Body("procedure InitializeWizard();");
        Assert.Contains("UninstallButton.Caption := 'Desinstalar';", init);
        foreach (var prop in new[] { "Parent", "Left", "Top", "Width", "Height", "Anchors" })
            Assert.Contains($"UninstallButton.{prop} := WizardForm.CancelButton.{prop};", init);
        Assert.Contains("UninstallButton.Visible := False;", init);
    }

    [Fact]
    public void DesinstalarAbreODesinstaladorOficialEFechaSemPerguntar()
    {
        string find = Body("function InstalledUninstaller(): String;");
        Assert.Contains("'UninstallString'", find);
        Assert.Contains("RemoveQuotes(Result)", find);
        Assert.Contains("FileExists(Result)", find);

        string click = Body("procedure UninstallButtonClick(Sender: TObject);");
        Assert.Contains("Exec(Uninstaller, '', '', SW_SHOW, ewNoWait, ResultCode)", click);
        // Fecha só depois de abrir o desinstalador; se falhar, avisa e o instalador continua aberto.
        Assert.True(click.IndexOf("ForceClose := True;", StringComparison.Ordinal) > click.IndexOf("Exec(", StringComparison.Ordinal));
        Assert.Equal(2, Regex.Matches(click, @"\bExit;").Count);

        string cancel = Body("procedure CancelButtonClick(CurPageID: Integer; var Cancel, Confirm: Boolean);");
        Assert.Contains("if ForceClose then", cancel);
        Assert.Contains("Confirm := False;", cancel);
    }

    [Fact]
    public void ODesinstaladorContinuaAvisandoSobreOsAjustes()
    {
        // O botão só abre o desinstalador de sempre: o aviso de que os ajustes não são desfeitos continua valendo.
        Assert.Contains("NÃO são desfeitos pela desinstalação", Body("function InitializeUninstall(): Boolean;"));
    }
}
