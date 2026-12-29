using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Superluminal.Visualizations.Modules;

// Only the selected visualization has a worker; the UI never waits for a frame.
public abstract class ExternalSoftwareModule : ISoftwareVisualization, IDisposable
{
    private int _preset;
    private readonly bool _pcmInput;
    private int _sampleRate = 48000;
    private readonly string _sourceFile;
    private readonly bool _requiresCompiler;
    private readonly string _worker;
    private readonly int _sampleCount;
    private readonly object _gate = new();
    private Session? _session;
    private bool _enabled;
    public int Width { get; }
    public int Height { get; }
    public int[] Pixels { get; }
    public bool HasFrame { get { lock (_gate) return _session?.HasFrame == true; } }

    protected ExternalSoftwareModule(int preset, int width, int height, string worker, string sourceFile, int sampleCount, bool requiresCompiler, bool pcmInput = false)
    {
        _preset = preset;
        _pcmInput = pcmInput;
        _worker = worker;
        _sourceFile = sourceFile;
        _sampleCount = sampleCount;
        _requiresCompiler = requiresCompiler;
        Width = width;
        Height = height;
        Pixels = new int[Width * Height];
    }

    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_enabled == enabled) return;
            _enabled = enabled;
            if (!enabled) Stop();
        }
    }

    protected void ChangePreset(int preset)
    {
        lock (_gate)
        {
            if (_preset == preset) return;
            Stop();
            _preset = preset;
        }
    }

    protected void UpdateSampleRate(int rate)
    {
        if (rate >= 8000 && rate <= 384000)
            Volatile.Write(ref _sampleRate, rate);
    }

    public void Reset()
    {
        lock (_gate) Stop();
    }

    private void Stop()
    {
        _session?.Stop();
        _session = null;
    }

    public void Dispose() => SetEnabled(false);

    public void Render(ReadOnlySpan<float> left, ReadOnlySpan<float> right,
        double gain, double bass, double mid, double treble, double seconds)
    {
        lock (_gate)
        {
            if (!_enabled) return;
            if (_session == null)
            {
                Array.Clear(Pixels);
                _session = new Session(_preset, Pixels.Length, FindRoot(), _worker);
            }
            if (_session.Failure is string failure)
                throw new InvalidOperationException(failure);

            if (_pcmInput)
            {
                var pcm = new byte[5 + 4 * _sampleCount];
                BinaryPrimitives.WriteInt32LittleEndian(pcm.AsSpan(1, 4), Volatile.Read(ref _sampleRate));
                bool playing = false;
                for (int i = 0; i < _sampleCount; i++)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(5 + 4 * i, 2),
                        EncodePcm(left, i, gain, ref playing));
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(7 + 4 * i, 2),
                        EncodePcm(right, i, gain, ref playing));
                }
                pcm[0] = playing ? (byte)2 : (byte)0;
                _session.Enqueue(pcm);
                _session.CopyLatest(Pixels);
                return;
            }

            var packet = new byte[1 + 2 * _sampleCount];
            bool active = false;
            for (int i = 0; i < _sampleCount; i++)
            {
                packet[1 + i] = Encode(left, i, gain, ref active);
                packet[1 + _sampleCount + i] = Encode(right, i, gain, ref active);
            }
            packet[0] = active ? (byte)2 : (byte)0;
            _session.Enqueue(packet);
            _session.CopyLatest(Pixels);
        }
    }

    private short EncodePcm(ReadOnlySpan<float> samples, int index, double gain, ref bool active)
    {
        int source = samples.Length - _sampleCount + index;
        float value = source >= 0 ? samples[source] : 0;
        if (!float.IsFinite(value)) value = 0;
        active |= Math.Abs(value) > 0.001f;
        return (short)Math.Clamp(Math.Round(value * gain * 32768), -32768, 32767);
    }

    private byte Encode(ReadOnlySpan<float> samples, int index, double gain, ref bool active)
    {
        int source = samples.Length - _sampleCount + index;
        float value = source >= 0 ? samples[source] : 0;
        if (!float.IsFinite(value)) value = 0;
        active |= Math.Abs(value) > 0.001f;
        return (byte)Math.Clamp((int)Math.Round(128 + Math.Clamp(value * gain, -1, 1) * 127), 0, 255);
    }

    private string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (DirectoryInfo? dir = new(start); dir != null; dir = dir.Parent)
            {
                if (!File.Exists(Path.Combine(dir.FullName, "Visualizations", "Modules", _worker)))
                    continue;
                if (!File.Exists(Path.Combine(dir.FullName, "references", "wmp-legacy-visualizers",
                    "visualizers", "src", _sourceFile)))
                    throw new InvalidOperationException("Renderer source is missing. Run git submodule update --init --recursive.");
                if (_requiresCompiler && !File.Exists(Path.Combine(dir.FullName, "Visualizations", "Modules", "node_modules", "typescript", "package.json")))
                    throw new InvalidOperationException("This renderer requires TypeScript. Run npm ci --prefix Visualizations/Modules.");
                return dir.FullName;
            }
        }
        throw new InvalidOperationException("Renderer worker not found. Run from the Superluminal source checkout.");
    }

    private sealed class Session
    {
        private readonly Process _process;
        private readonly CancellationTokenSource _cancel = new();
        private readonly Channel<byte[]> _input = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        private readonly object _frameGate = new();
        private readonly int[] _latest;
        private bool _hasFrame;
        private string? _failure;
        public string? Failure => Volatile.Read(ref _failure);
        public bool HasFrame { get { lock (_frameGate) return _hasFrame; } }

        public Session(int preset, int pixelCount, string root, string worker)
        {
            _latest = new int[pixelCount];
            // VS Code launched from the desktop may not inherit nvm's shell PATH.
            // An explicit executable path lets users select their existing Node installation.
            string? configuredNode = Environment.GetEnvironmentVariable("SUPERLUMINAL_NODE");
            string node = string.IsNullOrWhiteSpace(configuredNode) ? "node" : configuredNode;
            var info = new ProcessStartInfo(node)
            {
                UseShellExecute = false, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true, WorkingDirectory = root
            };
            info.ArgumentList.Add(Path.Combine(root, "Visualizations", "Modules", "renderer-bootstrap.mjs"));
            info.ArgumentList.Add(Path.Combine(root, "Visualizations", "Modules", worker));
            info.ArgumentList.Add(root);
            info.ArgumentList.Add(preset.ToString(CultureInfo.InvariantCulture));
            try { _process = Process.Start(info) ?? throw new InvalidOperationException("Node did not start."); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Renderer requires Node.js 24+ on PATH (or set SUPERLUMINAL_NODE to its executable). Run node --version in the VS Code terminal. " + ex.Message, ex);
            }
            _ = Task.Run(RunAsync);
        }

        public void Enqueue(byte[] packet) => _input.Writer.TryWrite(packet);

        public void CopyLatest(int[] destination)
        {
            lock (_frameGate)
                if (_hasFrame) Array.Copy(_latest, destination, _latest.Length);
        }

        private async Task RunAsync()
        {
            var token = _cancel.Token;
            var bytes = new byte[_latest.Length * 4];
            Task<string>? stderr = null;
            try
            {
                stderr = _process.StandardError.ReadToEndAsync();
                var input = _process.StandardInput.BaseStream;
                var output = _process.StandardOutput.BaseStream;
                await foreach (var packet in _input.Reader.ReadAllAsync(token))
                {
                    await input.WriteAsync(packet.AsMemory(), token);
                    await input.FlushAsync(token);
                    await output.ReadExactlyAsync(bytes.AsMemory(), token);
                    lock (_frameGate)
                    {
                        Buffer.BlockCopy(bytes, 0, _latest, 0, bytes.Length);
                        _hasFrame = true;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                {
                    string details = "";
                    if (stderr != null)
                    {
                        try { details = await stderr.WaitAsync(TimeSpan.FromSeconds(1)); }
                        catch { }
                    }
                    if (details.Length > 700) details = details[..700];
                    Volatile.Write(ref _failure, "Renderer worker stopped: " + ex.Message + " " + details.Trim());
                }
            }
            finally
            {
                Kill();
                _process.Dispose();
            }
        }

        private void Kill()
        {
            try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
            catch { }
        }

        public void Stop()
        {
            _input.Writer.TryComplete();
            _cancel.Cancel();
            Kill();
        }
    }
}

public sealed class GoomModule : ExternalSoftwareModule
{
    public GoomModule(int preset) : base(preset,
        preset switch { 0 => 320, 1 => 480, 2 => 600, 3 => 800, _ => throw new ArgumentOutOfRangeException(nameof(preset)) },
        preset switch { 0 => 240, 1 => 360, 2 => 480, 3 => 600, _ => throw new ArgumentOutOfRangeException(nameof(preset)) },
        "goom-worker.mjs", "goom/index.ts", 512, false) { }
}

public sealed class AlchemyStudioModule : ExternalSoftwareModule
{
    public AlchemyStudioModule() : base(0, 480, 300, "alchemy-studio-worker.mjs", "alchemy.ts", 1024, true) { }
}


public sealed class LegacyCatalogModule : ExternalSoftwareModule
{
    public LegacyCatalogModule() : base(0, 640, 480, "legacy-catalog-worker.mjs", "index.ts", 2048, true, pcmInput: true) { }

    public void Select(int preset) => ChangePreset(preset);
    public void SetSampleRate(int rate) => UpdateSampleRate(rate);
}
