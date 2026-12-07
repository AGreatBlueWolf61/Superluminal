using System;

namespace Superluminal.Visualizations.Modules;

// The module owns a fixed-resolution surface. The host only supplies audio and
// presents pixels, so other independently licensed modules can use the same API.
public interface ISoftwareVisualization
{
    int Width { get; }
    int Height { get; }
    int[] Pixels { get; } // 0x00RRGGBB, top row first
    void Render(ReadOnlySpan<float> left, ReadOnlySpan<float> right, double gain,
        double bass, double mid, double treble, double seconds);
    void Reset();
}

// Original Superluminal effect: layered stereo lines and integer-pixel feedback.
public sealed class PrismWeaveModule : ISoftwareVisualization
{
    public int Width => 480;
    public int Height => 300;
    private int[] _front = new int[480 * 300], _back = new int[480 * 300];
    public int[] Pixels => _front;
    private double _time;
    private readonly int[] _rowColors = new int[300];

    public void Reset()
    {
        Array.Clear(_front);
        Array.Clear(_back);
        _time = 0;
    }

    public void Render(ReadOnlySpan<float> left, ReadOnlySpan<float> right, double gain,
        double bass, double mid, double treble, double seconds)
    {
        double dt = Math.Clamp(seconds, 1.0 / 120, .1);
        _time += dt * (.62 + .55 * bass);
        double t = _time;
        double hue = t * .028;
        int w = Width, h = Height;
        double zoom = 1 - (.002 + bass * .006) * dt * 30;
        double shear = .008 * Math.Sin(t * .32) * dt * 30;
        double shift = Math.Sin(t * .21) * .65 * dt * 30;
        int decay = (int)Math.Round(255 * (1 - Math.Pow(.87, dt * 30)));
        for (int y = 0; y < h; y++)
        {
            double fy = (double)y / (h - 1);
            _rowColors[y] = Color(hue + .36 + fy * .15, .13 + .055 * fy);
            int sy = (int)Math.Round((y - h * .5) * zoom + h * .5);
            double xBias = (y - h * .5) * shear + shift;
            for (int x = 0; x < w; x++)
            {
                int sx = (int)Math.Round((x - w * .5) * zoom + w * .5 + xBias);
                int bg = _rowColors[y];
                int prev = (uint)sx < (uint)w && (uint)sy < (uint)h ? _front[sy * w + sx] : bg;
                _back[y * w + x] = Blend(prev, bg, decay);
            }
        }

        int n = Math.Min(left.Length, right.Length);
        if (n > 1)
        {
            // Three line families: different pivots and directions, alternating
            // stereo channels. Each family has four thin, translucent offsets.
            for (int group = 0; group < 3; group++)
            {
                double phase = t * (.15 + group * .037) + group * 1.93;
                double c = Math.Cos(phase), s = Math.Sin(phase);
                double cx = w * (.5 + .17 * Math.Sin(t * .23 + group * 2.1));
                double cy = h * (.5 + .16 * Math.Cos(t * .27 + group * 1.8));
                double span = w * (.64 + .16 * Math.Sin(t * .19 + group));
                double spread = 2.5 + 5.5 * mid;
                for (int line = 0; line < 4; line++)
                {
                    var samples = ((group + line) & 1) == 0 ? left : right;
                    int col = Color(hue + group * .23 + line * .038, .85);
                    int opacity = (int)(65 + 100 * Math.Clamp(mid + bass * .5 + treble * .2, 0, 1));
                    int oldX = 0, oldY = 0;
                    for (int j = 0; j < 256; j++)
                    {
                        double x = j / 255.0;
                        int index = n - Math.Min(n, 1024) + j * (Math.Min(n, 1024) - 1) / 255;
                        double raw = samples[index];
                        if (!double.IsFinite(raw)) raw = 0;
                        double signal = Math.Clamp(raw * gain, -1, 1);
                        double side = signal * h * (.035 + .05 * bass)
                            + (line - 1.5) * spread * (x - .12);
                        double along = (x - .5) * span;
                        int px = (int)Math.Round(cx + along * c - side * s);
                        int py = (int)Math.Round(cy + along * s + side * c);
                        if (j > 0) Line(oldX, oldY, px, py, col, opacity);
                        oldX = px; oldY = py;
                    }
                }
            }
        }
        (_front, _back) = (_back, _front);
    }

    private void Line(int x0, int y0, int x1, int y1, int color, int alpha)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            if ((uint)x0 < (uint)Width && (uint)y0 < (uint)Height)
            {
                int i = y0 * Width + x0;
                _back[i] = Blend(_back[i], color, alpha);
            }
            if (x0 == x1 && y0 == y1) break;
            int e2 = err * 2;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    private static int Blend(int a, int b, int t)
    {
        int inv = 255 - t;
        int r = (((a >> 16) & 255) * inv + ((b >> 16) & 255) * t + 127) / 255;
        int g = (((a >> 8) & 255) * inv + ((b >> 8) & 255) * t + 127) / 255;
        int blue = ((a & 255) * inv + (b & 255) * t + 127) / 255;
        return (r << 16) | (g << 8) | blue;
    }

    private static int Color(double hue, double brightness)
    {
        int r = (int)(255 * brightness * (.5 + .5 * Math.Cos(Math.Tau * hue)));
        int g = (int)(255 * brightness * (.5 + .5 * Math.Cos(Math.Tau * (hue + .3333))));
        int b = (int)(255 * brightness * (.5 + .5 * Math.Cos(Math.Tau * (hue + .6667))));
        return (r << 16) | (g << 8) | b;
    }
}
