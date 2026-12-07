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
    private Vector4 _scene = new(.65f, .12f, .15f, .08f);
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
                weights[i] = i == motif ? .7f + .4f * _random.NextSingle()
                                       : .02f + .25f * _random.NextSingle();
                total += weights[i];
            }
            _sceneTo = new Vector4(weights[0], weights[1], weights[2], weights[3]) / total;
            _styleTo = new Vector4(_random.NextSingle() * 2 - 1,
                _random.NextSingle() * 2 - 1, .25f + .75f * _random.NextSingle(),
                _style.W + (_random.NextSingle() - .5f) * .8f);
            _sceneAge = 0;
            _sceneDuration = 13 + _random.NextDouble() * 23;
        }
        _sceneAge += dt;
        float x = (float)Math.Clamp(_sceneAge / 5.0, 0, 1);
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
        uniform float uTime;
        uniform float uDelta;
        uniform float uPulse;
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
            vec3 c = 0.5 + 0.5 * cos(TAU * (h + vec3(0.0, 0.32, 0.67)));
            return pow(c, vec3(1.65));
        }

        float ribbon(float x, float width) {
            float d = abs(x);
            return exp(-d / width) + 0.13 * exp(-d / (width * 4.5));
        }

        // A slowly drifting, localized vortex velocity rather than a global spin.
        vec2 vortex(vec2 p, vec2 center, float strength) {
            vec2 d = p - center;
            return vec2(-d.y, d.x) * strength / (0.09 + dot(d, d));
        }

        float waveform(float x) {
            float index = clamp(x, 0.0, 1.0) * 63.0;
            int i = int(index), j = min(i + 1, 63);
            return mix(uWave[i / 4][i % 4], uWave[j / 4][j % 4], fract(index));
        }

        void main() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float aspect = uResolution.x / uResolution.y;
            vec2 p = (uv - 0.5) * vec2(aspect, 1.0);
            float t = uTime;
            float bass = uAudio.x, mid = uAudio.y, high = uAudio.z;
            float dt = uDelta * 60.0;
            float beat = uPulse;
            vec2 centerDrift = vec2(sin(t * .17), cos(t * .13)) * (.08 + .14 * uStyle.z);
            vec2 local = p - centerDrift;
            float r = length(local);
            float a = atan(local.y, local.x);
            vec4 weights = uScene;
            float energy = clamp(bass * .56 + mid * .30 + high * .14, 0.0, 1.0);

            vec2 velocity = vec2(0.0);
            for (int i = 0; i < 3; ++i) {
                float k = float(i);
                vec2 center = vec2(0.34 * sin(t * 0.19 + k * 2.1),
                                   0.26 * cos(t * 0.23 + k * 2.3));
                velocity += vortex(p, center, 0.0043 * sin(t * 0.21 + k * 2.4 + uStyle.x * 2.0));
            }
            vec2 q = p + velocity * dt * (0.45 + 1.8 * bass + 1.9 * mid + beat);
            q -= centerDrift;
            q = rotate(q, dt * (0.007 * uStyle.x + 0.016 * sin(r * 8.0 - t * 0.7)
                      + beat * 0.019 * uStyle.x));
            q *= exp(-dt * (0.005 * uStyle.y + 0.007 * bass + 0.018 * beat));
            q += centerDrift;
            q += dt * (0.0008 + 0.0055 * mid) * uStyle.z *
                vec2(sin(q.y * 12.0 + t * 0.73 + sin(q.x * 5.0)),
                     cos(q.x * 10.0 - t * 0.51 + cos(q.y * 7.0)));
            vec2 sampleUv = q / vec2(aspect, 1.0) + 0.5;

            // Sample the preceding frame with subtle chromatic separation.
            vec2 offset = vec2(cos(t * 0.6), sin(t * 0.6)) * (0.0004 + high * 0.0012);
            vec3 history = vec3(texture(uPrevious, clamp(sampleUv + offset, 0.0, 1.0)).r,
                                texture(uPrevious, clamp(sampleUv, 0.0, 1.0)).g,
                                texture(uPrevious, clamp(sampleUv - offset, 0.0, 1.0)).b);
            // Diffuse bright history over neighboring pixels while retaining sharp new ink.
            vec2 texel = vec2(1.0) / uResolution;
            vec3 halo = .25 * (texture(uPrevious, sampleUv + vec2(2.5 * texel.x, 0)).rgb
                            + texture(uPrevious, sampleUv - vec2(2.5 * texel.x, 0)).rgb
                            + texture(uPrevious, sampleUv + vec2(0, 2.5 * texel.y)).rgb
                            + texture(uPrevious, sampleUv - vec2(0, 2.5 * texel.y)).rgb);
            float edge = smoothstep(-0.025, 0.008, min(min(sampleUv.x, sampleUv.y),
                         min(1.0 - sampleUv.x, 1.0 - sampleUv.y)));
            history = mix(history, halo, min(.23, dt * (.065 + .07 * beat)));
            history = max(vec3(0.0), mix(history, history.gbr, min(0.04, dt * 0.003))
                       * pow(0.982 - 0.007 * beat, dt) - 0.0045 * dt) * edge;

            vec3 ink = vec3(0.0);
            float hue = t * 0.029 + uStyle.w;
            float width = 0.021 + 0.024 * bass + 0.012 * beat;

            // Motif 1: folded silk ribbons flowing from wandering sources.
            for (int i = 0; i < 4; ++i) {
                float k = float(i);
                vec2 v = rotate(p, k * 1.57 + t * 0.09);
                v -= vec2(0.21 * sin(t * 0.27 + k), 0.16 * cos(t * 0.31 + k));
                float field = sin(v.x * (7.0 + 2.0 * sin(t * 0.14)) + sin(v.y * 8.0 + t))
                            + cos(v.y * (7.0 + mid * 3.0) - sin(v.x * 6.0 - t * 0.8));
                float envelope = exp(-dot(v, v) * 2.0);
                ink += palette(hue + k * 0.19 + length(v) * 0.4)
                     * ribbon(field, width) * envelope * weights.x * 0.13;
            }

            // Motif 2: an asymmetrical, breathing lace of nested loops.
            float lobes = sin(a * 5.0 + t * 0.47) * 0.055
                        + sin(a * 3.0 - t * 0.31) * 0.045;
            float loopPhase = (r - lobes - 0.035 * beat) * 37.0 - t * 1.6;
            float lace = ribbon(sin(loopPhase + 0.62 * sin(a * 7.0 + t)), width);
            float web = ribbon(sin(a * 6.0 + r * 12.0 - t * 0.7), width);
            float ringEnvelope = exp(-abs(r - 0.29) * 4.2);
            ink += palette(hue + r * 0.8 + 0.17 * sin(a * 3.0))
                 * (lace * 0.095 + web * lace * 0.15) * ringEnvelope * weights.y;

            // Motif 3: braided streams crossing a drifting field.
            vec2 s = p + 0.12 * vec2(sin(p.y * 6.0 + t * 0.6),
                                    cos(p.x * 5.0 - t * 0.5));
            for (int i = 0; i < 3; ++i) {
                float k = float(i);
                s = rotate(s, 0.34 + 0.24 * sin(t * 0.19 + k));
                float strand = s.y - 0.20 * sin(s.x * (5.0 + k) + t * 0.9 + k * 2.1)
                                  - 0.08 * sin(s.x * 13.0 - t * 0.65);
                ink += palette(hue + k * 0.23 + s.x * 0.21)
                     * ribbon(strand * 5.0, width) * weights.z * 0.16;
            }

            // A fourth scene injects actual audio into a distorted moving electrical ribbon.
            vec2 w = rotate(local, t * .14 + uStyle.x * 1.8);
            w.y += .11 * sin(w.x * 5.0 + t * .4);
            float x = w.x / max(aspect, 1.0) + .5;
            float signal = waveform(x);
            float envelope = smoothstep(0.0, .07, x) * (1.0 - smoothstep(.93, 1.0, x));
            float waveLine = w.y - signal * (.10 + .13 * bass);
            float filament = ribbon(waveLine * 6.0, width);
            float ghost = ribbon((waveLine + .055 * sin(w.x * 13.0 - t)) * 7.0, width);
            ink += palette(hue + x * .42 + signal * .14) * envelope
                   * (filament * .24 + ghost * .065) * (.08 + weights.w)
                   * (.15 + .85 * energy);

            // A broad moving plasma contour, not a separate layer of particles.
            vec2 z = local + velocity * 14.0;
            float plasma = sin(z.x * 5.0 + sin(z.y * 6.0 - t * .41))
                         + cos(z.y * 5.0 + sin(z.x * 7.0 + t * .36));
            float fold = ribbon(plasma, .16 + mid * .10);
            ink += palette(hue + plasma * .18 + r * .3) * fold
                   * (.015 + .06 * weights.x + .025 * weights.w) * (.4 + energy);

            float spark = pow(max(0.0, sin(a * 17.0 + r * 33.0 - t * 4.0)
                                    * cos(r * 27.0 + t * 2.2)), 18.0);
            ink += palette(hue + r + 0.4) * spark * (0.003 + high * 0.018);
            float pulseRing = exp(-abs(r - (0.16 + (1.0 - beat) * 0.3)) * 115.0);
            ink += palette(hue + 0.25) * pulseRing * beat * 0.085;

            // Soft additive injection keeps accumulated trails from turning flat white.
            // Fresh cores stay vivid; quiet sections fade rather than filling with gray.
            ink *= (.43 + energy * 2.0 + beat * 1.1);
            float core = smoothstep(.10, .29, max(max(ink.r, ink.g), ink.b));
            ink += vec3(core * (.04 + .10 * high + .07 * beat));
            vec3 result = history + (1.0 - history * 0.82) * ink * dt;
            fragColor = vec4(clamp(result, 0.0, 1.0), 1.0);
        }
        """;
}
