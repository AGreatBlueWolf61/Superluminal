using System;

namespace Superluminal.Visualizations.Modules;

// Original procedural artwork. Each style injects fresh geometry into its
// own persistent RGB field, then transports and fades that field every frame.
public sealed class KineticFieldModule : ISoftwareVisualization
{
    public enum Style { VectorBloom, Maelstrom, ChromaticTides }
    private readonly Style _style;
    public int Width => 512;
    public int Height => 320;
    private int[] _front = new int[512 * 320], _back = new int[512 * 320];
    public int[] Pixels => _front;
    private double _time, _bass, _mid, _treble, _volume;
    private readonly double[] _left = new double[256], _right = new double[256];

    public KineticFieldModule(Style style) => _style = style;

    public void Reset()
    {
        Array.Clear(_front);
        Array.Clear(_back);
        Array.Clear(_left);
        Array.Clear(_right);
        _time = _bass = _mid = _treble = _volume = 0;
    }

    public void Render(ReadOnlySpan<float> left, ReadOnlySpan<float> right, double gain,
        double bass, double mid, double treble, double seconds)
    {
        double dt = double.IsFinite(seconds) ? Math.Clamp(seconds, 1.0 / 120, .1) : 1.0 / 30;
        gain = double.IsFinite(gain) ? Math.Clamp(gain, 0, 12) : 1;
        double sum = 0;
        for (int i = 0; i < 256; i++)
        {
            _left[i] = ReadSample(left, i, gain);
            _right[i] = ReadSample(right, i, gain);
            sum += _left[i] * _left[i] + _right[i] * _right[i];
        }
        _volume = Follow(_volume, Math.Sqrt(sum / 512), dt);
        _bass = Follow(_bass, Unit(bass), dt);
        _mid = Follow(_mid, Unit(mid), dt);
        _treble = Follow(_treble, Unit(treble), dt);
        _time += dt * (.52 + .7 * _bass + .24 * _volume);

        Transport(dt);
        switch (_style)
        {
            case Style.VectorBloom: DrawBloom(); break;
            case Style.Maelstrom: DrawVortex(); break;
            case Style.ChromaticTides: DrawTides(); break;
        }
        (_front, _back) = (_back, _front);
    }

    private static double Unit(double x) => double.IsFinite(x) ? Math.Clamp(x, 0, 1) : 0;
    private static double Follow(double old, double target, double dt)
        => old + (target - old) * (1 - Math.Exp(-dt * (target > old ? 18 : 5)));

    private static double ReadSample(ReadOnlySpan<float> buffer, int i, double gain)
    {
        if (buffer.IsEmpty) return 0;
        int n = Math.Min(buffer.Length, 1024);
        double value = buffer[buffer.Length - n + i * (n - 1) / 255];
        return double.IsFinite(value) ? Math.Clamp(value * gain, -1, 1) : 0;
    }

    private void Transport(double dt)
    {
        double rate = dt * 30;
        double t = _time;
        double zoom, turn, bend, horizontal;
        switch (_style)
        {
            case Style.VectorBloom:
                zoom = 1 - (.008 + .016 * _bass) * rate;
                turn = .006 * Math.Sin(t * .39) * rate;
                bend = 1.8 * rate; horizontal = 0;
                break;
            case Style.Maelstrom:
                zoom = 1 - (.013 + .021 * _bass) * rate;
                turn = (.021 + .014 * _mid) * rate;
                bend = 3.5 * rate; horizontal = .5 * Math.Sin(t) * rate;
                break;
            default:
                zoom = 1 - .0025 * rate;
                turn = .003 * Math.Cos(t * .23) * rate;
                bend = (2.8 + 5 * _mid) * rate; horizontal = (1.2 + 2 * _bass) * rate;
                break;
        }
        double c = Math.Cos(turn) * zoom, s = Math.Sin(turn) * zoom;
        double cx = Width * (.5 + .08 * Math.Sin(t * .24));
        double cy = Height * (.5 + .10 * Math.Cos(t * .27));
        int fade = (int)Math.Round(256 * Math.Pow(_style == Style.ChromaticTides ? .88 : .91, rate));

        for (int y = 0; y < Height; y++)
        {
            double dy = y - cy;
            double ax = cx - c * cx - s * dy + horizontal
                + bend * Math.Sin(y * .026 + t * 1.2);
            double ay = cy - s * cx + c * dy;
            for (int x = 0; x < Width; x++, ax += c, ay += s)
            {
                int p = Sample(ax, ay);
                int r = ((p >> 16) & 255) * fade >> 8;
                int g = ((p >> 8) & 255) * fade >> 8;
                int b = (p & 255) * fade >> 8;
                _back[y * Width + x] = (r << 16) | (g << 8) | b;
            }
        }
    }

    private int Sample(double x, double y)
    {
        if (x < 0 || y < 0 || x >= Width - 1 || y >= Height - 1) return 0;
        int ix = (int)x, iy = (int)y;
        int fx = (int)((x - ix) * 256), fy = (int)((y - iy) * 256);
        int p = iy * Width + ix;
        return Mix(Mix(_front[p], _front[p + 1], fx),
            Mix(_front[p + Width], _front[p + Width + 1], fx), fy);
    }

    private static int Mix(int a, int b, int t)
    {
        int i = 256 - t;
        int r = (((a >> 16) & 255) * i + ((b >> 16) & 255) * t) >> 8;
        int g = (((a >> 8) & 255) * i + ((b >> 8) & 255) * t) >> 8;
        int bl = ((a & 255) * i + (b & 255) * t) >> 8;
        return (r << 16) | (g << 8) | bl;
    }

    // Rotating, offset polygon layers with diagonal facets. Bass opens the
    // whole structure; stereo samples bend individual corners.
    private void DrawBloom()
    {
        const int layers = 8, sides = 9;
        Span<int> xs = stackalloc int[layers * sides];
        Span<int> ys = stackalloc int[layers * sides];
        double t = _time, hue = t * .045;
        double cx = Width * (.5 + .12 * Math.Sin(t * .44));
        double cy = Height * (.5 + .09 * Math.Cos(t * .37));
        double spin = t * .32 + .45 * Math.Sin(t * .29);
        for (int layer = 0; layer < layers; layer++)
        {
            double radius = (21 + layer * 31) * (1 + .20 * _bass);
            for (int j = 0; j < sides; j++)
            {
                double a = j * Math.Tau / sides + spin + layer * (.12 + .11 * Math.Sin(t * .48));
                int index = (j * 27 + layer * 13) & 255;
                double wave = (layer & 1) == 0 ? _left[index] : _right[index];
                double r = radius + wave * (8 + 15 * _mid);
                int k = layer * sides + j;
                xs[k] = (int)Math.Round(cx + r * Math.Cos(a) * 1.24);
                ys[k] = (int)Math.Round(cy + r * Math.Sin(a) * .86);
            }
        }
        int strength = 52 + (int)(125 * _volume + 44 * _treble);
        for (int layer = 0; layer < layers; layer++)
        for (int j = 0; j < sides; j++)
        {
            int i = layer * sides + j, next = layer * sides + (j + 1) % sides;
            int color = Hue(hue + layer * .086 + j * .028);
            Line(xs[i], ys[i], xs[next], ys[next], color, strength, true);
            if (layer == 0) continue;
            int previous = (layer - 1) * sides + (j + (layer & 1)) % sides;
            Line(xs[i], ys[i], xs[previous], ys[previous], Hue(hue + .37 + j * .044), strength * 2 / 3, false);
        }
    }

    // Multiple continuous spiral filaments. The feedback advects the old
    // curves into one rotating field rather than drawing independent particles.
    private void DrawVortex()
    {
        double t = _time, hue = t * .055;
        double cx = Width * (.5 + .17 * Math.Sin(t * .28));
        double cy = Height * (.5 + .13 * Math.Cos(t * .31));
        int strength = 45 + (int)(125 * _volume + 50 * _bass);
        for (int arm = 0; arm < 9; arm++)
        {
            int ox = 0, oy = 0;
            var wave = (arm & 1) == 0 ? _left : _right;
            int color = Hue(hue + arm * .096);
            for (int j = 0; j < 256; j++)
            {
                double u = j / 255.0;
                double r = 9 + 340 * u * u;
                double wiggle = wave[j] * (.12 + .3 * _mid);
                double a = arm * Math.Tau / 9 + t * .75 + (2.7 + .85 * Math.Sin(t * .24)) * Math.Log(1 + u * 6) + wiggle;
                r += 16 * _bass * Math.Sin(u * 9 - t * 2 + arm) + 12 * wave[j];
                int x = (int)Math.Round(cx + r * Math.Cos(a));
                int y = (int)Math.Round(cy + r * Math.Sin(a) * .83);
                if (j > 0) Line(ox, oy, x, y, color, strength, j % 3 == 0);
                ox = x; oy = y;
            }
        }
    }

    // Layered, nearly full-width chromatic sheets. Alternating stereo traces
    // create fine luminous filaments inside a larger flowing field.
    private void DrawTides()
    {
        double t = _time, hue = .52 + t * .038;
        int strength = 28 + (int)(100 * _volume + 48 * _mid);
        for (int band = 0; band < 8; band++)
        {
            var wave = (band & 1) == 0 ? _left : _right;
            for (int strand = 0; strand < 5; strand++)
            {
                int ox = 0, oy = 0;
                int color = Hue(hue + band * .12 + strand * .025);
                for (int j = 0; j < 256; j++)
                {
                    double u = j / 255.0, phase = band * .7 + t * .48;
                    double arch = Math.Sin(u * 5.2 + phase) * (34 + 38 * _bass)
                        + Math.Cos(u * 9.1 - t * .82 + band * .49) * (14 + 18 * _mid);
                    double y0 = Height * ((band + .5) / 8.0) + arch;
                    double flare = Math.Sin(Math.PI * u) * (3 + 7 * _bass);
                    int x = (int)Math.Round(u * (Width + 32) - 16);
                    int y = (int)Math.Round(y0 + (strand - 2) * flare + wave[j] * (5 + 15 * _treble));
                    if (j > 0) Line(ox, oy, x, y, color, strength, strand == 2);
                    ox = x; oy = y;
                }
            }
        }
    }

    private static int Hue(double hue)
    {
        double h = (hue - Math.Floor(hue)) * 6;
        int sector = (int)h;
        int f = (int)((h - sector) * 235), q = 235 - f;
        return sector switch
        {
            0 => (255 << 16) | ((20 + f) << 8) | 20,
            1 => ((20 + q) << 16) | (255 << 8) | 20,
            2 => (20 << 16) | (255 << 8) | (20 + f),
            3 => (20 << 16) | ((20 + q) << 8) | 255,
            4 => ((20 + f) << 16) | (20 << 8) | 255,
            _ => (255 << 16) | (20 << 8) | (20 + q)
        };
    }

    private void Line(int x0, int y0, int x1, int y1, int color, int strength, bool glow)
    {
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
        int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
        int err = dx + dy;
        while (true)
        {
            if (glow)
            {
                int soft = strength / 5;
                Add(x0 - 1, y0, color, soft); Add(x0 + 1, y0, color, soft);
                Add(x0, y0 - 1, color, soft); Add(x0, y0 + 1, color, soft);
            }
            Add(x0, y0, color, strength);
            if (x0 == x1 && y0 == y1) break;
            int e = 2 * err;
            if (e >= dy) { err += dy; x0 += sx; }
            if (e <= dx) { err += dx; y0 += sy; }
        }
    }

    private void Add(int x, int y, int color, int strength)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
        int i = y * Width + x, p = _back[i];
        int r = Math.Min(255, ((p >> 16) & 255) + (((color >> 16) & 255) * strength >> 8));
        int g = Math.Min(255, ((p >> 8) & 255) + (((color >> 8) & 255) * strength >> 8));
        int b = Math.Min(255, (p & 255) + ((color & 255) * strength >> 8));
        _back[i] = (r << 16) | (g << 8) | b;
    }
}
