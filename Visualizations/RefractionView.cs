using System;
using System.Numerics;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Silk.NET.OpenGL;

namespace Superluminal.Visualizations;

public sealed class RefractionView : OpenGlControlBase
{
    private GL? _api;
    private uint _program, _vao;
    private readonly uint[] _textures = new uint[2], _buffers = new uint[2];
    private uint _width, _height;
    private int _read, _previous, _delta;
    private bool _reset = true;
    private int _resolution, _clock, _audio, _pulseUniform;
    private int _sceneUniform, _styleUniform, _stereoUniform;
    private const int SampleCount = 1024;
    private readonly byte[] _wave = new byte[SampleCount * 4];
    private uint _stereoTexture;

    public RefractionView() => Array.Fill(_wave, (byte)128);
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

    // Keep both channels at their native sample spacing, independently quantized
    // for a compact stereo audio texture. No cross-channel averaging.
    public void SetWaveform(float[] left, float[] right, double gain)
    {
        int count = Math.Min(left.Length, right.Length);
        int window = Math.Min(count, SampleCount);
        int start = count - window;
        int pad = SampleCount - window;
        lock (_wave)
        {
            for (int i = 0; i < SampleCount; i++)
            {
                float l = i < pad ? 0 : left[start + i - pad];
                float r = i < pad ? 0 : right[start + i - pad];
                _wave[i * 4] = Encode(l, gain);
                _wave[i * 4 + 1] = Encode(r, gain);
                _wave[i * 4 + 2] = 0;
                _wave[i * 4 + 3] = 255;
            }
        }
    }

    private static byte Encode(float value, double gain)
    {
        if (!float.IsFinite(value)) value = 0;
        return (byte)Math.Round(128 + 127 * Math.Clamp(value * gain, -1, 1));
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
            _stereoUniform = api.GetUniformLocation(_program, "uStereo");
            _stereoTexture = api.GenTexture();
            api.ActiveTexture(TextureUnit.Texture1);
            api.BindTexture(TextureTarget.Texture2D, _stereoTexture);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            api.BindTexture(TextureTarget.Texture2D, 0);
            api.ActiveTexture(TextureUnit.Texture0);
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
            double scale = Math.Min(1.0, 800.0 / Math.Max(w, h));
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
            UploadStereo(api);
            api.Uniform1(_stereoUniform, 1);
            api.BindVertexArray(_vao);
            api.DrawArrays(PrimitiveType.Triangles, 0, 3);
            api.BindVertexArray(0);
            api.UseProgram(0);
            api.ActiveTexture(TextureUnit.Texture1);
            api.BindTexture(TextureTarget.Texture2D, 0);
            api.ActiveTexture(TextureUnit.Texture0);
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

    private unsafe void UploadStereo(GL api)
    {
        api.ActiveTexture(TextureUnit.Texture1);
        api.BindTexture(TextureTarget.Texture2D, _stereoTexture);
        lock (_wave)
        {
            fixed (byte* pixels = _wave)
                api.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8,
                    SampleCount, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        }
        api.ActiveTexture(TextureUnit.Texture0);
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
        if (_stereoTexture != 0) _api.DeleteTexture(_stereoTexture);
        _stereoTexture = 0;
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
        uniform sampler2D uPrevious, uStereo;
        out vec4 fragColor;

        const float TAU = 6.2831853;

        vec2 rotate(vec2 p, float a) {
            float c = cos(a), s = sin(a);
            return mat2(c, -s, s, c) * p;
        }
        vec3 wheel(float h) {
            return .5 + .5 * cos(TAU * (h + vec3(0., .3333, .6667)));
        }
        vec2 stereo(float x) {
            vec2 v = texture(uStereo, vec2(clamp(x, 0., 1.), .5)).rg;
            return (v * 255. - 128.) / 127.;
        }
        vec2 smoothStereo(float x) {
            float stepX = 2. / 1024.;
            return .50 * stereo(x) + .25 * (stereo(x - stepX) + stereo(x + stepX));
        }

        void main() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float aspect = uResolution.x / uResolution.y;
            vec2 p = (uv - .5) * vec2(aspect, 1.);
            float t = uTime, dt = uDelta * 60.;
            float bass = uAudio.x, mid = uAudio.y, high = uAudio.z, beat = uPulse;
            float energy = clamp(bass * .50 + mid * .33 + high * .17, 0., 1.);
            float aa = 1.25 / uResolution.y;
            float hue = t * .018 + uStyle.w * .52;

            // A matte, two-tone field. Refraction's palette and geometry are original.
            vec3 bg = mix(vec3(.045, .065, .105), wheel(hue + .42), .19);
            bg += wheel(hue + .70) * (.07 + .06 * sin(uv.x * 2.5 + uv.y * 2. + t * .14));
            vec2 pivot = vec2(.12 * sin(t * .19), .10 * cos(t * .17));
            vec2 q = rotate(p - pivot, dt * (.0035 * uStyle.x + .002 * beat));
            q *= exp(-dt * (.001 + .005 * bass + .009 * beat));
            q.x += q.y * .002 * dt * uStyle.y;
            vec2 prevUv = (q + pivot) / vec2(aspect, 1.) + .5;
            float edge = smoothstep(-.025, .015, min(min(prevUv.x, prevUv.y),
                        min(1. - prevUv.x, 1. - prevUv.y)));
            vec3 color = mix(bg, texture(uPrevious, prevUv).rgb,
                             pow(.943, dt) * edge);

            // Three independent stereo strands fan through distinct rotating planes.
            // Layout, scale and spacing continuously evolve rather than cycling fixed art.
            for (int group = 0; group < 3; group++) {
                float g = float(group);
                vec2 origin = vec2(.18 * sin(t * .26 + g * 2.2),
                                   .14 * cos(t * .23 + g * 1.9));
                float axis = t * (.10 + .021 * g) + .61 + g * 1.82
                           + .27 * uStyle.x;
                vec2 v = rotate(p - origin, axis);
                float span = max(.50, aspect * (.56 + .26 * uScene.z));
                float x = v.x / span + .5;
                float cap = smoothstep(0., .035, x) * (1. - smoothstep(.965, 1., x));
                vec2 audio = smoothStereo(x);
                float pan = .5 + .5 * sin(g * 2.1 + t * .12);
                float primary = mix(audio.x, audio.y, pan);
                float stereoWidth = audio.x - audio.y;
                float visibility = g == 2. ? (.25 + .75 * uScene.w) : .85;
                for (int j = 0; j < 6; j++) {
                    float k = float(j);
                    float fan = (.012 + .021 * mid + .013 * beat) * (x - .22);
                    float bend = (.014 + .055 * energy) * primary
                               + stereoWidth * (.009 + .005 * k);
                    float y = v.y - (k - 2.5) * fan - bend;
                    float line = 1. - smoothstep(aa * .45, aa * (1.15 + high * .85), abs(y));
                    vec3 pigment = mix(wheel(hue + g * .22 + k * .018), vec3(.8), .11);
                    color = mix(color, pigment, cap * line * visibility
                                 * (.17 + .39 * energy) * (1. - k * .047));
                }
            }
            fragColor = vec4(clamp(color, 0., 1.), 1.);
        }
        """;
}
