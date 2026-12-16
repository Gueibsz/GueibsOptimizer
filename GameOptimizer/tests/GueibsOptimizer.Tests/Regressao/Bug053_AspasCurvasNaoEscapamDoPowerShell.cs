using GueibsOptimizer.Core;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>
/// BUG-053: o PowerShell aceita ‘ ’ ‚ ‛ como aspas simples. PsQuote só dobrava a ' ASCII, então um texto
/// vindo de fora (nome de adaptador, de pacote, de pasta) com aspa curva fechava a string e o resto virava comando.
/// </summary>
public sealed class Bug053_AspasCurvasNaoEscapamDoPowerShell
{
    [Theory]
    [InlineData("Wi-Fi’; Remove-Item x; ’")]
    [InlineData("a‘b")]
    [InlineData("a‚b")]
    [InlineData("a‛b")]
    [InlineData("a'b")]
    public void TodaAspaSimplesEDobrada(string value)
    {
        string q = Shell.PsQuote(value);
        string inner = q[1..^1];
        // Dentro da string, toda aspa simples (ASCII ou curva) precisa vir em par, senão fecha a string.
        int i = 0;
        while (i < inner.Length)
        {
            if (Shell.IsPsSingleQuote(inner[i]))
            {
                Assert.True(i + 1 < inner.Length && Shell.IsPsSingleQuote(inner[i + 1]), $"aspa sozinha em {i}: {q}");
                i += 2;
            }
            else i++;
        }
    }
}
