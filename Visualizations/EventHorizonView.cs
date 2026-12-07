using System;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Silk.NET.OpenGL;

namespace Superluminal.Visualizations;

public sealed class EventHorizonView : OpenGlControlBase
{
    private GL? _api;
    private uint _program, _vao;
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
            _time = (_time + dt * (.65 + 2.7 * _bass)) % 4096;
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            api.Viewport(0, 0, w, h);
            api.Disable(EnableCap.DepthTest);
            api.Disable(EnableCap.CullFace);
            api.Disable(EnableCap.Blend);
            api.Disable(EnableCap.ScissorTest);
            api.UseProgram(_program);
            api.Uniform2(_resolution, (float)w, (float)h);
            api.Uniform1(_clock, (float)_time);
            api.Uniform3(_audio, _bass, _mid, _treble);
            api.BindVertexArray(_vao);
            api.DrawArrays(PrimitiveType.Triangles, 0, 3);
            api.BindVertexArray(0);
            api.UseProgram(0);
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
        if (_vao != 0) _api.DeleteVertexArray(_vao);
        if (_program != 0) _api.DeleteProgram(_program);
        _vao = _program = 0;
        _api.Dispose();
        _api = null;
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
        uniform vec3 uAudio;
        out vec4 fragColor;
        void main() {
            vec2 p = (2.0 * gl_FragCoord.xy - uResolution) / uResolution.y;
            float r = max(length(p), 0.018);
            float a = atan(p.y, p.x);
            float z = 1.0 / r;
            float twist = a + z * 0.42 + uTime * 0.25;
            float wave = sin(twist * 6.0 + sin(z * 1.5 - uTime) * (0.5 + uAudio.y * 1.8));
            float rings = abs(sin(z * 2.2 - uTime * 3.0 + wave * (0.7 + uAudio.x)));
            float spokes = abs(sin(twist * 5.0));
            float glow = exp(-rings * 12.0) + 0.45 * exp(-spokes * 9.0);
            vec3 palette = 0.55 + 0.45 * cos(vec3(0.0, 2.0, 4.0) + z * 0.65 + a + uTime * 0.35);
            float fade = smoothstep(0.02, 0.17, r) * (1.0 - smoothstep(1.0, 2.3, r));
            vec3 color = vec3(0.012, 0.018, 0.045) + palette * glow * fade * (0.65 + uAudio.x * 0.7 + uAudio.z * 0.4);
            fragColor = vec4(clamp(color, 0.0, 1.0), 1.0);
        }
        """;
}
