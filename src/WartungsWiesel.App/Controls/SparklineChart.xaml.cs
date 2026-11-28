using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace WartungsWiesel.App.Controls;

/// <summary>
/// Lightweight responsive sparkline area chart rendering up to 60 numeric samples on a WPF Canvas.
/// </summary>
public partial class SparklineChart : UserControl
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IEnumerable<double>),
        typeof(SparklineChart),
        new PropertyMetadata(null, OnValuesChanged));

    public static readonly DependencyProperty StrokeBrushProperty = DependencyProperty.Register(
        nameof(StrokeBrush),
        typeof(Brush),
        typeof(SparklineChart),
        new PropertyMetadata(Brushes.Teal, OnAppearanceChanged));

    public static readonly DependencyProperty FixedMaxProperty = DependencyProperty.Register(
        nameof(FixedMax),
        typeof(double?),
        typeof(SparklineChart),
        new PropertyMetadata(100.0, OnAppearanceChanged));

    public IEnumerable<double>? Values
    {
        get => (IEnumerable<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush StrokeBrush
    {
        get => (Brush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public double? FixedMax
    {
        get => (double?)GetValue(FixedMaxProperty);
        set => SetValue(FixedMaxProperty, value);
    }

    public SparklineChart()
    {
        InitializeComponent();
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (SparklineChart)d;
        if (e.OldValue is INotifyCollectionChanged oldCol)
            oldCol.CollectionChanged -= chart.OnCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newCol)
            newCol.CollectionChanged += chart.OnCollectionChanged;

        chart.Redraw();
    }

    private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SparklineChart)d).Redraw();

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void OnHostSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        ChartCanvas.Children.Clear();

        double width = ChartCanvas.ActualWidth;
        double height = ChartCanvas.ActualHeight;
        if (width <= 4 || height <= 4)
            return;

        // Subtle horizontal 50% and 100% guide lines
        var guideBrush = TryFindResource("BorderBrush") as Brush ?? Brushes.Gray;
        foreach (double ratio in new[] { 0.0, 0.5, 1.0 })
        {
            double yLine = 2 + (height - 4) * ratio;
            ChartCanvas.Children.Add(new Line
            {
                X1 = 0,
                X2 = width,
                Y1 = yLine,
                Y2 = yLine,
                Stroke = guideBrush,
                StrokeThickness = 1,
                Opacity = 0.55,
                StrokeDashArray = new DoubleCollection { 3, 3 }
            });
        }

        var data = Values?.ToList();
        if (data is null || data.Count == 0)
            return;

        double maxVal = FixedMax ?? Math.Max(10.0, data.Max() * 1.15);
        if (maxVal <= 0)
            maxVal = 100.0;

        int maxSlots = 60;
        int offsetSlots = Math.Max(0, maxSlots - data.Count);
        double stepX = width / Math.Max(1, maxSlots - 1);

        var linePoints = new PointCollection();
        var fillPoints = new PointCollection();

        double firstX = offsetSlots * stepX;
        fillPoints.Add(new Point(firstX, height));

        for (int i = 0; i < data.Count; i++)
        {
            double x = (offsetSlots + i) * stepX;
            double clamped = Math.Clamp(data[i], 0, maxVal);
            double y = (height - 3) - (clamped / maxVal) * (height - 6);
            var pt = new Point(x, y);
            linePoints.Add(pt);
            fillPoints.Add(pt);
        }

        double lastX = (offsetSlots + data.Count - 1) * stepX;
        fillPoints.Add(new Point(lastX, height));

        var stroke = StrokeBrush ?? Brushes.Teal;
        var fillBrush = stroke.CloneCurrentValue();
        fillBrush.Opacity = 0.16;

        ChartCanvas.Children.Add(new Polygon
        {
            Points = fillPoints,
            Fill = fillBrush
        });

        ChartCanvas.Children.Add(new Polyline
        {
            Points = linePoints,
            Stroke = stroke,
            StrokeThickness = 2.0,
            StrokeLineJoin = PenLineJoin.Round
        });
    }
}
