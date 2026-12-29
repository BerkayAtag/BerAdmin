using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace BerAdmin.Desktop.Views;

/// <param name="Name">Shown beside the value under the pointer.</param>
/// <param name="Values">The newest last.</param>
internal sealed record ChartSeries(string Name, double[] Values);

/// <summary>
/// The last minutes of one or two values as lines, the newest at the right edge. Moving the pointer over it reads the
/// values of one moment.
/// </summary>
internal sealed class HistoryChart : FrameworkElement
{
    private const double Left = 0, Right = 4, Top = 16, Bottom = 18;
    public static readonly DependencyProperty FirstProperty = Brush(nameof(First)), SecondProperty = Brush(nameof(Second)), LineProperty = Brush(nameof(Line)),
        SurfaceProperty = Brush(nameof(Surface)), InkProperty = Brush(nameof(Ink)), MutedProperty = Brush(nameof(Muted));

    private static DependencyProperty Brush(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush First => (Brush)GetValue(FirstProperty);
    public Brush Second => (Brush)GetValue(SecondProperty);
    public Brush Line => (Brush)GetValue(LineProperty);
    public Brush Surface => (Brush)GetValue(SurfaceProperty);
    public Brush Ink => (Brush)GetValue(InkProperty);
    public Brush Muted => (Brush)GetValue(MutedProperty);

    private IReadOnlyList<ChartSeries> series = [];
    private IReadOnlyList<DateTime> times = [];
    private double? pointer;

    /// <summary>The number of moments between the left and the right edge.</summary>
    public int Capacity { get; set; } = 150;
    /// <summary>The top of the scale; without it the highest value in sight sets it.</summary>
    public double? Maximum { get; set; }
    public Func<double, string> Format { get; set; } = value => value.ToString("0", CultureInfo.InvariantCulture);
    /// <summary>What stands under the left and right edge.</summary>
    public string Oldest { get; set; } = "";
    public string Newest { get; set; } = "";

    public HistoryChart()
    {
        foreach (var (property, key) in new[] { (FirstProperty, "Series1"), (SecondProperty, "Series2"), (LineProperty, "Line"), (SurfaceProperty, "Surface"), (InkProperty, "Text"), (MutedProperty, "Muted") })
            SetResourceReference(property, key);
        ClipToBounds = true;
    }

    public void Show(IReadOnlyList<ChartSeries> next, IReadOnlyList<DateTime> at)
    {
        (series, times) = (next, at);
        InvalidateVisual();
    }

    /// <summary>1, 2 or 5 with zeros, so the scale ends at a number that reads well.</summary>
    internal static double Round(double value)
    {
        if (value <= 0) return 1;
        var step = Math.Pow(10, Math.Floor(Math.Log10(value)));
        return new[] { 1, 2, 5, 10 }.Select(n => n * step).First(n => n >= value * 0.999);
    }

    protected override void OnMouseMove(MouseEventArgs e) { pointer = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { pointer = null; InvalidateVisual(); }
    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 300 : available.Width, double.IsInfinity(available.Height) ? 140 : available.Height);

    private FormattedText Text(string text, Brush brush, double size = 11, bool strong = false) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, strong ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext draw)
    {
        double width = ActualWidth - Left - Right, height = ActualHeight - Top - Bottom;
        if (width < 20 || height < 20) return;
        // Without a fill the pointer would only be felt on the lines.
        draw.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        var count = series.Count == 0 ? 0 : series.Min(s => s.Values.Length);
        var highest = Maximum ?? Round(Math.Max(1, series.SelectMany(s => s.Values).DefaultIfEmpty().Max()));
        double X(int i) => Left + width * (Capacity - count + i) / Math.Max(1, Capacity - 1);
        double Y(double value) => Top + height * (1 - Math.Clamp(value / highest, 0, 1));

        var hairline = new Pen(Line, 1);
        foreach (var part in new[] { 0, 0.5, 1 })
        {
            var y = Math.Round(Top + height * part) + 0.5;
            draw.DrawLine(hairline, new(Left, y), new(Left + width, y));
        }
        draw.DrawText(Text(Format(highest), Muted), new(Left, 0));
        draw.DrawText(Text(Oldest, Muted), new(Left, Top + height + 3));
        var end = Text(Newest, Muted);
        draw.DrawText(end, new(Left + width - end.Width, Top + height + 3));
        if (count == 0) return;

        Brush[] brushes = [First, Second];
        draw.PushClip(new RectangleGeometry(new Rect(Left, Top - 2, width + Right, height + 4)));
        for (var s = 0; s < series.Count; s++)
        {
            var values = series[s].Values;
            var points = Enumerable.Range(0, count).Select(i => new Point(X(i), Y(values[values.Length - count + i]))).ToArray();
            var fill = brushes[s].Clone();
            fill.Opacity = 0.1;
            draw.DrawGeometry(fill, null, Shape([new(points[0].X, Top + height), .. points, new(points[^1].X, Top + height)], closed: true));
            draw.DrawGeometry(null, new Pen(brushes[s], 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Shape(points, closed: false));
        }
        draw.Pop();

        var at = pointer is { } x ? Math.Clamp((int)Math.Round((x - Left) / width * (Capacity - 1)) - (Capacity - count), 0, count - 1) : count - 1;
        if (pointer is not null) draw.DrawLine(new Pen(Muted, 1), new(X(at), Top), new(X(at), Top + height));
        for (var s = 0; s < series.Count; s++)
            draw.DrawEllipse(brushes[s], new Pen(Surface, 2), new(X(at), Y(series[s].Values[^count..][at])), 5, 5);
        if (pointer is not null) Tip(draw, X(at), count, at, brushes, height);
    }

    /// <summary>The values of one moment, beside the pointer and never over the edge.</summary>
    private void Tip(DrawingContext draw, double x, int count, int at, Brush[] brushes, double height)
    {
        var time = times.Count >= count ? times[times.Count - count + at].ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "";
        var lines = series.Select((s, i) => (Label: Text(s.Name, Muted), Value: Text(Format(s.Values[^count..][at]), Ink, strong: true), Brush: brushes[i])).ToArray();
        var title = Text(time, Muted);
        var wide = Math.Max(title.Width, lines.Max(l => l.Label.Width + l.Value.Width + 26)) + 20;
        var high = 12 + 17 * (lines.Length + 1);
        var left = x + 12 + wide > ActualWidth ? x - 12 - wide : x + 12;
        var top = Top + Math.Max(0, (height - high) / 2);
        draw.DrawRoundedRectangle(Surface, new Pen(Line, 1), new Rect(Math.Max(0, left), top, wide, high), 6, 6);
        draw.DrawText(title, new(Math.Max(0, left) + 10, top + 6));
        for (var i = 0; i < lines.Length; i++)
        {
            var y = top + 6 + 17 * (i + 1);
            draw.DrawRoundedRectangle(lines[i].Brush, null, new Rect(Math.Max(0, left) + 10, y + 6, 10, 3), 1.5, 1.5);
            draw.DrawText(lines[i].Label, new(Math.Max(0, left) + 26, y));
            draw.DrawText(lines[i].Value, new(Math.Max(0, left) + wide - 10 - lines[i].Value.Width, y));
        }
    }

    private static StreamGeometry Shape(Point[] points, bool closed)
    {
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            draw.BeginFigure(points[0], closed, closed);
            draw.PolyLineTo(points[1..], true, true);
        }
        shape.Freeze();
        return shape;
    }
}
