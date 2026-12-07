using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Superluminal.Visualizations;

public sealed class WaveformView : Control
{
    private static readonly IBrush Back = Brush.Parse("#080D18");
    private static readonly Pen GridPen = new(Brush.Parse("#18283C"), 1);
    private static readonly Pen AxisPen = new(Brush.Parse("#34465A"), 1);
    private static readonly Pen LeftPen = new(Brush.Parse("#67E8F9"), 1.5);
    private static readonly Pen RightPen = new(Brush.Parse("#C084FC"), 1.5);
    private readonly float[] _left = new float[2048];
    private readonly float[] _right = new float[2048];
    private double _gain = 4;

    public void SetSamples(float[] left, float[] right, double gain)
    {
        Array.Copy(left, _left, _left.Length);
        Array.Copy(right, _right, _right.Length);
        _gain = gain;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var rect = new Rect(0, 0, w, h);
        using var clip = context.PushClip(rect);
        context.DrawRectangle(Back, null, rect);
        for (int i = 1; i < 12; i++)
        {
            double x = w * i / 12;
            context.DrawLine(GridPen, new Point(x, 0), new Point(x, h));
        }
        for (int i = 1; i < 8; i++)
        {
            double y = h * i / 8;
            context.DrawLine(i is 2 or 4 or 6 ? AxisPen : GridPen, new Point(0, y), new Point(w, y));
        }
        DrawTrace(context, _left, LeftPen, w, h * .25, h * .22);
        DrawTrace(context, _right, RightPen, w, h * .75, h * .22);
    }

    private void DrawTrace(DrawingContext context, float[] samples, Pen pen,
        double width, double center, double amplitude)
    {
        var previous = new Point(0, center - Math.Clamp(samples[0] * _gain, -1, 1) * amplitude);
        for (int i = 1; i < samples.Length; i++)
        {
            var current = new Point(width * i / (samples.Length - 1),
                center - Math.Clamp(samples[i] * _gain, -1, 1) * amplitude);
            context.DrawLine(pen, previous, current);
            previous = current;
        }
    }
}
