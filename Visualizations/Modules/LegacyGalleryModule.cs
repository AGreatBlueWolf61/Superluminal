using System;

namespace Superluminal.Visualizations.Modules;

// Eleven independent, original designs for the classic visualization families.
// Uses the existing MIT-adapted packed-RGB presenter; no legacy preset assets.
public sealed class LegacyGalleryModule : ISoftwareVisualization
{
    public enum Style { Battery, Ambience, Plenoptic, MusicalColors, BarsWaves, Spikes, Particle, Alchemy3D, Bubbles, Ribbons, Gigertron3D }
    private readonly Style _style;
    public int Width => 480;
    public int Height => 300;
    public int[] Pixels { get; } = new int[480 * 300];
    private readonly int[] _history = new int[480 * 300];
    private readonly double[] _left = new double[256], _right = new double[256];
    private readonly double[] _real = new double[512], _imag = new double[512], _bands = new double[48], _peaks = new double[48], _magnitudes = new double[256];
    private readonly double[] _column = new double[480];
    private double _time, _bass, _mid, _treble, _volume;
    private Random _random = new(49);
    private readonly double[] _px = new double[420], _py = new double[420], _pz = new double[420];

    public LegacyGalleryModule(Style style) { _style = style; Reset(); }

    public void Reset()
    {
        Array.Clear(Pixels); Array.Clear(_history); Array.Clear(_bands); Array.Clear(_peaks);
        _time = _bass = _mid = _treble = _volume = 0;
        _random = new Random(49 + (int)_style);
        for (int i = 0; i < _px.Length; i++)
        { _px[i] = _random.NextDouble(); _py[i] = _random.NextDouble(); _pz[i] = _random.NextDouble(); }
    }

    public void Render(ReadOnlySpan<float> left, ReadOnlySpan<float> right, double gain,
        double bass, double mid, double treble, double seconds)
    {
        double dt = double.IsFinite(seconds) ? Math.Clamp(seconds, .008, .10) : 1.0 / 30;
        gain = double.IsFinite(gain) ? Math.Clamp(gain, 0, 12) : 1;
        double sum = 0;
        for (int i = 0; i < 256; i++)
        {
            _left[i] = Audio(left, i, 256, gain); _right[i] = Audio(right, i, 256, gain);
            sum += _left[i] * _left[i] + _right[i] * _right[i];
        }
        _bass = Follow(_bass, Unit(bass), dt); _mid = Follow(_mid, Unit(mid), dt);
        _treble = Follow(_treble, Unit(treble), dt); _volume = Follow(_volume, Math.Sqrt(sum / 512), dt);
        _time += dt * (.65 + .75 * _bass);

        // FFT is needed only by measurement/geometry modes.
        if (_style is Style.BarsWaves or Style.Spikes or Style.Gigertron3D or Style.MusicalColors)
            Spectrum(left, right, gain, dt);

        switch (_style)
        {
            case Style.Battery: Battery(dt); break;
            case Style.Ambience: Field(false); break;
            case Style.Plenoptic: Field(true); break;
            case Style.MusicalColors: MusicalColors(); break;
            case Style.BarsWaves: BarsWaves(); break;
            case Style.Spikes: Spikes(dt); break;
            case Style.Particle: Particles(dt, false); break;
            case Style.Alchemy3D: Alchemy3D(dt); break;
            case Style.Bubbles: Particles(dt, true); break;
            case Style.Ribbons: Ribbons(dt); break;
            case Style.Gigertron3D: Towers(); break;
        }
    }

    private static double Unit(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0;
    private static double Follow(double a, double b, double dt) => a + (b - a) * (1 - Math.Exp(-dt * (b > a ? 18 : 6)));
    private static double Audio(ReadOnlySpan<float> a, int i, int count, double gain)
    {
        if (a.IsEmpty) return 0;
        int n = Math.Min(a.Length, 1024);
        double x = a[a.Length - n + i * (n - 1) / (count - 1)];
        return double.IsFinite(x) ? Math.Clamp(x * gain, -1, 1) : 0;
    }
    private void Spectrum(ReadOnlySpan<float> l, ReadOnlySpan<float> r, double gain, double dt)
    {
        Array.Clear(_magnitudes);
        AccumulateSpectrum(l, gain);
        AccumulateSpectrum(r, gain);
        for (int i = 0; i < _bands.Length; i++)
        {
            int lo = Math.Max(1, (int)Math.Pow(255, i / 48.0));
            int hi = Math.Min(256, Math.Max(lo + 1, (int)Math.Pow(255, (i + 1) / 48.0)));
            double m = 0;
            for (int j = lo; j < hi; j++) m = Math.Max(m, _magnitudes[j]);
            _bands[i] = Follow(_bands[i], Math.Clamp(Math.Sqrt(m) * 1.45, 0, 1), dt);
            _peaks[i] = Math.Max(_bands[i], _peaks[i] - dt * .55);
        }
    }

    private void AccumulateSpectrum(ReadOnlySpan<float> samples, double gain)
    {
        for (int i = 0, j = 0; i < 512; i++)
        {
            _real[j] = Audio(samples, i, 512, gain) * (.5 - .5 * Math.Cos(Math.Tau * i / 511));
            _imag[j] = 0;
            int bit = 256;
            while (bit != 0 && (j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
        }
        for (int n = 2; n <= 512; n <<= 1)
        for (int k = 0; k < n / 2; k++)
        {
            double a = -Math.Tau * k / n, c = Math.Cos(a), s = Math.Sin(a);
            for (int i = k; i < 512; i += n)
            {
                int j = i + n / 2;
                double re = _real[j] * c - _imag[j] * s, im = _real[j] * s + _imag[j] * c;
                _real[j] = _real[i] - re; _imag[j] = _imag[i] - im;
                _real[i] += re; _imag[i] += im;
            }
        }
        for (int i = 0; i < _magnitudes.Length; i++)
            _magnitudes[i] = Math.Max(_magnitudes[i], Math.Sqrt(_real[i] * _real[i] + _imag[i] * _imag[i]) / 128);
    }

    private static int Color(double hue, double brightness = 1)
    {
        brightness = Math.Clamp(brightness, 0, 1);
        double k = (hue - Math.Floor(hue)) * 6;
        int f = (int)((k - Math.Floor(k)) * 229), q = 229 - f;
        int c = ((int)k) switch { 0 => (255 << 16) | ((26 + f) << 8) | 26,
            1 => ((26 + q) << 16) | (255 << 8) | 26, 2 => (26 << 16) | (255 << 8) | (26 + f),
            3 => (26 << 16) | ((26 + q) << 8) | 255, 4 => ((26 + f) << 16) | (26 << 8) | 255,
            _ => (255 << 16) | (26 << 8) | (26 + q) };
        return Dim(c, brightness);
    }
    private static int Dim(int c, double f) => ((int)(((c >> 16) & 255) * f) << 16) | ((int)(((c >> 8) & 255) * f) << 8) | (int)((c & 255) * f);
    private void Add(int x, int y, int c, double a = 1)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
        int i = y * Width + x, p = Pixels[i];
        int r = Math.Min(255, ((p >> 16) & 255) + (int)(((c >> 16) & 255) * a));
        int g = Math.Min(255, ((p >> 8) & 255) + (int)(((c >> 8) & 255) * a));
        int b = Math.Min(255, (p & 255) + (int)((c & 255) * a));
        Pixels[i] = (r << 16) | (g << 8) | b;
    }
    private void Dot(double x, double y, double radius, int c, double opacity = 1)
    {
        int rad = Math.Clamp((int)Math.Ceiling(radius), 1, 45), cx = (int)x, cy = (int)y;
        for (int dy = -rad; dy <= rad; dy++)
        for (int dx = -rad; dx <= rad; dx++)
        {
            double d = (dx * dx + dy * dy) / (double)(rad * rad);
            if (d <= 1) Add(cx + dx, cy + dy, c, (1 - d) * opacity);
        }
    }
    private void Line(double ax, double ay, double bx, double by, int c, double a = 1, bool glow = false)
    {
        int x = (int)Math.Round(ax), y = (int)Math.Round(ay), x1 = (int)Math.Round(bx), y1 = (int)Math.Round(by);
        int dx = Math.Abs(x1 - x), dy = -Math.Abs(y1 - y), sx = x < x1 ? 1 : -1, sy = y < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            Add(x, y, c, a);
            if (glow) { Add(x + 1, y, c, a * .18); Add(x, y + 1, c, a * .18); }
            if (x == x1 && y == y1) break;
            int e = 2 * err;
            if (e >= dy) { err += dy; x += sx; }
            if (e <= dx) { err += dx; y += sy; }
        }
    }
    private void Rect(int x0, int y0, int x1, int y1, int c)
    {
        x0 = Math.Clamp(x0, 0, Width); x1 = Math.Clamp(x1, 0, Width);
        y0 = Math.Clamp(y0, 0, Height); y1 = Math.Clamp(y1, 0, Height);
        if (x1 <= x0 || y1 <= y0) return;
        for (int y = y0; y < y1; y++) Array.Fill(Pixels, c, y * Width + x0, x1 - x0);
    }
    private void Fade(double dt, double retention)
    {
        double f = Math.Pow(retention, dt * 30);
        for (int i = 0; i < Pixels.Length; i++) Pixels[i] = Dim(Pixels[i], f);
    }
    private void Feedback(double dt)
    {
        Array.Copy(Pixels, _history, Pixels.Length);
        double angle = (.009 + .025 * _bass) * dt * 30, z = 1 - (.016 + .018 * _bass) * dt * 30;
        double c = Math.Cos(angle) * z, s = Math.Sin(angle) * z, fade = Math.Pow(.92, dt * 30);
        for (int y = 0; y < Height; y++)
        {
            double dy = y - 150, u = 240 - c * 240 - s * dy + 3 * Math.Sin(y * .041 + _time), v = 150 - s * 240 + c * dy;
            for (int x = 0; x < Width; x++, u += c, v += s)
            {
                int ix = (int)Math.Round(u), iy = (int)Math.Round(v);
                Pixels[y * Width + x] = (uint)ix < (uint)Width && (uint)iy < (uint)Height ? Dim(_history[iy * Width + ix], fade) : 0;
            }
        }
    }

    private void Battery(double dt)
    {
        Feedback(dt);
        double t = _time, a = .18 + .65 * _volume;
        for (int j = 0; j < 7; j++)
        {
            double phase = t * .74 + j * Math.Tau / 7, cx = 240 + 66 * Math.Sin(t * .5 + j), cy = 150 + 45 * Math.Cos(t * .42 + j);
            int c = Color(t * .036 + j * .125); double ox = 0, oy = 0;
            for (int i = 0; i <= 64; i++)
            {
                double f = i / 64.0, th = phase + f * Math.Tau * 1.5;
                double rad = 26 + 125 * f + 36 * _bass + _left[(i * 3) & 255] * 18;
                double x = cx + Math.Cos(th) * rad, y = cy + Math.Sin(th * 1.8) * rad * .65;
                if (i > 0) Line(ox, oy, x, y, c, a, true); ox = x; oy = y;
            }
        }
    }
    private void Field(bool optical)
    {
        double t = _time, ct = Math.Cos(t * .19), st = Math.Sin(t * .19);
        for (int x = 0; x < Width; x++) _column[x] = Math.Sin(x * (.031 + .018 * _bass) + t * .8);
        for (int y = 0; y < Height; y++)
        {
            double sy = Math.Sin(y * .036 - t * .67);
            for (int x = 0; x < Width; x++)
            {
                double u = (x - 240) / 240.0, v = (y - 150) / 150.0;
                double z = optical ? Math.Sin((u * u - v * v) * (15 + 7 * _mid) + t * 1.2 + 2 * _column[x])
                    : Math.Sin(4 * (u * ct + v * st) + 2 * sy + 1.6 * _column[x] + t * .48);
                double field = .5 + z * .5;
                double glow = optical ? Math.Pow(field, 4) : Math.Pow(field, 2);
                Pixels[y * Width + x] = Color(t * .047 + .24 * sy + .24 * _column[x] + field * .17,
                    (.15 + .72 * glow) * (.53 + .47 * Math.Max(_bass, _volume)));
            }
        }
    }
    private void MusicalColors()
    {
        Array.Fill(Pixels, 0x09051B);
        for (int j = 0; j < 8; j++)
        for (int i = 0; i < 12; i++)
        {
            double e = _bands[(i * 4 + j * 3) % 48], v = .16 + .8 * e;
            int x = i * 40, y = j * 38;
            int col = Color(_time * .042 + i * .052 + j * .092, v);
            Rect(x + 2, y + 2, x + 38, y + 36, Dim(col, .40));
            int gap = (int)(16 * (1 - e));
            Rect(x + 3 + gap, y + 3 + gap, x + 37 - gap, y + 35 - gap, col);
            Line(x + 2, y + 2, x + 38, y + 36, col, .38);
        }
    }
    private void BarsWaves()
    {
        Array.Fill(Pixels, 0x080E16);
        for (int i = 0; i < 48; i++)
        {
            int x = i * 10 + 1, n = (int)(_bands[i] * 19);
            for (int j = 0; j <= n; j++)
                Rect(x, 142 - j * 7, x + 8, 148 - j * 7, Color(.65 - i * .011 + j * .006, .26 + j * .035));
            int p = (int)(_peaks[i] * 135);
            Rect(x, 143 - p, x + 8, 145 - p, 0xD7F4FF);
        }
        Line(0, 154, Width - 1, 154, 0x21405E, .8);
        for (int k = 1; k < 256; k++)
        {
            double x0 = (k - 1) * 479.0 / 255, x1 = k * 479.0 / 255;
            Line(x0, 190 + _left[k - 1] * 32, x1, 190 + _left[k] * 32, 0x49E7FF, .82, true);
            Line(x0, 258 + _right[k - 1] * 32, x1, 258 + _right[k] * 32, 0xD18AFF, .82, true);
        }
    }
    private void Spikes(double dt)
    {
        Fade(dt, .82);
        double t = _time;
        for (int i = 0; i < 96; i++)
        {
            double e = _bands[i % 48], a = i * Math.Tau / 96 + t * .24, co = Math.Cos(a), si = Math.Sin(a);
            double r = 28 + 17 * _bass, outer = r + 12 + 160 * e;
            int c = Color(t * .035 + i / 96.0);
            Line(240 + r * co, 150 + r * si, 240 + outer * co, 150 + outer * si, c, .19 + .8 * e, true);
            if (e > .45) Dot(240 + outer * co, 150 + outer * si, 2 + 4 * e, c, .6);
        }
    }
    private void Particles(double dt, bool bubbles)
    {
        Fade(dt, bubbles ? .75 : .88);
        int count = bubbles ? 42 : 420;
        for (int i = 0; i < count; i++)
        {
            double speed = .03 + .16 * _pz[i] + .12 * _bass;
            _py[i] -= speed * dt; _px[i] += Math.Sin(_time * .82 + i * .81) * dt * .032;
            _px[i] -= Math.Floor(_px[i]); _py[i] -= Math.Floor(_py[i]);
            double x = _px[i] * Width, y = _py[i] * Height, r = bubbles ? 7 + 24 * _pz[i] * (1 + .3 * _bass) : 1 + 3 * _pz[i];
            int c = Color(i * .057 + _time * .024 + _pz[i] * .25);
            if (!bubbles) { Dot(x, y, r, c, .25 + .7 * _volume); continue; }
            Dot(x, y, r, c, .11 + .15 * _volume);
            double ox = x+r, oy = y;
            for (int k = 1; k <= 40; k++)
            {
                double a = k * Math.Tau / 40, nx = x+r*Math.Cos(a), ny = y+r*Math.Sin(a);
                Line(ox,oy,nx,ny,c,.45,true); ox=nx; oy=ny;
            }
            Dot(x-r*.3,y-r*.35,r*.22,0xCFF4FF,.8);
        }
    }
    private (double X, double Y) Project(double x,double y,double z)
    {
        double a=_time*.44, c=Math.Cos(a),s=Math.Sin(a);
        double xx=x*c-z*s, zz=x*s+z*c+4.6;
        double yy=y*Math.Cos(.38)-zz*Math.Sin(.15)+.7;
        double scale=165/Math.Max(1.5,zz);
        return (240+xx*scale,150+yy*scale);
    }
    private void Alchemy3D(double dt)
    {
        Fade(dt,.67);
        for(int i=0;i<24;i++)
        {
            double a=i*Math.Tau/24, ox=0,oy=0;
            int col=Color(_time*.055+i/24.0);
            for(int j=0;j<=32;j++)
            {
                double b=j*Math.Tau/32, rad=1.75+(.48+.35*_bass)*Math.Cos(b);
                var p=Project(rad*Math.Cos(a),(.48+.35*_bass)*Math.Sin(b)+_left[(i*9+j*3)&255]*.15,rad*Math.Sin(a));
                if(j>0)Line(ox,oy,p.X,p.Y,col,.37+.42*_volume,true);
                var q=Project(rad*Math.Cos(a+Math.Tau/24),(.48+.35*_bass)*Math.Sin(b)+_left[((i+1)*9+j*3)&255]*.15,rad*Math.Sin(a+Math.Tau/24));
                if(j%4==0)Line(p.X,p.Y,q.X,q.Y,col,.7,true);
                ox=p.X;oy=p.Y;
            }
        }
    }
    private void Ribbons(double dt)
    {
        Fade(dt,.70);
        for(int band=0;band<6;band++)
        {
            int c=Color(_time*.045+band*.15);
            double ox=0,oy=0,oz=0;
            for(int j=0;j<=96;j++)
            {
                double u=j/96.0,a=u*8+_time*1.1+band*Math.Tau/6;
                double x=(u-.5)*13,y=Math.Sin(a)*(1+.65*_bass)+(band-2.5)*.17,z=Math.Cos(a)*1.1;
                var p=Project(x*.42,y+_right[(j*2)&255]*.16,z);
                double thick=2+8*(.5+.5*Math.Cos(a))*(.5+_volume);
                if(j>0)
                {
                    for(int k=-3;k<=3;k++)
                        Line(ox,oy+k*oz/3,p.X,p.Y+k*thick/3,c,.18+.55*(1-Math.Abs(k)/4.0), k==0);
                }
                ox=p.X;oy=p.Y;oz=thick;
            }
        }
    }
    private void Towers()
    {
        Array.Fill(Pixels,0x07101B);
        // Isometric towers drawn far-to-near, with stacked luminous side panels.
        for(int depth=0;depth<15;depth++)
        for(int z=0;z<8;z++)
        {
            int x=depth-z;if(x<0||x>=8)continue;
            double e=_bands[(x*5+z*3)%48],cx=240+(x-z)*25,cy=96+(x+z)*10;
            int height=5+(int)(e*95),col=Color(.52+_time*.025+(x+z)*.037);
            for(int k=0;k<height;k++)
            {
                int y=(int)cy-k;
                Line(cx-18,y,cx,y+7,Dim(col,.37),1);
                Line(cx,y+7,cx+18,y,Dim(col,.64),1);
            }
            double top=cy-height;
            for(int k=-7;k<=7;k++)
            {
                double half=18*(1-Math.Abs(k)/7.0);
                Line(cx-half,top+k,cx+half,top+k,col,.9);
            }
            Line(cx-18,top,cx,top+7,0xCEEFFF,.75);
            Line(cx,top+7,cx+18,top,0xCEEFFF,.75);
        }
    }
}
