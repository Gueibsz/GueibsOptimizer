using System.IO;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Tests.Regressao;

/// <summary>BUG-026: a guarda da exclusão do Defender aceitava pastas amplas (C:\Users, subpastas do Windows, ProgramData, AppData).</summary>
public class Bug026_ExclusaoDoDefenderRecusaPastasAmplas
{
    public static TheoryData<string> PastasAmplas()
    {
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new TheoryData<string>
        {
            Path.GetDirectoryName(profile)!,                                         // C:\Users
            Path.Combine(win, "System32"),
            Path.Combine(win, "System32", "drivers"),
            Path.Combine(win, "Temp"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), // C:\ProgramData
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),       // %AppData%
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),  // %LocalAppData%
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Path.Combine(profile, "Downloads") + "\\",
        };
    }

    [Theory]
    [MemberData(nameof(PastasAmplas))]
    public void RecusaPastaAmpla(string path) => Assert.False(DefenderService.IsSafeExclusion(path), path);

    [Theory]
    [InlineData(@"C:\Program Files\Gueibs Optimizer")]
    [InlineData(@"D:\Jogos\Gueibs Optimizer")]
    public void AceitaUmaPastaPropriaDoApp(string path) => Assert.True(DefenderService.IsSafeExclusion(path), path);

    [Fact]
    public void AceitaUmaPastaDoAppDentroDoPerfil() =>
        Assert.True(DefenderService.IsSafeExclusion(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Desktop", "app", "dist")));
}
