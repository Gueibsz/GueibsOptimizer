using System.Reflection;
using System.Windows;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;
using GueibsOptimizer.Tests.Fakes;

namespace GueibsOptimizer.Tests.Bateria;

/// <summary>Instancia todas as telas (STA, com os recursos do App.xaml) e os ViewModels que dependem só do núcleo.</summary>
[Collection("Localization")]
public class TelasTests
{
    private static readonly Assembly AppAssembly = typeof(App).Assembly;

    private static void RunSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    private static void EnsureApp()
    {
        if (Application.Current is not null) return;
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent(); // só os recursos do App.xaml; OnStartup não roda
    }

    [Fact]
    public void TodasAsTelasAbremSemExcecao()
    {
        var created = new List<string>();
        var failures = new List<string>();
        RunSta(() =>
        {
            EnsureApp();
            var types = AppAssembly.GetTypes()
                .Where(t => t is { IsAbstract: false, IsPublic: true } && typeof(FrameworkElement).IsAssignableFrom(t)
                            && t.Namespace?.StartsWith("GueibsOptimizer.Views", StringComparison.Ordinal) == true
                            && t.GetConstructor(Type.EmptyTypes) is not null)
                .OrderBy(t => t.Name);
            foreach (var type in types)
            {
                try
                {
                    var element = (FrameworkElement)Activator.CreateInstance(type)!;
                    element.Measure(new Size(1100, 700));
                    element.Arrange(new Rect(0, 0, 1100, 700));
                    if (element is Window w) w.Close();
                    created.Add(type.Name);
                }
                catch (Exception ex)
                {
                    failures.Add($"{type.Name}: {(ex.InnerException ?? ex).Message}");
                }
            }
        });
        Assert.Empty(failures);
        // MainWindow e as páginas do menu precisam estar entre as criadas.
        Assert.Contains("MainWindow", created);
        Assert.True(created.Count >= 25, $"só {created.Count} telas: {string.Join(", ", created)}");
    }

    [Fact]
    public void ViewModelsDoNucleoSaoCriadosComOsFakes()
    {
        using var sys = new FakeSystem(dryRun: true);
        var provided = new Dictionary<Type, object>
        {
            [typeof(TweakContext)] = sys.Context,
            [typeof(TweakRegistry)] = sys.Tweaks,
            [typeof(Logger)] = sys.Context.Logger,
            [typeof(BackupStore)] = sys.Context.Backup,
            [typeof(Shell)] = sys.Context.Shell,
            [typeof(RegistryTweak)] = sys.Context.Registry,
            [typeof(AppSettings)] = new AppSettings(),
            [typeof(bool)] = true
        };
        var created = new List<string>();
        var failures = new List<string>();
        RunSta(() =>
        {
            EnsureApp();
            var vmTypes = AppAssembly.GetTypes()
                .Where(t => t is { IsAbstract: false, IsPublic: true } && t.Namespace == "GueibsOptimizer.ViewModels" && t.Name.EndsWith("ViewModel", StringComparison.Ordinal));
            foreach (var type in vmTypes)
            {
                var ctor = type.GetConstructors()
                    .Where(c => c.GetParameters().All(p => provided.ContainsKey(p.ParameterType) || p.HasDefaultValue))
                    .OrderByDescending(c => c.GetParameters().Length)
                    .FirstOrDefault();
                if (ctor is null) continue; // depende de serviços de hardware/rede: coberto pelo --screenshots
                try
                {
                    var args = ctor.GetParameters().Select(p => provided.TryGetValue(p.ParameterType, out var v) ? v : p.DefaultValue).ToArray();
                    ctor.Invoke(args);
                    created.Add(type.Name);
                }
                catch (Exception ex)
                {
                    failures.Add($"{type.Name}: {(ex.InnerException ?? ex).Message}");
                }
            }
        });
        Assert.Empty(failures);
        Assert.NotEmpty(created);
    }
}
