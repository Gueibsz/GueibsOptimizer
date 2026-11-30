using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GueibsOptimizer.Core;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Views;

/// <summary>
/// Tela cheia de uma cor só, para procurar pixels mortos ou presos, falta de uniformidade (OLED) e vazamento de luz.
/// Clique, Espaço ou seta para a direita: próxima cor. Seta para a esquerda: anterior. Esc: sair.
/// A dica some sozinha depois de alguns segundos, para não atrapalhar o teste.
/// </summary>
public sealed class ColorTestWindow : Window
{
    private readonly ScreenTestSequence _sequence;
    private readonly TextBlock _hint;
    private readonly Border _hintBox;
    private readonly DispatcherTimer _hideHint = new() { Interval = TimeSpan.FromSeconds(4) };

    public ColorTestWindow(ScreenTestSequence sequence)
    {
        _sequence = sequence;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowState = WindowState.Maximized;
        Topmost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.None;
        Title = LocalizationService.Instance.T("Teste do monitor");

        _hint = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 760 };
        _hintBox = new Border
        {
            Child = _hint,
            Padding = new Thickness(18, 12, 18, 12),
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(220, 20, 20, 20)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 60)
        };
        _hint.Foreground = Brushes.White;
        Content = new Grid { Children = { _hintBox } };

        _hideHint.Tick += (_, _) => { _hideHint.Stop(); _hintBox.Visibility = Visibility.Collapsed; };
        MouseLeftButtonUp += (_, _) => Show(_sequence.Next());
        KeyDown += OnKey;
        Closed += (_, _) => _hideHint.Stop();
        Show(_sequence.Current);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Space or Key.Right or Key.Enter: Show(_sequence.Next()); break;
            case Key.Left: Show(_sequence.Previous()); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Show(ScreenTestColor color)
    {
        Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        var l = LocalizationService.Instance;
        string position = _sequence.Colors.Count > 1 ? $" ({_sequence.Index + 1}/{_sequence.Colors.Count})" : string.Empty;
        string keys = _sequence.Colors.Count > 1 ? l.T("Clique ou Espaço: próxima cor · Esc: sair") : l.T("Esc: sair");
        _hint.Text = $"{l.T(color.Name)}{position}\n{l.T(color.Hint)}\n{keys}";
        _hintBox.Visibility = Visibility.Visible;
        _hideHint.Stop();
        _hideHint.Start();
    }
}
