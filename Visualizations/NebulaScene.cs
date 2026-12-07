using System;
using Avalonia;
using Avalonia.Media;

namespace Superluminal.Visualizations;

internal sealed class NebulaScene
{
    private const int Count = 1800;
    private readonly Particle[] _particles = new Particle[Count];
    private readonly IBrush[] _colors = new IBrush[48];
    private readonly Pen[] _trails = new Pen[48];
    private readonly IBrush[] _halos = new IBrush[48];
    private static readonly IBrush Space = Brush.Parse("#030510");
    private static readonly Pen Shockwave = new(Brush.Parse("#48687BCF"), 1.5);
    private double _time, _bass, _mid, _treble, _pulse, _baseline;
    private double _shockAge = 2;
    private double _previousBass;
    private readonly double[] _previousLevels = new double[48];
    private double _burst;
    private long _lastTick;
    private readonly record struct Particle(double Radius, double Angle, double Height, double Phase, double Size, int Band);

    public NebulaScene()
    {
        var random = new Random(617);
        for (int i = 0; i < Count; i++)
        {
            double radius = Math.Sqrt(random.NextDouble());
            int arm = i % 4;
            _particles[i] = new Particle(radius,
                arm * Math.PI / 2 + radius * 5 + (random.NextDouble() - .5) * 1.3,
                (random.NextDouble() - .5) * .65, random.NextDouble() * Math.Tau,
                .45 + random.NextDouble() * 1.25, random.Next(48));
        }
        for (int i = 0; i < 48; i++)
        {
            double t = i / 47.0;
            var color = Color.FromRgb((byte)(65 + 185 * t), (byte)(220 - 135 * t), 255);
            _colors[i] = new SolidColorBrush(color);
            _halos[i] = new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B));
            _trails[i] = new Pen(new SolidColorBrush(Color.FromArgb(80, color.R, color.G, color.B)), .8);
        }
    }

    public void Update(double[] levels)
    {
        long now = Environment.TickCount64;
        double dt = _lastTick == 0 ? .033 : Math.Clamp((now - _lastTick) / 1000.0, 0, .1);
        _lastTick = now;
        double bass = Average(levels, 0, 12), mid = Average(levels, 12, 32), treble = Average(levels, 32, 48);
        double flux = 0;
        for (int i = 0; i < 48; i++)
        {
            flux += Math.Max(0, levels[i] - _previousLevels[i]);
            _previousLevels[i] = levels[i];
        }
        flux /= 48;
        double rise = Math.Max(0, bass - _previousBass);
        _previousBass = bass;
        _baseline += (bass - _baseline) * Math.Min(1, dt * 1.5);
        _burst = Math.Max(_burst * Math.Exp(-dt * 5), Math.Clamp(flux * 12, 0, 1));
        if (bass > .20 && (bass - _baseline > .035 || rise > .025 || (flux > .035 && bass > _baseline)) && _shockAge > .22)
        {
            _pulse = 1;
            _shockAge = 0;
        }
        _bass += (bass - _bass) * Math.Min(1, dt * 20);
        _mid += (mid - _mid) * Math.Min(1, dt * 15);
        _treble += (treble - _treble) * Math.Min(1, dt * 20);
        _pulse *= Math.Exp(-dt * 5);
        _shockAge += dt;
        _time += dt * (.35 + _bass * 1.6 + _pulse * 1.0);
    }

    private static double Average(double[] levels, int start, int end)
    {
        double total = 0;
        for (int i = start; i < end; i++) total += levels[i];
        return total / (end - start);
    }

    public void Render(DrawingContext context, double w, double h, double[] levels)
    {
        using var clip = context.PushClip(new Rect(0, 0, w, h));
        context.DrawRectangle(Space, null, new Rect(0, 0, w, h));
        double scale = Math.Min(w * .38, h * .35);
        var center = new Point(w / 2, h / 2);
        double expansion = 1 + .32 * _bass + .42 * _pulse + .12 * _burst;
        if (_shockAge < .85)
        {
            double r = scale * (.25 + _shockAge * 1.9);
            context.DrawEllipse(null, Shockwave, center, r, r * .65);
        }
        foreach (var p in _particles)
        {
            double energy = levels[p.Band];
            double angle = p.Angle + _time * (.4 + .45 * (1 - p.Radius));
            double radius = p.Radius * expansion * (1 + .22 * energy * Math.Sin(_time * 5 + p.Phase) + .15 * _burst * Math.Sin(p.Phase));
            double turbulence = Math.Sin(p.Phase + _time * 3 + p.Radius * 9) * (_mid * .22 + _burst * .12);
            double x = center.X + Math.Cos(angle) * radius * scale;
            double y = center.Y + (Math.Sin(angle) * radius * .66 + p.Height + turbulence) * scale;
            var point = new Point(x, y);
            double size = p.Size * (.35 + energy * 1.5 + _pulse * .65 + _treble * 1.2 * (.5 + .5 * Math.Sin(_time * 20 + p.Phase)));
            if (energy > .18)
            {
                double trail = .025 + _mid * .15 + _burst * .12;
                var tail = new Point(center.X + Math.Cos(angle - trail) * radius * scale,
                    center.Y + (Math.Sin(angle - trail) * radius * .66 + p.Height + turbulence) * scale);
                context.DrawLine(_trails[p.Band], tail, point);
            }
            if (p.Size > 1.2 && (energy > .35 || _pulse > .35))
                context.DrawEllipse(_halos[p.Band], null, point, size * 2.8, size * 2.8);
            context.DrawEllipse(_colors[p.Band], null, point, size, size);
        }
    }
}
