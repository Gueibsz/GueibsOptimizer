using System.Diagnostics;
using System.IO;
using System.Net.Http;
using GueibsOptimizer.Core;

namespace GueibsOptimizer.Services;

public sealed record ShutUp10Result(bool Success, bool Simulated, string Message);

/// <summary>
/// Fase 17 (página "Por sua conta"): baixa o O&amp;O ShutUp10++ só do endereço oficial da O&amp;O, uma vez, e só abre o
/// arquivo se a assinatura digital for válida e da O&amp;O Software GmbH (conferida a cada abertura). As mudanças feitas
/// dentro dele ficam fora do desfazer do app: o próprio ShutUp10++ oferece criar um ponto de restauração.
/// </summary>
public sealed class ShutUp10Service(Logger logger, bool dryRun)
{
    public const string DownloadUrl = "https://dl5.oo-software.com/files/ooshutup10/OOSU10.exe";
    public const string Publisher = "O&O Software GmbH";

    private static readonly HttpClient Http = CreateClient();

    public static string ToolsDirectory => Path.Combine(AppPaths.DataDirectory, "tools", "OOSU10");
    public static string ExePath => Path.Combine(ToolsDirectory, "OOSU10.exe");

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GueibsOptimizer");
        return client;
    }

    /// <summary>Organização (O=) do assinante igual à da O&amp;O, ignorando espaços e maiúsculas.</summary>
    public static bool IsOoSigner(string? subject)
    {
        if (subject is null) return false;
        static string Norm(string s) => new(s.Where(c => !char.IsWhiteSpace(c)).ToArray());
        return subject.Split(',').Select(p => p.Trim())
            .Any(p => p.StartsWith("O=", StringComparison.OrdinalIgnoreCase)
                      && Norm(p[2..].Trim('"')).Equals(Norm(Publisher), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Assinatura válida para o Windows e da O&amp;O. Arquivo sem assinatura ou de outro assinante: falso.</summary>
    public static bool IsGenuine(string path) => File.Exists(path) && Authenticode.IsTrusted(path) && IsOoSigner(Authenticode.SignerName(path));

    public async Task<ShutUp10Result> OpenAsync(CancellationToken ct = default)
    {
        if (dryRun)
            return new(true, true, "Simulação: o O&O ShutUp10++ seria baixado do site oficial, conferido e aberto.");

        if (!File.Exists(ExePath))
        {
            Directory.CreateDirectory(ToolsDirectory);
            string temp = ExePath + ".download";
            using (var response = await Http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = File.Create(temp);
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
            }
            if (!IsGenuine(temp))
            {
                File.Delete(temp);
                return new(false, false, "O arquivo baixado não tem a assinatura digital da O&O Software. Ele foi apagado e não foi aberto.");
            }
            File.Move(temp, ExePath, overwrite: true);
            logger.Info($"O&O ShutUp10++ baixado de {DownloadUrl} e conferido (assinado pela {Publisher}).");
        }
        else if (!IsGenuine(ExePath))
        {
            File.Delete(ExePath);
            return new(false, false, "A cópia guardada do O&O ShutUp10++ perdeu a assinatura válida. Ela foi apagada; clique de novo para baixar outra.");
        }

        using var p = Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = false, WorkingDirectory = ToolsDirectory });
        logger.Info("O&O ShutUp10++ aberto.");
        return new(true, false, "O&O ShutUp10++ aberto. As mudanças feitas nele ficam fora do desfazer do app: use o ponto de restauração que ele oferece.");
    }
}
