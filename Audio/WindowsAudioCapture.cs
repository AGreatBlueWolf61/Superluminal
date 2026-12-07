using System;
using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Diagnostics;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Superluminal.Audio;

[SupportedOSPlatform("windows")]
public sealed class WindowsAudioCapture : IAudioCapture
{
    private readonly WasapiRecorder _capture;
    private readonly MMDevice? _device;
    private readonly Process? _target;
    public bool TargetAlive
    {
        get
        {
            try { return _target == null || !_target.HasExited; }
            catch { return false; }
        }
    }
    private readonly WaveFormat _format;
    public event Action<AudioFrame>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    private WindowsAudioCapture(WasapiRecorder recorder, MMDevice? device, Process? target)
    {
        _capture = recorder;
        _device = device;
        _target = target;
        var native = _capture.WaveFormat;
        _format = native is WaveFormatExtensible extensible
            ? extensible.ToStandardWaveFormat() : native;
        if (!((_format.Encoding == WaveFormatEncoding.IeeeFloat && _format.BitsPerSample == 32)
            || (_format.Encoding == WaveFormatEncoding.Pcm && _format.BitsPerSample is 8 or 16 or 24 or 32)))
            throw new NotSupportedException($"Unsupported audio format: {_format}");
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += OnStopped;
    }

    public static async Task<WindowsAudioCapture> CreateAsync(AudioSourceMode mode, AudioApplication? application)
    {
        Process? target = null;
        MMDevice? device = null;
        WasapiRecorder? recorder = null;
        try
        {
            var builder = new WasapiRecorderBuilder().WithBufferLength(40);
            if (mode == AudioSourceMode.System)
            {
                using var devices = new MMDeviceEnumerator();
                device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                recorder = builder.WithDevice(device).WithLoopbackCapture().Build();
            }
            else
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
                    throw new PlatformNotSupportedException("Application loopback requires Windows 11 or Windows Server build 20348+.");
                if (application == null) throw new InvalidOperationException("Select an application first.");
                target = Process.GetProcessById(application.ProcessId);
                // Hold a process handle and verify its identity, not just its reusable PID.
                _ = target.Handle;
                if (target.HasExited || target.StartTime.ToUniversalTime() != application.StartTimeUtc)
                    throw new InvalidOperationException("The application restarted. Refresh the list and select it again.");
                var loopback = mode == AudioSourceMode.OnlyApplication
                    ? ProcessLoopbackMode.IncludeTargetProcessTree
                    : ProcessLoopbackMode.ExcludeTargetProcessTree;
                recorder = await builder.WithProcessLoopback((uint)application.ProcessId, loopback).BuildAsync();
                if (target.HasExited)
                    throw new InvalidOperationException("The selected application exited. Refresh and select it again.");
            }
            return new WindowsAudioCapture(recorder, device, target);
        }
        catch
        {
            recorder?.Dispose();
            target?.Dispose();
            device?.Dispose();
            throw;
        }
    }

    public void Start() => _capture.StartRecording();

    private void OnData(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        if (!TargetAlive) return;
        int bytes = _format.BitsPerSample / 8;
        int frames = buffer.Length / _format.BlockAlign;
        if (frames == 0) return;
        var samples = new float[frames * _format.Channels];
        for (int frame = 0; frame < frames; frame++)
        for (int channel = 0; channel < _format.Channels; channel++)
        {
            int offset = frame * _format.BlockAlign + channel * bytes;
            var data = buffer.Slice(offset, bytes);
            float value = _format.Encoding == WaveFormatEncoding.IeeeFloat
                ? BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(data))
                : bytes switch
                {
                    1 => (data[0] - 128) / 128f,
                    2 => BinaryPrimitives.ReadInt16LittleEndian(data) / 32768f,
                    3 => (data[0] | (data[1] << 8) | ((sbyte)data[2] << 16)) / 8388608f,
                    4 => BinaryPrimitives.ReadInt32LittleEndian(data) / 2147483648f,
                    _ => 0f
                };
            samples[frame * _format.Channels + channel] =
                float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
        }
        SamplesAvailable?.Invoke(new AudioFrame(samples, _format.SampleRate, _format.Channels));
    }

    private void OnStopped(object? sender, StoppedEventArgs e) => Stopped?.Invoke(e.Exception);

    public void Dispose()
    {
        _capture.DataAvailable -= OnData;
        _capture.RecordingStopped -= OnStopped;
        try { _capture.Dispose(); }
        finally
        {
            _target?.Dispose();
            _device?.Dispose();
        }
    }
}
