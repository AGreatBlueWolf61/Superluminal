using System;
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
    private int _resolution, _clock, _audio;
    private float _bass, _mid, _treble;
    private double _time;
    private long _last;
    public bool HasRendered { get; private set; }
    public string? ShaderError { get; private set; }

    public void SetEnergy(double bass, double mid, double treble)
    {
        _bass = (float)bass;
        _mid = (float)mid;
        _treble = (float)treble;
        if (IsVisible) RequestNextFrameRendering();
    }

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
            _time = (_time + dt * (.55 + .65 * _bass)) % 4096;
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
        uniform vec3 uAudio;
        uniform sampler2D uPrevious;
        out vec4 fragColor;

        vec2 rotate(vec2 p, float a) {
            float c = cos(a), s = sin(a);
            return mat2(c, -s, s, c) * p;
        }

        vec3 palette(float h) {
            return 0.56 + 0.44 * cos(6.283185 * (h + vec3(0.0, 0.33, 0.67)));
        }

        void main() {
            vec2 uv = gl_FragCoord.xy / uResolution;
            float aspect = uResolution.x / uResolution.y;
            vec2 p = (uv - 0.5) * vec2(aspect, 1.0);
            float t = uTime;
            float bass = uAudio.x, mid = uAudio.y, high = uAudio.z;
            float dt = uDelta * 60.0;
            float r = length(p);
            float a = atan(p.y, p.x);
            // Advect previous light through moving vortices and fluid shear.
            vec2 q = p;
            q = rotate(q, dt * (0.009 + 0.023 * sin(r * 7.0 - t * 0.7) + bass * 0.012));
            q *= 1.0 - dt * (0.004 + bass * 0.008);
            vec2 flow = vec2(sin(q.y * 9.0 + t * 0.61 + cos(q.x * 5.0)),
                             cos(q.x * 8.0 - t * 0.47 + sin(q.y * 6.0)));
            q += flow * dt * (0.0018 + mid * 0.0045);
            vec2 sampleUv = q / vec2(aspect, 1.0) + 0.5;
            vec3 history = texture(uPrevious, clamp(sampleUv, 0.0, 1.0)).rgb;
            float bounds = smoothstep(0.0, 0.015, min(min(sampleUv.x, sampleUv.y),
                           min(1.0 - sampleUv.x, 1.0 - sampleUv.y)));
            history = mix(history, history.gbr, 0.006 * dt) * pow(0.955, dt) * bounds;

            // Fresh organic ribbons evolve gradually and dissolve into feedback.
            vec3 ink = vec3(0.0);
            float morph = 0.5 + 0.5 * sin(t * 0.13);
            for (int i = 0; i < 4; i++) {
                float k = float(i);
                vec2 v = rotate(p, k * 1.57 + 0.22 * sin(t * 0.26 + k));
                v -= vec2(0.12 * sin(t * 0.31 + k), 0.11 * cos(t * 0.37 + k));
                float field = sin(v.x * (7.0 + 4.0 * morph) + sin(v.y * 8.0 + t * 0.9))
                            + cos(v.y * (8.0 + 2.0 * mid) - sin(v.x * 6.0 - t * 0.7));
                float width = 0.035 + 0.035 * bass;
                float line = exp(-abs(field) / width);
                float glow = exp(-abs(field) * 5.0);
                vec3 hue = palette(t * 0.055 + k * 0.17 + r * 0.32 + a * 0.07);
                ink += hue * (line * 0.045 + glow * 0.012);
            }
            float ring = exp(-abs(r - (0.12 + 0.05 * sin(t * 0.65) + bass * 0.05)
                         - 0.04 * sin(a * 5.0 + t)) * 95.0);
            ink += palette(a / 6.283185 + t * 0.08) * ring * (0.035 + high * 0.07);
            vec3 result = history + ink * dt * (0.65 + bass * 0.85 + high * 0.4);
            fragColor = vec4(clamp(result, 0.0, 1.0), 1.0);
        }
        """;
}
