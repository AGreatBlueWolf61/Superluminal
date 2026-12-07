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
    private Vector4 _scene = new(.94f, .02f, .02f, .02f);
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
                                       : .005f + .045f * _random.NextSingle();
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
            return pow(c, vec3(1.4));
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
            vec4 weights = uScene * uScene;
            weights /= max(dot(weights, vec4(1.)), .001);

            // Coherent canvas transform. Mostly zoom, rotation and affine shear,
            // with only a small amount of localized distortion.
            vec2 q = rotate(local, dt * (.006 * uStyle.x + .005 * beat));
            q *= exp(-dt * (.003 * uStyle.y + .005 * bass + .012 * beat));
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
            history = mix(history, blur, min(.12, dt * .055));
            history = max(vec3(0.), history * pow(.962, dt) - .003 * dt) * edge;

            vec3 ink = vec3(0.);
            // Scene A: solid translucent faceted bodies, with broad internal shading.
            vec3 bodies = vec3(0.);
            for (int i = 0; i < 4; i++) {
                float k = float(i);
                float theta = t * (.19 + .025 * k) + k * TAU / 4.;
                vec2 c = vec2(cos(theta) * .34 * max(aspect * .65, 1.),
                              sin(theta) * .25);
                vec2 v = rotate(local - c, theta * .7);
                float rad = (.075 + .025 * k) * (1. + .27 * bass + .24 * beat);
                float d = polygon(v, 5. + mod(k, 3.), rad);
                d = mix(d, length(v) - rad, .20 + .22 * uStyle.z);
                float shade = clamp(.42 + .45 * (1. - length(v) / rad) + v.y * 1.7, .15, 1.);
                vec3 col = palette(hue + k * .16 + .14);
                bodies += col * (filled(d, aa) * shade * .125 + stroke(d, aa * 1.8) * .04);
            }
            ink += bodies * weights.x;

            // Scene B: an angular, continuously moving mosaic with broad colored facets.
            vec2 tile = rotate(local, t * .065 + .55 * uStyle.x) * (4.5 + 1.5 * uStyle.z);
            tile += vec2(t * .17, t * -.11);
            vec2 id = floor(tile);
            vec2 f = fract(tile) - .5;
            float h = hash(id);
            float d = abs(f.x) + abs(f.y) - (.31 + .08 * bass + .055 * beat);
            float tileFill = filled(d, aa * 5.);
            float facet = f.x + f.y > 0. ? .74 : .34;
            float mask = smoothstep(.14, .27, h);
            vec3 tileCol = palette(hue + h * .62 + .12);
            ink += weights.y * mask * tileCol * (tileFill * facet * .115 + stroke(d, .018) * .05);

            // Scene C: angular perspective rings and alternating colored tunnel panels.
            vec2 z = rotate(local, t * .09);
            float zangle = atan(z.y, z.x);
            float zrad = max(polygon(z, 6., 0.), .018);
            float depth = log(zrad) * 4.8 - t * (.7 + .23 * uStyle.y);
            float ringId = floor(depth);
            float band = fract(depth);
            float sector = floor((zangle + 3.14159265) * 6. / TAU);
            float panel = smoothstep(.08, .22, band) * (1. - smoothstep(.76, .89, band));
            float rib = stroke(band - .12, .045);
            float segment = mod(ringId + sector, 2.);
            vec3 tunnelCol = palette(hue + ringId * .075 + sector * .14);
            float tunnelMask = smoothstep(.035, .12, zrad);
            ink += weights.z * tunnelMask * tunnelCol * (panel * (.036 + segment * .065) + rib * .075);

            // Scene D: interlocking radial crystalline wedges and polygon outlines.
            float segmentAngle = TAU / 9.;
            float folded = mod(angle + t * .12 + segmentAngle * .5, segmentAngle) - segmentAngle * .5;
            vec2 v = vec2(r * cos(folded), r * sin(folded));
            float sound = waveform(clamp(r * 1.8, 0., 1.));
            float petal = polygon(rotate(v - vec2(.27 + .035 * beat, 0.), .28), 4.,
                                  .095 + .02 * mid + .012 * sound);
            float inner = polygon(v - vec2(.10, 0.), 3., .04 + .018 * bass);
            float outer = polygon(v - vec2(.47, 0.), 4., .075);
            vec3 crystal = palette(hue + floor((angle + 3.14159265) / segmentAngle) * .075);
            ink += weights.w * (crystal * (filled(petal, aa) * .13 + stroke(petal, aa * 2.) * .055)
                  + palette(hue + .34) * filled(inner, aa) * .09
                  + palette(hue + .61) * stroke(outer, aa * 2.2) * .10);

            // A faint, large-scale color wash gives the field atmosphere
            // without overwhelming the geometry or the dark negative space.
            float wash = .5 + .5 * dot(normalize(vec2(.7, .3)), p / max(aspect, 1.));
            ink += palette(hue + .21 + wash * .45) * .004 * (.25 + mid);
            // Beat-driven angular ripple; deliberately restrained and never a constant waveform.
            float shock = polygon(local, 8., .10 + (1. - beat) * .42);
            ink += palette(hue + .50) * stroke(shock, aa * 2.5) * beat * .035;

            ink *= .45 + energy * 1.7 + beat * .65;
            vec3 result = history + (1. - history * .85) * ink * dt;
            fragColor = vec4(clamp(result, 0., 1.), 1.);
        }
        """;
}
