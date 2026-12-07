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
            _time = (_time + dt * (.35 + 1.65 * _bass)) % 4096;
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

        vec3 palette(float t) {
            return 0.52 + 0.48 * cos(6.28318 * (t + vec3(0.02, 0.30, 0.62)));
        }

        float filament(float phase, float width) {
            float d = abs(sin(phase));
            float aa = min(0.12, fwidth(phase) * 0.55);
            return 0.95 * (1.0 - smoothstep(width, width + aa + 0.025, d))
                 + 0.28 * exp(-d * 5.0);
        }

        void main() {
            vec2 p = (2.0 * gl_FragCoord.xy - uResolution) / uResolution.y;
            float t = uTime;
            float bass = uAudio.x, mid = uAudio.y, treble = uAudio.z;
            p -= 0.075 * vec2(sin(t * 0.41), cos(t * 0.33));
            float r = max(length(p), 0.008);
            float a = atan(p.y, p.x);
            float depth = log(1.0 + 2.8 / r);
            float twist = a + depth * 1.1 + t * 0.16;
            float warp = sin(a * 5.0 + depth * 3.6 - t * 0.62)
                       + 0.45 * sin(a * 9.0 - depth * 5.2 + t * 0.37);
            float pulse = 0.35 + bass * 0.8;
            float ringPhase = depth * 12.0 - t * 2.8 + warp * pulse;
            vec3 c = vec3(0.008, 0.012, 0.035);

            // Interwoven layers of light, each drifting at a distinct rate.
            for (int i = 0; i < 6; ++i) {
                float k = float(i);
                float phase = twist * (3.0 + k) + sin(depth * (3.0 + k * 0.71)
                              - t * (0.55 + 0.08 * k)) * (1.1 + mid * 1.7)
                              + 0.5 * sin(a * 7.0 + t * 0.4 + k);
                float ribbon = filament(phase + k * 0.71, 0.025 + treble * 0.025);
                float ring = filament(ringPhase + 0.37 * k + sin(phase) * 0.8, 0.025);
                vec3 hue = palette(depth * 0.19 + a / 6.28318 + k * 0.13 + t * 0.035);
                c += hue * (ribbon * 0.30 + ring * 0.16) * (0.75 + bass * 0.65);
            }

            // Fine caustic web, independent of the central tunnel.
            vec2 q = p;
            for (int i = 0; i < 3; ++i) {
                float k = float(i) + 1.0;
                q += 0.19 * vec2(sin(q.y * 3.0 * k + t * 0.35),
                                  cos(q.x * 3.0 * k - t * 0.29));
                float field = sin(q.x * (5.0 + k * 2.0) + sin(q.y * 6.0 + t * 0.4))
                            + cos(q.y * (6.0 + k) - sin(q.x * 4.0 - t * 0.3));
                float strand = exp(-abs(field) * (13.0 - 4.0 * mid));
                c += palette(k * 0.22 + length(q) * 0.35 + t * 0.025)
                     * strand * (0.13 + 0.22 * treble);
            }

            float petals = filament(a * 7.0 + depth * 4.0 + t * 0.8, 0.035)
                         * exp(-abs(r - (0.18 + bass * 0.08)) * 8.0);
            c += palette(a / 6.28318 + t * 0.09) * petals * 0.65;
            float core = exp(-r * (13.0 - bass * 3.0));
            c += vec3(0.55, 0.78, 1.0) * core * (0.9 + bass * 1.3);
            float spark = pow(max(0.0, sin(a * 19.0 + depth * 17.0 - t * 4.0)
                                      * cos(depth * 9.0 + a * 11.0)), 12.0);
            c += palette(depth * 0.4 + t * 0.05) * spark * (0.2 + treble * 0.7);
            c *= 0.7 + 0.3 * exp(-r * 0.25);
            c = 1.0 - exp(-c * 1.45);
            fragColor = vec4(c, 1.0);
        }
        """;
}
