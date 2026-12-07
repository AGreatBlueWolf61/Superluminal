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
    private static readonly Pen GridPen = new(Brush.Parse("#25364D"), 1);

    public SpectrumView()
    {
        for (int i = 0; i < N; i++) _window[i] = .5 - .5 * Math.Cos(2 * Math.PI * i / (N - 1));
        for (int i = 0; i < Bands; i++)
        {
            double t = i / (double)(Bands - 1);
            _colors[i] = new SolidColorBrush(Color.FromRgb((byte)(50 + 130*t), (byte)(225 - 90*t), 255));
        }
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
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        context.DrawRectangle(Background, null, new Rect(0, 0, w, h));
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
}
