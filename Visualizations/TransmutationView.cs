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
        vec3 wheel(float h) {
            return .5 + .5 * cos(TAU * (h + vec3(0., .3333, .6667)));
        }
        float wave(float x) {
            float index = clamp(x, 0., 1.) * 63.;
            int i = int(index), j = min(i + 1, 63);
            return mix(uWave[i / 4][i % 4], uWave[j / 4][j % 4], fract(index));
        }

        // Smooth sweeping orbits with different phases, radii and turning points.
        vec2 trajectory(float t, float k, float aspect, float style) {
            float a = t * (.85 + .13 * k) + k * 2.17;
            return vec2(aspect * (.34 * sin(a) + .08 * sin(t * .37 + k * 3.1)),
                        .36 * cos(a * .78 + k * .91) + .07 * sin(a * 1.9 + style));
        }

        // Shaded discs and rounded polygonal medallions, with crisp contrasting rims.
        vec3 stamp(vec3 paper, vec2 p, vec2 center, float radius, float roundness,
                   float turn, vec3 color, float opacity, float aa) {
            vec2 delta = p - center;
            if (max(abs(delta.x), abs(delta.y)) > radius * 1.25 + aa) return paper;
            vec2 v = rotate(delta / radius, turn);
            float circular = length(v);
            float hexagonal = max(abs(v.x) * .866025 + abs(v.y) * .5, abs(v.y));
            float d = mix(circular, hexagonal, roundness);
            float coverage = (1. - smoothstep(1. - aa / radius, 1. + aa / radius, d)) * opacity;
            float inner = 1. - smoothstep(.86, .94, d);
            float shade = clamp(1.03 - circular * .34 + v.y * .14 - v.x * .12, .4, 1.);
            vec3 interior = color * shade + vec3(.035);
            vec3 rim = mix(color * .23, vec3(.16, .055, .10), .45);
            return mix(paper, mix(rim, interior, inner), coverage);
        }

        void main() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float aspect = uResolution.x / uResolution.y;
            vec2 p = (uv - .5) * vec2(aspect, 1.);
            float t = uTime, dt = uDelta * 60.;
            float bass = uAudio.x, mid = uAudio.y, high = uAudio.z, beat = uPulse;
            float energy = clamp(bass * .55 + mid * .32 + high * .13, 0., 1.);
            float aa = 1.05 / uResolution.y;
            float hue = t * .021 + uStyle.w * .48;

            // A gently changing matte color field, not a black neon stage.
            float gradient = clamp(.5 + .47 * uv.y + .12 * sin(t * .18 + uv.x * 2.2), 0., 1.);
            vec3 bgA = mix(vec3(.115, .115, .155), wheel(hue + .26), .20);
            vec3 bgB = mix(vec3(.12, .10, .17), wheel(hue + .53), .28);
            vec3 background = mix(bgA, bgB, gradient);
            float broad = .025 * sin(uv.x * 3.2 - uv.y * 3.7 + t * .21);
            background += vec3(broad);
            vec2 drift = vec2(cos(t * .23), sin(t * .19)) * (.0007 + .0013 * bass);
            vec2 oldUv = (uv - .5) * (1. - dt * (.001 + .003 * beat)) + .5 + drift * dt;
            vec3 old = texture(uPrevious, oldUv).rgb;
            // Old imagery gently bleaches into the field instead of accumulating white glow.
            vec3 color = mix(background, old, pow(.89, dt));

            // Several offset copies of real audio traces emanate from slowly turning axes.
            // They remain translucent and mostly straight, with fine audio-driven deviations.
            for (int group = 0; group < 2; group++) {
                float g = float(group);
                float axis = t * (.15 + g * .027) + .72 + g * 1.81;
                vec2 anchor = vec2(.16 * sin(t * .32 + g * 2.2),
                                   .12 * cos(t * .27 + g * 1.7));
                vec2 v = rotate(p - anchor, axis);
                float lengthX = max(.55, aspect * (.56 + .12 * uScene.z));
                float x = v.x / lengthX + .5;
                float cap = smoothstep(0., .018, x) * (1. - smoothstep(.982, 1., x));
                for (int j = 0; j < 7; j++) {
                    float k = float(j);
                    float spread = (.020 + .027 * mid + .014 * beat) * (x - .15);
                    float signal = wave(x) * (.007 + .025 * energy);
                    float path = v.y - (k - 3.) * spread - signal * (1. + k * .085);
                    float line = 1. - smoothstep(aa * .55, aa * (1.7 + high), abs(path));
                    vec3 trace = mix(wheel(hue + .58 + g * .22 + k * .024), vec3(.8), .13);
                    float opacity = cap * line * (.19 + energy * .37) * (1. - k * .045);
                    color = mix(color, trace, opacity);
                }
            }

            // Discrete motion echoes, oldest first. The newest body is solid and
            // outlined; older stamps gradually shrink and fade along the orbit.
            // Keeping the echoes geometric is intentional: no bloom or smearing.
            for (int i = 0; i < 2; i++) {
                float k = float(i);
                vec3 pigment = mix(wheel(hue + .08 + k * .247), vec3(.72), .095);
                float radius = (.027 + .007 * k) * (1. + .18 * bass + .12 * beat);
                float rounded = clamp(.07 + .50 * uScene.y + .20 * uScene.w * k, 0., .78);
                // Let the traces take center stage in some scenes. The accent
                // bodies fade in and out smoothly rather than dominating every frame.
                float prominence = .24 + .66 * (i == 0 ? uScene.x + uScene.y : uScene.z + uScene.w);
                for (int j = 9; j >= 0; j--) {
                    float age = float(j) / 9.;
                    float stepTime = (.095 + .045 * mid) * float(j);
                    vec2 c = trajectory(t - stepTime, k, aspect, uStyle.x);
                    float size = radius * (1. - .46 * age);
                    float opacity = prominence * mix(.035, .87, pow(1. - age, 1.55));
                    color = stamp(color, p, c, size, rounded,
                                  (t - stepTime) * .24 + k, pigment, opacity, aa);
                }
            }
            fragColor = vec4(clamp(color, 0., 1.), 1.);
        }
        """;
}
