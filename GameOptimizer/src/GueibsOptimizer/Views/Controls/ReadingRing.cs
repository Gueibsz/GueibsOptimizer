using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Media.Animation;
using GueibsOptimizer.Services;

namespace GueibsOptimizer.Views.Controls;

/// <summary>
/// 15.2: anel de leitura ao vivo (uso, temperatura, clock, consumo). Arco de 270°, valor no centro e rótulo embaixo.
/// Sem valor: trilho vazio e "—". A cor só muda para alerta quando há faixa térmica (Level); senão usa o destaque do tema.
/// Anima só se a opção do Windows "Efeitos de animação" estiver ligada.
/// </summary>
public sealed class ReadingRing : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(ReadingRing), new PropertyMetadata(0d, OnFractionChanged));

    private static readonly DependencyProperty DisplayFractionProperty = DependencyProperty.Register(
        "DisplayFraction", typeof(double), typeof(ReadingRing), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextProperty = Reg(nameof(Text), typeof(string), "—");
    public static readonly DependencyProperty LabelProperty = Reg(nameof(Label), typeof(string), string.Empty);
    public static readonly DependencyProperty LevelProperty = Reg(nameof(Level), typeof(ThermalLevel), ThermalLevel.NoReference);
    public static readonly DependencyProperty HasValueProperty = Reg(nameof(HasValue), typeof(bool), false);
    public static readonly DependencyProperty TrackBrushProperty = Reg(nameof(TrackBrush), typeof(Brush), Brushes.DimGray);
    public static readonly DependencyProperty AccentBrushProperty = Reg(nameof(AccentBrush), typeof(Brush), Brushes.SteelBlue);
    public static readonly DependencyProperty IdealBrushProperty = Reg(nameof(IdealBrush), typeof(Brush), Brushes.SeaGreen);
    public static readonly DependencyProperty AttentionBrushProperty = Reg(nameof(AttentionBrush), typeof(Brush), Brushes.Goldenrod);
    public static readonly DependencyProperty DangerBrushProperty = Reg(nameof(DangerBrush), typeof(Brush), Brushes.IndianRed);
    public static readonly DependencyProperty ForegroundProperty = Reg(nameof(Foreground), typeof(Brush), Brushes.White);
    public static readonly DependencyProperty MutedBrushProperty = Reg(nameof(MutedBrush), typeof(Brush), Brushes.Gray);

    private static DependencyProperty Reg(string name, Type type, object fallback) =>
        DependencyProperty.Register(name, type, typeof(ReadingRing), new FrameworkPropertyMetadata(fallback, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public ThermalLevel Level { get => (ThermalLevel)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public bool HasValue { get => (bool)GetValue(HasValueProperty); set => SetValue(HasValueProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush AccentBrush { get => (Brush)GetValue(AccentBrushProperty); set => SetValue(AccentBrushProperty, value); }
    public Brush IdealBrush { get => (Brush)GetValue(IdealBrushProperty); set => SetValue(IdealBrushProperty, value); }
    public Brush AttentionBrush { get => (Brush)GetValue(AttentionBrushProperty); set => SetValue(AttentionBrushProperty, value); }
    public Brush DangerBrush { get => (Brush)GetValue(DangerBrushProperty); set => SetValue(DangerBrushProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public Brush MutedBrush { get => (Brush)GetValue(MutedBrushProperty); set => SetValue(MutedBrushProperty, value); }

    private static void OnFractionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (ReadingRing)d;
        double target = Math.Clamp((double)e.NewValue, 0, 1);
        if (SystemParameters.ClientAreaAnimation)
            ring.BeginAnimation(DisplayFractionProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(300)));
        else
        {
            ring.BeginAnimation(DisplayFractionProperty, null);
            ring.SetValue(DisplayFractionProperty, target);
        }
    }

    // Nunca pede mais do que recebeu: senão o WPF arranja no tamanho pedido e recorta o desenho.
    protected override Size MeasureOverride(Size availableSize) =>
        new(Math.Min(84, availableSize.Width), Math.Min(96, availableSize.Height));

    protected override AutomationPeer OnCreateAutomationPeer() => new RingPeer(this);

    /// <summary>Leitor de tela: o anel aparece como texto com o nome "rótulo: valor" (AutomationProperties.Name).</summary>
    private sealed class RingPeer(ReadingRing owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(ReadingRing);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
    }

    private Brush ValueBrush => Level switch
    {
        ThermalLevel.Ideal => IdealBrush,
        ThermalLevel.Attention => AttentionBrush,
        ThermalLevel.Danger => DangerBrush,
        _ => AccentBrush
    };

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        const double stroke = 7;
        double size = Math.Min(w, ActualHeight - 18);
        if (size <= stroke * 2) return;
        var center = new Point(w / 2, size / 2);
        double r = (size - stroke) / 2;
        const double start = 135, sweep = 270;

        dc.DrawGeometry(null, new Pen(TrackBrush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(center, r, start, sweep));
        double f = HasValue ? (double)GetValue(DisplayFractionProperty) : 0;
        if (f > 0.002)
            dc.DrawGeometry(null, new Pen(ValueBrush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(center, r, start, sweep * f));

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var value = new FormattedText(Text ?? "—", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), Text?.Length > 6 ? 12 : 14,
            HasValue ? Foreground : MutedBrush, dpi);
        dc.DrawText(value, new Point(center.X - value.Width / 2, center.Y - value.Height / 2));
        var label = new FormattedText(Label ?? string.Empty, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11.5, MutedBrush, dpi) { MaxTextWidth = Math.Max(1, w), TextAlignment = TextAlignment.Center, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(label, new Point(0, size + 2));
    }

    private static Geometry Arc(Point c, double r, double startDeg, double sweepDeg)
    {
        sweepDeg = Math.Min(sweepDeg, 359.9);
        Point P(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(P(startDeg), false, false);
            ctx.ArcTo(P(startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
