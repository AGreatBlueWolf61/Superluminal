using System;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Silk.NET.OpenGL;

namespace Superluminal.Visualizations;

public sealed class TransmutationView : OpenGlControlBase
{
    private GL? _api;
    private uint _program, _vao;
    private readonly uint[] _textures = new uint[2], _buffers = new uint[2];
    private uint _width, _height;
    private int _read, _previous, _delta;
    private bool _reset = true;
    private int _resolution, _clock, _audio, _pulseUniform;
    private int _sceneUniform, _styleUniform;
    private readonly int[] _waveUniforms = new int[16];
    private readonly float[] _wave = new float[64];
    private readonly Random _random = new();
    private Vector4 _scene = new(.69f, .12f, .10f, .09f);
    private Vector4 _sceneFrom, _sceneTo;
    private Vector4 _style = new(.4f, .35f, .5f, 0);
    private Vector4 _styleFrom, _styleTo;
    private double _sceneAge, _sceneDuration;
    private int _lastMotif = 0;
    private float _pulse, _bassBaseline, _previousBass;
    private long _lastEnergy, _lastBeat;
    private float _bass, _mid, _treble;
    private double _time;
    private long _last;
    public bool HasRendered { get; private set; }
    public string? ShaderError { get; private set; }

    // Sample a recent stereo window without converting it into spectrum bars.
    public void SetWaveform(float[] left, float[] right, double gain)
    {
        int count = Math.Min(left.Length, right.Length);
        if (count == 0) return;
        int window = Math.Min(count, 512);
        int start = count - window;
        lock (_wave)
        {
            for (int i = 0; i < _wave.Length; i++)
            {
                int index = start + i * (window - 1) / (_wave.Length - 1);
                float value = .72f * left[index] + .28f * right[index];
                _wave[i] = Math.Clamp(value * (float)gain, -1f, 1f);
            }
        }
    }

    // Independent scene parameters evolve slowly; each target is chosen anew.
    private void AdvanceScene(double dt)
    {
        if (_sceneDuration == 0 || _sceneAge >= _sceneDuration)
        {
            _sceneFrom = _scene;
            _styleFrom = _style;
            int motif = (_lastMotif + 1 + _random.Next(3)) % 4;
            _lastMotif = motif;
            float[] weights = new float[4];
            float total = 0;
            for (int i = 0; i < 4; i++)
            {
                weights[i] = i == motif ? .90f + .35f * _random.NextSingle()
                                       : .07f + .12f * _random.NextSingle();
                total += weights[i];
            }
            _sceneTo = new Vector4(weights[0], weights[1], weights[2], weights[3]) / total;
            _styleTo = new Vector4(_random.NextSingle() * 2 - 1,
                _random.NextSingle() * 2 - 1, .25f + .75f * _random.NextSingle(),
                _style.W + (_random.NextSingle() - .5f) * .8f);
            _sceneAge = 0;
            _sceneDuration = 10 + _random.NextDouble() * 18;
        }
        _sceneAge += dt;
        float x = (float)Math.Clamp(_sceneAge / 3.5, 0, 1);
        x = x * x * (3 - 2 * x);
        _scene = Vector4.Lerp(_sceneFrom, _sceneTo, x);
        _style = Vector4.Lerp(_styleFrom, _styleTo, x);
    }

    public void SetEnergy(double bass, double mid, double treble)
    {
        long now = Environment.TickCount64;
        double elapsed = _lastEnergy == 0 ? .033 : Math.Clamp((now - _lastEnergy) / 1000.0, .001, .1);
        _lastEnergy = now;
        float incoming = (float)Math.Clamp(bass, 0, 1);
        float rise = incoming - _previousBass;
        _previousBass = incoming;
        _bassBaseline += (incoming - _bassBaseline) * (float)(1 - Math.Exp(-elapsed * 2));
        if (incoming > .16f && now - _lastBeat > 180 &&
            (rise > .025f || incoming - _bassBaseline > .055f))
        {
            _pulse = Math.Clamp(.45f + 4f * Math.Max(rise, incoming - _bassBaseline), .45f, 1f);
            _lastBeat = now;
        }
        _bass = Smooth(_bass, incoming, elapsed);
        _mid = Smooth(_mid, (float)Math.Clamp(mid, 0, 1), elapsed);
        _treble = Smooth(_treble, (float)Math.Clamp(treble, 0, 1), elapsed);
        if (IsVisible) RequestNextFrameRendering();
    }

    private static float Smooth(float value, float target, double dt)
        => value + (target - value) * (float)(1 - Math.Exp(-dt * (target > value ? 20 : 7)));

    protected override void OnOpenGlInit(GlInterface gl)
    {
        HasRendered = false;
        ShaderError = null;
        try
        {
            _api = GL.GetApi(gl.GetProcAddress);
            var api = _api;
            bool es = (api.GetStringS(StringName.Version) ?? "").Contains("OpenGL ES");
            string prefix = es ? "#version 300 es\nprecision highp float;\n" : "#version 130\n";
            uint vertex = 0, fragment = 0;
            try
            {
                vertex = Compile(api, ShaderType.VertexShader, prefix + VertexSource);
                fragment = Compile(api, ShaderType.FragmentShader, prefix + FragmentSource);
                _program = api.CreateProgram();
                api.AttachShader(_program, vertex);
                api.AttachShader(_program, fragment);
                api.LinkProgram(_program);
                api.GetProgram(_program, ProgramPropertyARB.LinkStatus, out int linked);
                if (linked == 0) throw new InvalidOperationException(api.GetProgramInfoLog(_program));
            }
            finally
            {
                if (vertex != 0) api.DeleteShader(vertex);
                if (fragment != 0) api.DeleteShader(fragment);
            }
            _vao = api.GenVertexArray();
            _resolution = api.GetUniformLocation(_program, "uResolution");
            _clock = api.GetUniformLocation(_program, "uTime");
            _audio = api.GetUniformLocation(_program, "uAudio");
            _previous = api.GetUniformLocation(_program, "uPrevious");
            _delta = api.GetUniformLocation(_program, "uDelta");
            _pulseUniform = api.GetUniformLocation(_program, "uPulse");
            _sceneUniform = api.GetUniformLocation(_program, "uScene");
            _styleUniform = api.GetUniformLocation(_program, "uStyle");
            for (int i = 0; i < _waveUniforms.Length; i++)
                _waveUniforms[i] = api.GetUniformLocation(_program, $"uWave[{i}]");
        }
        catch (Exception ex)
        {
            ShaderError = ex.Message;
            Release();
        }
    }

    private static uint Compile(GL api, ShaderType type, string source)
    {
        uint shader = api.CreateShader(type);
        api.ShaderSource(shader, source);
        api.CompileShader(shader);
        api.GetShader(shader, ShaderParameterName.CompileStatus, out int compiled);
        if (compiled != 0) return shader;
        string error = api.GetShaderInfoLog(shader);
        api.DeleteShader(shader);
        throw new InvalidOperationException(error);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        var api = _api;
        if (api == null || _program == 0) return;
        try
        {
            double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            uint w = (uint)Math.Max(1, Math.Ceiling(Bounds.Width * scaling));
            uint h = (uint)Math.Max(1, Math.Ceiling(Bounds.Height * scaling));
            long now = Environment.TickCount64;
            double dt = _last == 0 ? 0 : Math.Clamp((now - _last) / 1000.0, 0, .1);
            _last = now;
            AdvanceScene(dt);
            _pulse *= (float)Math.Exp(-dt * 4.5);
            _time = (_time + dt * (.55 + .40 * _bass + .22 * _pulse)) % 4096;
            double scale = Math.Min(1.0, 1600.0 / Math.Max(w, h));
            uint tw = (uint)Math.Max(1, Math.Round(w * scale));
            uint th = (uint)Math.Max(1, Math.Round(h * scale));
            EnsureBuffers(api, tw, th);
            int write = 1 - _read;
            api.BindFramebuffer(FramebufferTarget.Framebuffer, _buffers[write]);
            api.Viewport(0, 0, tw, th);
            api.Disable(EnableCap.DepthTest);
            api.Disable(EnableCap.CullFace);
            api.Disable(EnableCap.Blend);
            api.Disable(EnableCap.ScissorTest);
            api.UseProgram(_program);
            api.Uniform2(_resolution, (float)tw, (float)th);
            api.Uniform1(_delta, (float)Math.Clamp(dt, 0.001, .05));
            api.ActiveTexture(TextureUnit.Texture0);
            api.BindTexture(TextureTarget.Texture2D, _textures[_read]);
            api.Uniform1(_previous, 0);
            api.Uniform1(_clock, (float)_time);
            api.Uniform3(_audio, _bass, _mid, _treble);
            api.Uniform1(_pulseUniform, _pulse);
            api.Uniform4(_sceneUniform, _scene.X, _scene.Y, _scene.Z, _scene.W);
            api.Uniform4(_styleUniform, _style.X, _style.Y, _style.Z, _style.W);
            lock (_wave)
            {
                for (int i = 0; i < _waveUniforms.Length; i++)
                    api.Uniform4(_waveUniforms[i], _wave[i * 4], _wave[i * 4 + 1],
                        _wave[i * 4 + 2], _wave[i * 4 + 3]);
            }
            api.BindVertexArray(_vao);
            api.DrawArrays(PrimitiveType.Triangles, 0, 3);
            api.BindVertexArray(0);
            api.UseProgram(0);
            api.BindTexture(TextureTarget.Texture2D, 0);
            api.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _buffers[write]);
            api.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)fb);
            api.BlitFramebuffer(0, 0, (int)tw, (int)th, 0, 0, (int)w, (int)h,
                ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            _read = write;
            HasRendered = true;
            if (IsVisible) RequestNextFrameRendering();
        }
        catch (Exception ex)
        {
            ShaderError = ex.Message;
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        Release();
        HasRendered = false;
        _last = 0;
    }

    private void Release()
    {
        if (_api == null) return;
        ReleaseBuffers(_api);
        if (_vao != 0) _api.DeleteVertexArray(_vao);
        if (_program != 0) _api.DeleteProgram(_program);
        _vao = _program = 0;
        _api.Dispose();
        _api = null;
    }

    private void ReleaseBuffers(GL api)
    {
        for (int i = 0; i < 2; i++)
        {
            if (_buffers[i] != 0) api.DeleteFramebuffer(_buffers[i]);
            if (_textures[i] != 0) api.DeleteTexture(_textures[i]);
            _buffers[i] = _textures[i] = 0;
        }
        _width = _height = 0;
        _read = 0;
        _reset = true;
    }

    private unsafe void EnsureBuffers(GL api, uint w, uint h)
    {
        if (!_reset && _width == w && _height == h) return;
        ReleaseBuffers(api);
        for (int i = 0; i < 2; i++)
        {
            _textures[i] = api.GenTexture();
            api.BindTexture(TextureTarget.Texture2D, _textures[i]);
            api.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, w, h, 0,
                PixelFormat.Rgba, PixelType.UnsignedByte, (void*)null);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            _buffers[i] = api.GenFramebuffer();
            api.BindFramebuffer(FramebufferTarget.Framebuffer, _buffers[i]);
            api.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, _textures[i], 0);
            if (api.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                throw new InvalidOperationException("Feedback framebuffer incomplete");
            api.Disable(EnableCap.ScissorTest);
            api.ClearColor(0, 0, 0, 1);
            api.Clear(ClearBufferMask.ColorBufferBit);
        }
        api.BindTexture(TextureTarget.Texture2D, 0);
        _width = w;
        _height = h;
        _reset = false;
    }

    private const string VertexSource = """
        void main() {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    private const string FragmentSource = """
        uniform vec2 uResolution;
        uniform float uTime, uDelta, uPulse;
        uniform vec3 uAudio;
        uniform vec4 uScene, uStyle;
        uniform vec4 uWave[16];
        uniform sampler2D uPrevious;
        out vec4 fragColor;

        const float TAU = 6.2831853;
        vec2 rotate(vec2 p, float a) {
            float c = cos(a), s = sin(a);
            return mat2(c, -s, s, c) * p;
        }
        vec3 palette(float h) {
            vec3 c = .5 + .5 * cos(TAU * (h + vec3(0., .33, .67)));
            return pow(c, vec3(2.15));
        }
        float waveform(float x) {
            float index = clamp(x, 0., 1.) * 63.;
            int i = int(index), j = min(i + 1, 63);
            return mix(uWave[i / 4][i % 4], uWave[j / 4][j % 4], fract(index));
        }
        // Signed distance to regular polygons; roundness varies continuously.
        float polygon(vec2 p, float sides, float radius) {
            float a = atan(p.y, p.x);
            float sector = TAU / sides;
            return length(p) * cos(floor(.5 + a / sector) * sector - a) - radius;
        }
        float filled(float d, float aa) {
            return 1. - smoothstep(-aa, aa, d);
        }
        float stroke(float d, float w) {
            return 1. - smoothstep(w * .3, w, abs(d));
        }
        float hash(vec2 p) {
            return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
        }

        void main() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float aspect = uResolution.x / uResolution.y;
            vec2 p = (uv - .5) * vec2(aspect, 1.);
            float t = uTime, dt = uDelta * 60.;
            float bass = uAudio.x, mid = uAudio.y, high = uAudio.z, beat = uPulse;
            float energy = clamp(bass * .56 + mid * .30 + high * .14, 0., 1.);
            float aa = 1.5 / uResolution.y;
            float hue = t * .027 + uStyle.w;
            vec2 center = vec2(.16 * sin(t * .17), .11 * cos(t * .13));
            vec2 local = p - center;
            float r = length(local);
            float angle = atan(local.y, local.x);
            vec4 weights = uScene;
            weights /= max(dot(weights, vec4(1.)), .001);

            // Coherent canvas transform. Mostly zoom, rotation and affine shear,
            // with only a small amount of localized distortion.
            vec2 q = rotate(local, dt * (.006 * uStyle.x + .005 * beat));
            q *= exp(-dt * (.005 * uStyle.y + .009 * bass + .021 * beat));
            q.x += q.y * dt * .006 * uStyle.x;
            q.y += dt * .0015 * mid * sin(q.x * 5. + t * .32);
            q += center + dt * .0015 * vec2(cos(t * .23), sin(t * .19));
            vec2 prevUv = q / vec2(aspect, 1.) + .5;
            vec2 texel = 1. / uResolution;
            vec3 history = texture(uPrevious, prevUv).rgb;
            vec3 blur = .25 * (texture(uPrevious, prevUv + vec2(texel.x, 0.)).rgb
                            + texture(uPrevious, prevUv - vec2(texel.x, 0.)).rgb
                            + texture(uPrevious, prevUv + vec2(0., texel.y)).rgb
                            + texture(uPrevious, prevUv - vec2(0., texel.y)).rgb);
            float edge = smoothstep(-.015, .015, min(min(prevUv.x, prevUv.y),
                         min(1. - prevUv.x, 1. - prevUv.y)));
            // A weaker second, counter-rotating feedback path creates nested echoes.
            vec2 echo = rotate(local, -.025 * uStyle.x - .018 * beat) * (.984 - .018 * bass);
            vec2 echoUv = (echo + center) / vec2(aspect, 1.) + .5;
            vec3 reflection = texture(uPrevious, echoUv).rgb;
            history = mix(history, blur, min(.13, dt * .048));
            history = mix(history, reflection, min(.045, dt * (.008 + .014 * mid)));
            history = max(vec3(0.), history * pow(.951, dt) - .008 * dt) * edge;

            vec3 ink = vec3(0.);
            // A: layered folded geometry. Each iteration creates new facets at a
            // smaller spatial scale, all sharing the same evolving coordinate field.
            vec2 f = rotate(local, t * .08 + uStyle.x * .4);
            vec3 foldedInk = vec3(0.);
            float scale = 1.;
            for (int i = 0; i < 5; i++) {
                float k = float(i);
                f = abs(f);
                if (f.x < f.y) f = f.yx;
                f = rotate(f, .54 + .12 * sin(t * .21 + k * 1.3));
                f = f * 1.67 - vec2(.47 + .05 * sin(t * .23 + k), .20);
                scale *= 1.67;
                float shape = abs(f.x) + .76 * abs(f.y) - (.29 + .08 * bass + .035 * beat);
                float facets = filled(shape, aa * scale);
                float sharp = stroke(shape, .017 + aa * scale);
                float inside = stroke(abs(f.x - f.y) - .10, .014) * facets;
                float shade = .34 + .65 * clamp(.5 + f.x * 1.4, 0., 1.);
                vec3 col = palette(hue + k * .17 + f.y * .28);
                foldedInk += col * (facets * shade * .035 + sharp * .091 + inside * .062)
                           / (1. + k * .21);
            }
            ink += weights.x * foldedInk;

            // B: irregular stained-glass cells with internal triangular facets.
            vec2 tile = rotate(local, t * .055 + .37 * uStyle.x) * (5.5 + 2.5 * uStyle.z);
            tile += vec2(t * .12, -t * .09);
            vec2 grid = floor(tile), pos = fract(tile);
            float first = 10., second = 10., key = 0.;
            vec2 nearest = vec2(0.);
            for (int j = -1; j <= 1; j++) {
                for (int i = -1; i <= 1; i++) {
                    vec2 offset = vec2(float(i), float(j));
                    vec2 id = grid + offset;
                    float h = hash(id);
                    vec2 seed = offset + .5 + .31 * vec2(
                        cos(h * TAU + t * .29), sin(h * TAU - t * .21));
                    vec2 v = seed - pos;
                    float d = dot(v, v);
                    if (d < first) {
                        second = first; first = d; key = h; nearest = v;
                    } else if (d < second) { second = d; }
                }
            }
            float border = sqrt(max(second, 0.)) - sqrt(max(first, 0.));
            float cell = smoothstep(.035, .10, border);
            float lead = 1. - smoothstep(.012, .045, border);
            float theta = atan(nearest.y, nearest.x);
            float face = .33 + .67 * abs(cos(floor(theta * 6. / TAU) * TAU / 6. + key));
            float jewel = polygon(rotate(nearest, key * TAU), 3. + floor(key * 4.), .17 + bass * .065);
            float etch = stroke(jewel, .022 + high * .018);
            float gate = smoothstep(.10, .35, key);
            vec3 glass = palette(hue + key * .68);
            ink += weights.y * (glass * cell * face * gate * .073
                + palette(hue + key * .68 + .33) * lead * .080
                + glass * etch * .15 + glass * filled(jewel, .025) * .035);

            // C: deep, faceted corridors with aligned ribs and alternating panels.
            vec2 z = rotate(local, t * .075);
            float zangle = atan(z.y, z.x);
            float zrad = max(mix(polygon(z, 6., 0.), polygon(rotate(z, .35), 4., 0.),
                                 .35 + .25 * uStyle.z), .018);
            float depth = log(zrad) * 6.5 - t * (.73 + .30 * uStyle.y);
            float ringId = floor(depth);
            float band = fract(depth);
            float sectors = (zangle + 3.14159265) * 12. / TAU;
            float sector = floor(sectors);
            float angular = fract(sectors);
            float panel = smoothstep(.08, .2, band) * (1. - smoothstep(.76, .9, band));
            float rib = stroke(band - .12, .048) + .5 * stroke(band - .82, .035);
            float spine = stroke(angular - .5, .04);
            float diagonal = stroke(angular - band, .05);
            float segment = mod(ringId + sector, 2.);
            vec3 tunnelCol = palette(hue + ringId * .092 + sector * .11);
            float tunnelMask = smoothstep(.032, .085, zrad);
            ink += weights.z * tunnelMask * (tunnelCol * (panel * (.025 + segment * .058)
                    + rib * .072 + spine * .038)
                    + palette(hue + ringId * .12 + .38) * diagonal * panel * .07);

            // D: dense crystalline mandala, with nested radial facets rather than wavy petals.
            vec3 crystalInk = vec3(0.);
            for (int i = 0; i < 4; i++) {
                float k = float(i);
                float segmentAngle = TAU / (7. + 3. * k);
                float alpha = angle + t * (.10 - k * .055) + k * .53;
                float folded = mod(alpha + segmentAngle * .5, segmentAngle) - segmentAngle * .5;
                vec2 v = vec2(r * cos(folded), r * sin(folded));
                float sound = waveform(clamp(r * 1.8 + k * .06, 0., 1.));
                float radius = (.12 + k * .125) * (1. + .11 * beat);
                vec2 facet = rotate(v - vec2(radius, 0.), k * .34 + t * .055);
                float petal = polygon(facet, 3. + mod(k, 3.), .066 + .009 * k + .013 * mid + .007 * sound);
                float inner = polygon(rotate(facet, .65), 4., .034 + .004 * k);
                float core = filled(inner, aa);
                float ring = stroke(polygon(rotate(local, t * .045 + k * .4), 8., radius), aa * 2.8);
                vec3 col = palette(hue + floor(alpha / segmentAngle) * .075 + k * .19);
                crystalInk += col * (filled(petal, aa) * .058 + stroke(petal, aa * 2.3) * .105
                    + ring * .036) + palette(hue + k * .2 + .36) * core * .10;
            }
            ink += weights.w * crystalInk;

            // Independent, fine-scale angular tracery links the major features.
            // It is most visible with percussion and treble, not a permanent grid.
            vec2 mesh = rotate(local, -.27 + t * .033) * (11. + 4. * uStyle.z);
            vec2 m = fract(mesh) - .5;
            float fine = stroke(m.x + m.y, .027 + .016 * high)
                         * smoothstep(.20, .58, hash(floor(mesh)));
            float cross = stroke(abs(m.x) + abs(m.y) - .29, .025);
            float aperture = smoothstep(.08, .25, r) * (1. - smoothstep(.65, 1.25, r));
            ink += palette(hue + .46 + r * .7) * (fine * .024 + cross * .018)
                   * aperture * (.22 + high * 1.5 + beat * .55);

            // A faint, large-scale color wash gives the field atmosphere
            // without overwhelming the geometry or the dark negative space.
            float wash = .5 + .5 * dot(normalize(vec2(.7, .3)), p / max(aspect, 1.));
            ink += palette(hue + .21 + wash * .45) * .004 * (.25 + mid);
            // Beat-driven angular ripple; deliberately restrained and never a constant waveform.
            float shock = polygon(local, 8., .10 + (1. - beat) * .42);
            ink += palette(hue + .50) * stroke(shock, aa * 2.5) * beat * .035;

            ink *= .48 + energy * 1.55 + beat * .75;
            float coreLight = smoothstep(.12, .30, max(ink.r, max(ink.g, ink.b)));
            ink += vec3(coreLight * (.012 + high * .025));
            vec3 result = history + (1. - history * .88) * ink * dt;
            fragColor = vec4(clamp(result, 0., 1.), 1.);
        }
        """;
}
