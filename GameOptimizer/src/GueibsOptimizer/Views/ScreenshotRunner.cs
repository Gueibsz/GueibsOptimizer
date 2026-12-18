using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GueibsOptimizer.Core;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Views;

/// <summary>
/// --screenshots: percorre todas as páginas do menu em tema escuro e claro e nos três idiomas e grava um PNG
/// de cada uma com RenderTargetBitmap (funciona com a sessão remota bloqueada). Roda sempre em simulação e
/// nunca salva tema/idioma em settings.json. Não chama OnOpen (não abre as janelas de teste do mouse/monitor).
/// Também grava "erros-de-binding.txt" (erros de binding do WPF) e "textos-sem-traducao.txt" (texto com letras só
/// do português visível nas telas em inglês e espanhol), para a revisão da bateria de testes.
/// </summary>
public static class ScreenshotRunner
{
    public static readonly string[] Languages = [LocalizationService.Portuguese, LocalizationService.English, LocalizationService.Spanish];
    public static readonly AppTheme[] Themes = [AppTheme.Dark, AppTheme.Light, AppTheme.Gamer];

    public static string FileName(string language, AppTheme theme, int index, string title) =>
        $"{language}-{(theme switch { AppTheme.Dark => "escuro", AppTheme.Gamer => "gamer", _ => "claro" })}-{index:00}-{Slug(title)}.png";

    public static string Slug(string title)
    {
        var normalized = title.Normalize(System.Text.NormalizationForm.FormD);
        var chars = normalized
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-');
        var slug = new string(chars.ToArray());
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Trim('-');
    }

    public static async Task RunAsync(Window window, MainViewModel vm, ThemeService theme, AppSettings settings,
        string folder, Logger logger, Action done, bool fullScreen = false)
    {
        int saved = 0, failed = 0;
        var bindingErrors = new BindingErrorListener();
        var untranslated = new SortedSet<string>(StringComparer.Ordinal);
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingErrors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        try
        {
            Directory.CreateDirectory(folder);
            window.WindowState = WindowState.Normal;
            // Tela cheia: o tamanho da tela inteira, para ver mais informação em cada captura.
            window.Width = fullScreen ? SystemParameters.PrimaryScreenWidth : 1100;
            window.Height = fullScreen ? SystemParameters.PrimaryScreenHeight : 700;
            if (fullScreen) { window.Left = 0; window.Top = 0; }
            await Settle(window, 3000);

            foreach (var language in Languages)
            {
                LocalizationService.Instance.SetLanguage(language);
                // Texto visível que é uma chave em português com tradução diferente: escapou do tradutor, mesmo sem acento (BUG-034).
                var table = language == LocalizationService.Portuguese ? null : LocalizationService.LoadEmbedded(language);
                bool Untranslated(string text) =>
                    LooksPortuguese(text) || (table is not null && table.TryGetValue(text.Trim(), out var tr) && tr != text.Trim());
                foreach (var mode in Themes)
                {
                    theme.Apply(mode, settings.AccentColor);
                    for (int i = 0; i < vm.NavItems.Count; i++)
                    {
                        var item = vm.NavItems[i];
                        try
                        {
                            // Página com abas aberta pelo menu (ex.: Hardware): fotografa cada aba.
                            int tabs = item.Tab is not null && item.Page is ITabbedPage t0 ? Math.Max(1, t0.TabCount) : 1;
                            for (int t = 0; t < tabs; t++)
                            {
                                if (item.Page is ITabbedPage tabbed && item.Tab is { } first) tabbed.SelectedTab = tabs > 1 ? t : first;
                                vm.SelectedNav = item;
                                await Settle(window, 1200);
                                string title = tabs > 1 ? $"{item.Title} aba {t + 1}" : item.Title;
                                Save(window, Path.Combine(folder, FileName(language, mode, i, title)));
                                saved++;
                                if (language != LocalizationService.Portuguese && mode == AppTheme.Dark)
                                    foreach (var text in VisibleTexts((DependencyObject)window.Content).Where(Untranslated))
                                        untranslated.Add($"{language} | {title} | {text}");
                            }
                        }
                        catch (Exception ex)
                        {
                            failed++;
                            logger.Error($"Captura de tela falhou: {item.Title} ({language}, {mode})", ex);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            logger.Error("Capturas de tela interrompidas", ex);
        }
        finally
        {
            // Volta ao que estava em settings.json (nada foi salvo).
            LocalizationService.Instance.SetLanguage(settings.Language);
            theme.Apply(settings.Theme, settings.AccentColor);
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingErrors);
            var errors = bindingErrors.Messages.Distinct().ToList();
            try
            {
                File.WriteAllLines(Path.Combine(folder, "erros-de-binding.txt"), errors);
                File.WriteAllLines(Path.Combine(folder, "textos-sem-traducao.txt"), untranslated);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { logger.Warn($"Não foi possível gravar a revisão das telas: {ex.Message}"); }
            logger.Info($"Capturas de tela: {saved} salvas, {failed} com erro, em {folder}. Erros de binding: {errors.Count}. Textos suspeitos sem tradução: {untranslated.Count}.");
            done();
        }
    }

    private static async Task Settle(Window window, int ms)
    {
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        await Task.Delay(ms);
        await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.Render);
    }

    private static void Save(Window window, string path)
    {
        var root = (Visual)window.Content;
        var element = (FrameworkElement)root;
        int w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        int h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        // Fundo opaco: a janela pode ter cantos transparentes.
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = Application.Current.TryFindResource("BgBrush") as Brush ?? Brushes.Black;
            dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        }
        bitmap.Render(visual);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>Letras que só aparecem em português (o espanhol não usa ã, õ, ç, ê, â, ô, à).</summary>
    public static bool LooksPortuguese(string text) => text.IndexOfAny(['ã', 'õ', 'ç', 'ê', 'â', 'ô', 'à', 'Ã', 'Õ', 'Ç', 'Ê', 'Â', 'Ô', 'À']) >= 0;

    /// <summary>Textos desenhados na tela (TextBlock, inclusive os gerados para conteúdo de texto). Caixas de texto ficam de fora (dados do usuário).</summary>
    public static IEnumerable<string> VisibleTexts(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is UIElement { IsVisible: false } || node is TextBox) continue;
            // Só o que é desenhado: o Content de um ContentControl pode ser a chave em português que o template traduz.
            if (node is TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text)) yield return tb.Text.ReplaceLineEndings(" ").Trim();
            int n = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetChildrenCount(node) : 0;
            for (int i = 0; i < n; i++) stack.Push(VisualTreeHelper.GetChild(node, i));
        }
    }

    private sealed class BindingErrorListener : TraceListener
    {
        private readonly System.Text.StringBuilder _current = new();
        public List<string> Messages { get; } = [];
        public override void Write(string? message) => _current.Append(message);
        public override void WriteLine(string? message)
        {
            _current.Append(message);
            lock (Messages) Messages.Add(_current.ToString());
            _current.Clear();
        }
    }
}
