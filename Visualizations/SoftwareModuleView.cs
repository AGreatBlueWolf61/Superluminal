using System;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Silk.NET.OpenGL;
using Superluminal.Visualizations.Modules;

namespace Superluminal.Visualizations;

// Common presenter for software visualizations. The module never touches GL.
public sealed class SoftwareModuleView : OpenGlControlBase
{
    private readonly ISoftwareVisualization _module;

    public SoftwareModuleView() : this(new PrismWeaveModule()) { }
    public SoftwareModuleView(ISoftwareVisualization module, int sampleCount = 1024)
    {
        _module = module ?? throw new ArgumentNullException(nameof(module));
        _left = new float[sampleCount]; _right = new float[sampleCount];
        _renderLeft = new float[sampleCount]; _renderRight = new float[sampleCount];
    }
    private readonly object _audioLock = new();
    private readonly float[] _left, _right;
    private readonly float[] _renderLeft, _renderRight;
    private double _gain = 4, _bass, _mid, _treble;
    private long _last, _revision, _renderedRevision = -1;
    private GL? _api;
    private uint _program, _vao, _texture;
    private int _source, _destination, _sampler;
    public bool HasRendered { get; private set; }
    public string? ShaderError { get; private set; }

    public void ClearRenderError() => ShaderError = null;

    public void SetAudio(float[] left, float[] right, double gain, double bass, double mid, double treble)
    {
        lock (_audioLock)
        {
            int n = Math.Min(_left.Length, Math.Min(left.Length, right.Length));
            Array.Clear(_left);
            Array.Clear(_right);
            Array.Copy(left, left.Length - n, _left, _left.Length - n, n);
            Array.Copy(right, right.Length - n, _right, _left.Length - n, n);
            _gain = gain;
            _bass = Math.Clamp(bass, 0, 1);
            _mid = Math.Clamp(mid, 0, 1);
            _treble = Math.Clamp(treble, 0, 1);
            _revision++;
        }
        if (IsVisible) RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        HasRendered = false;
        ShaderError = null;
        try
        {
            _module.Reset();
            _renderedRevision = -1;
            _last = 0;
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
            _source = api.GetUniformLocation(_program, "uSource");
            _destination = api.GetUniformLocation(_program, "uDestination");
            _sampler = api.GetUniformLocation(_program, "uSurface");
            _texture = api.GenTexture();
            api.ActiveTexture(TextureUnit.Texture0);
            api.BindTexture(TextureTarget.Texture2D, _texture);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            api.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            api.BindTexture(TextureTarget.Texture2D, 0);
        }
        catch (Exception ex) { ShaderError = ex.Message; Release(); }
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

    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        var api = _api;
        if (api == null || _program == 0) return;
        try
        {
            double gain, bass, mid, treble;
            long revision;
            lock (_audioLock)
            {
                revision = _revision;
                gain = _gain; bass = _bass; mid = _mid; treble = _treble;
                if (revision != _renderedRevision)
                {
                    Array.Copy(_left, _renderLeft, _left.Length);
                    Array.Copy(_right, _renderRight, _right.Length);
                }
            }
            api.ActiveTexture(TextureUnit.Texture0);
            api.BindTexture(TextureTarget.Texture2D, _texture);
            if (revision != _renderedRevision)
            {
                long now = Environment.TickCount64;
                double dt = _last == 0 ? 1.0 / 30 : Math.Clamp((now - _last) / 1000.0, .001, .1);
                _last = now;
                _module.Render(_renderLeft, _renderRight, gain, bass, mid, treble, dt);
                fixed (int* pixels = _module.Pixels)
                    api.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8,
                        (uint)_module.Width, (uint)_module.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
                _renderedRevision = revision;
            }
            double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            uint w = (uint)Math.Max(1, Math.Ceiling(Bounds.Width * scaling));
            uint h = (uint)Math.Max(1, Math.Ceiling(Bounds.Height * scaling));
            api.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)fb);
            api.Viewport(0, 0, w, h);
            api.Disable(EnableCap.DepthTest);
            api.Disable(EnableCap.CullFace);
            api.Disable(EnableCap.Blend);
            api.Disable(EnableCap.ScissorTest);
            api.UseProgram(_program);
            api.Uniform2(_source, (float)_module.Width, (float)_module.Height);
            api.Uniform2(_destination, (float)w, (float)h);
            api.Uniform1(_sampler, 0);
            api.BindVertexArray(_vao);
            api.DrawArrays(PrimitiveType.Triangles, 0, 3);
            api.BindVertexArray(0);
            api.UseProgram(0);
            api.BindTexture(TextureTarget.Texture2D, 0);
            HasRendered = true;
        }
        catch (Exception ex) { ShaderError = ex.Message; }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        Release();
        HasRendered = false;
    }

    private void Release()
    {
        if (_api == null) return;
        if (_texture != 0) _api.DeleteTexture(_texture);
        if (_vao != 0) _api.DeleteVertexArray(_vao);
        if (_program != 0) _api.DeleteProgram(_program);
        _texture = _vao = _program = 0;
        _api.Dispose();
        _api = null;
    }

    private const string VertexSource = """
        void main() {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    // The generic cubic resampling kernel and packed-RGB presentation approach
    // are adapted from Ryan Circelli's MIT-licensed visualizers/src/gl.ts.
    // See Modules/THIRD_PARTY_LICENSE.txt. No legacy effect or preset is included.
    private const string FragmentSource = """
        uniform sampler2D uSurface;
        uniform vec2 uSource, uDestination;
        out vec4 fragColor;
        float weight(float x) {
            x = abs(x);
            // Mitchell-Netravali B=C=1/3.
            float b = 1.0 / 3.0, c = 1.0 / 3.0;
            if (x < 1.0) return ((12.0 - 9.0*b - 6.0*c)*x*x*x
                + (-18.0+12.0*b+6.0*c)*x*x + (6.0-2.0*b))/6.0;
            if (x < 2.0) return ((-b-6.0*c)*x*x*x + (6.0*b+30.0*c)*x*x
                + (-12.0*b-48.0*c)*x + (8.0*b+24.0*c))/6.0;
            return 0.0;
        }
        void main() {
            vec2 d = vec2(gl_FragCoord.x, uDestination.y - gl_FragCoord.y);
            vec3 color;
            if (all(equal(uSource, uDestination))) {
                color = texelFetch(uSurface, ivec2(d), 0).bgr;
            } else if (any(lessThanEqual(uDestination, uSource))) {
                color = texture(uSurface, d / uDestination).bgr;
            } else {
                vec2 s = d * uSource / uDestination - 0.5;
                vec2 f = fract(s);
                ivec2 base = ivec2(floor(s));
                ivec2 hi = ivec2(uSource) - 1;
                vec3 accum = vec3(0.0);
                float total = 0.0;
                for (int j = -1; j <= 2; j++)
                    for (int i = -1; i <= 2; i++) {
                        float w = weight(float(i) - f.x) * weight(float(j) - f.y);
                        accum += w * texelFetch(uSurface,
                            clamp(base + ivec2(i,j), ivec2(0), hi), 0).bgr;
                        total += w;
                    }
                color = clamp(accum / max(total, .0001), 0.0, 1.0);
            }
            fragColor = vec4(color, 1.0);
        }
        """;
}

