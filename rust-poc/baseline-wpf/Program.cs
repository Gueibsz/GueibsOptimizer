using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GaugeWpf;

/// <summary>Valor de DEMONSTRAÇÃO (72 ou o número da linha de comando); nada é lido do sistema.</summary>
public static class Program
{
    private static Path Arc(double r, double fromDeg, double toDeg, Brush brush)
    {
        Point P(double deg) => new(130 + r * Math.Cos(deg * Math.PI / 180), 130 + r * Math.Sin(deg * Math.PI / 180));
        var fig = new PathFigure { StartPoint = P(fromDeg) };
        fig.Segments.Add(new ArcSegment(P(toDeg), new Size(r, r), 0, toDeg - fromDeg > 180, SweepDirection.Clockwise, true));
        return new Path { Data = new PathGeometry([fig]), Stroke = brush, StrokeThickness = 14 };
    }

    [STAThread]
    public static void Main(string[] args)
    {
        double score = args.Length > 0 && double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : 72;
        double fill = Math.Clamp(score, 0, 100) / 100;
        var canvas = new Grid { Width = 260, Height = 260 };
        canvas.Children.Add(Arc(110, 135, 404.99, new SolidColorBrush(Color.FromRgb(60, 60, 60))));
        if (fill > 0) canvas.Children.Add(Arc(110, 135, 135 + 270 * fill, new SolidColorBrush(Color.FromRgb(220, 50, 40))));
        canvas.Children.Add(new TextBlock { Text = score.ToString("0", CultureInfo.InvariantCulture), FontSize = 56, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        canvas.Children.Add(new TextBlock { Text = "pontuação (demonstração)", FontSize = 14, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 92, 0, 0) });
        var quit = new Button { Content = "Sair", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Center };
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = "Gueibs Optimizer · PoC WPF", FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(canvas);
        panel.Children.Add(quit);
        var window = new Window { Title = "Gueibs Optimizer · PoC WPF", Width = 420, Height = 400, Content = panel };
        quit.Click += (_, _) => window.Close();
        new Application().Run(window);
    }
}
