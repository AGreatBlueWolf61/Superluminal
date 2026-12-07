using System;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MathNet.Numerics.IntegralTransforms;

namespace Superluminal.Visualizations;

public sealed class SpectrumView : Control
{
    private const int N = 2048, Bands = 48;
    private readonly Complex[] _left = new Complex[N], _right = new Complex[N];
    private readonly double[] _window = new double[N], _levels = new double[Bands];
    private readonly IBrush[] _colors = new IBrush[Bands];
    private static readonly IBrush Background = Brush.Parse("#080D18");
    public bool IsRadial { get; set; }
    public bool IsHorizon { get; set; }
    public bool IsNebula { get; set; }
    private readonly NebulaScene _nebula = new();
    private const int Depth = 32;
    private readonly double[][] _history = new double[Depth][];
    private readonly Pen[] _terrainPens = new Pen[Depth];
    private readonly Pen[] _depthPens = new Pen[Depth];
    private int _historyHead;
    private readonly Pen[] _rays = new Pen[Bands], _glow = new Pen[Bands];
    private readonly (double X, double Y, double Phase)[] _stars = new (double, double, double)[110];
    private static readonly IBrush Star = Brush.Parse("#8BAAC8");
    private static readonly Pen Orbit = new(Brush.Parse("#31456B"), 1);
    private static readonly Pen Core = new(Brush.Parse("#67E8F9"), 2);
    private double _angle, _bass;
    private static readonly Pen GridPen = new(Brush.Parse("#25364D"), 1);

    public SpectrumView()
    {
        for (int i = 0; i < Depth; i++)
        {
            _history[i] = new double[Bands];
            double t = i / (double)(Depth - 1);
            _terrainPens[i] = new Pen(new SolidColorBrush(Color.FromArgb(
                (byte)(65 + 190 * t), (byte)(175 - 100 * t), (byte)(75 + 155 * t), 255)), 1 + t);
            _depthPens[i] = new Pen(new SolidColorBrush(Color.FromArgb(
                (byte)(25 + 65 * t), 105, 130, 245)), 1);
        }
        var random = new Random(61);
        for (int i = 0; i < _stars.Length; i++)
            _stars[i] = (random.NextDouble(), random.NextDouble(), random.NextDouble() * Math.PI * 2);
        for (int i = 0; i < N; i++) _window[i] = .5 - .5 * Math.Cos(2 * Math.PI * i / (N - 1));
        for (int i = 0; i < Bands; i++)
        {
            double t = i / (double)(Bands - 1);
            var color = Color.FromRgb((byte)(50 + 130*t), (byte)(225 - 90*t), 255);
            _colors[i] = new SolidColorBrush(color);
            _rays[i] = new Pen(_colors[i], 2.5);
            _glow[i] = new Pen(new SolidColorBrush(Color.FromArgb(48, color.R, color.G, color.B)), 8);
        }
    }

    public (double Bass, double Mid, double Treble) GetEnergy()
    {
        double bass = 0, mid = 0, treble = 0;
        for (int i = 0; i < Bands; i++)
        {
            if (i < 12) bass += _levels[i] / 12;
            else if (i < 32) mid += _levels[i] / 20;
            else treble += _levels[i] / 16;
        }
        return (bass, mid, treble);
    }

    public void SetSamples(float[] left, float[] right, int sampleRate, double gain)
    {
        if (sampleRate > 0)
        {
            for (int i = 0; i < N; i++)
            {
                _left[i] = new Complex(left[i] * _window[i], 0);
                _right[i] = new Complex(right[i] * _window[i], 0);
            }
            Fourier.Forward(_left, FourierOptions.Matlab);
            Fourier.Forward(_right, FourierOptions.Matlab);
            double low = 20, high = Math.Min(20000, sampleRate / 2.0);
            for (int band = 0; band < Bands; band++)
            {
                double f0 = low * Math.Pow(high / low, band / (double)Bands);
                double f1 = low * Math.Pow(high / low, (band + 1.0) / Bands);
                int start = Math.Clamp((int)Math.Ceiling(f0 * N / sampleRate), 1, N / 2);
                int end = Math.Clamp((int)Math.Ceiling(f1 * N / sampleRate) - 1, start, N / 2);
                double peak = 0;
                for (int k = start; k <= end; k++)
                {
                    double a = _left[k].Magnitude, b = _right[k].Magnitude;
                    peak = Math.Max(peak, Math.Sqrt((a*a+b*b)/2) * 4 / N);
                }
                double db = 20 * Math.Log10(Math.Max(1e-9, peak * gain));
                double target = Math.Clamp((db + 70) / 70, 0, 1);
                _levels[band] = target > _levels[band] ? target : Math.Max(target, _levels[band] - .055);
            }
        }
        else
            Array.Clear(_levels);
        double bass = 0;
        for (int i = 0; i < 12; i++) bass += _levels[i] / 12;
        _bass += (bass - _bass) * (bass > _bass ? .35 : .12);
        if (IsRadial) _angle = (_angle + .012 + .025 * _bass) % (2 * Math.PI);
        if (IsHorizon)
        {
            Array.Copy(_levels, _history[_historyHead], Bands);
            _historyHead = (_historyHead + 1) % Depth;
        }
        else
        {
            foreach (var row in _history) Array.Clear(row);
            _historyHead = 0;
        }
        if (IsNebula) _nebula.Update(_levels);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        context.DrawRectangle(Background, null, new Rect(0, 0, w, h));
        if (IsNebula)
        {
            _nebula.Render(context, w, h, _levels);
            return;
        }
        if (IsHorizon)
        {
            RenderHorizon(context, w, h);
            return;
        }
        if (IsRadial)
        {
            RenderPulsar(context, w, h);
            return;
        }
        for (int i = 1; i < 7; i++)
            context.DrawLine(GridPen, new Point(0, h*i/7), new Point(w, h*i/7));
        double step = w / Bands, gap = Math.Min(3, step * .2);
        for (int i = 0; i < Bands; i++)
        {
            double height = _levels[i] * h;
            if (height > 0)
                context.DrawRectangle(_colors[i], null, new Rect(i*step + gap/2, h-height, step-gap, height));
        }
    }
    private void RenderPulsar(DrawingContext context, double w, double h)
    {
        using var clip = context.PushClip(new Rect(0, 0, w, h));
        var center = new Point(w / 2, h / 2);
        double radius = Math.Min(w, h) * .23 * (1 + .18 * _bass);
        for (int i = 0; i < _stars.Length; i++)
        {
            var star = _stars[i];
            double x = (star.X + _angle / (2 * Math.PI)) % 1 * w;
            double y = star.Y * h;
            double size = .5 + 1.3 * _bass * (.5 + .5 * Math.Sin(_angle * 5 + star.Phase));
            context.DrawEllipse(Star, null, new Point(x, y), size, size);
        }
        context.DrawEllipse(null, Orbit, center, radius * 1.12, radius * 1.12);
        context.DrawEllipse(null, Orbit, center, radius * 1.68, radius * 1.68);
        context.DrawEllipse(null, Core, center, radius * .85, radius * .85);
        for (int i = 0; i < Bands * 2; i++)
        {
            int band = i < Bands ? i : Bands * 2 - 1 - i;
            double theta = _angle + i * Math.PI / Bands;
            double a = radius * 1.06;
            double b = a + radius * (.06 + .76 * _levels[band]);
            var p = new Point(center.X + Math.Cos(theta) * a, center.Y + Math.Sin(theta) * a);
            var q = new Point(center.X + Math.Cos(theta) * b, center.Y + Math.Sin(theta) * b);
            context.DrawLine(_glow[band], p, q);
            context.DrawLine(_rays[band], p, q);
            double particleRadius = b + radius * (.08 + .13 * _levels[band]);
            if (_levels[band] > .08)
                context.DrawEllipse(_colors[band], null,
                    new Point(center.X + Math.Cos(theta) * particleRadius, center.Y + Math.Sin(theta) * particleRadius),
                    1 + 2 * _levels[band], 1 + 2 * _levels[band]);
        }
    }
    private void RenderHorizon(DrawingContext context, double w, double h)
    {
        using var clip = context.PushClip(new Rect(0, 0, w, h));
        double horizon = h * .25;
        context.DrawLine(Orbit, new Point(0, horizon), new Point(w, horizon));
        for (int z = 0; z < Depth; z++)
        {
            var row = _history[(_historyHead + z) % Depth];
            double t = z / (double)(Depth - 1);
            for (int b = 0; b < Bands; b++)
            {
                Point p = TerrainPoint(w, h, t, b, row[b]);
                if (b > 0)
                    context.DrawLine(_terrainPens[z], TerrainPoint(w, h, t, b - 1, row[b - 1]), p);
                if (z > 0 && b % 3 == 0)
                {
                    var previous = _history[(_historyHead + z - 1) % Depth];
                    context.DrawLine(_depthPens[z], TerrainPoint(w, h, (z - 1.0) / (Depth - 1), b, previous[b]), p);
                }
            }
        }
    }

    private static Point TerrainPoint(double w, double h, double t, int band, double level)
    {
        double perspective = .18 + .82 * t * t;
        double x = w / 2 + (band / (double)(Bands - 1) - .5) * w * .96 * perspective;
        double y = h * (.25 + .64 * t * t) - level * h * .36 * perspective;
        return new Point(x, y);
    }
}
