using System;
using System.Buffers.Binary;
using System.Runtime.Versioning;
using NAudio.Wave;

namespace Superluminal.Audio;

[SupportedOSPlatform("windows")]
public sealed class WindowsAudioCapture : IAudioCapture
{
    private readonly WasapiLoopbackCapture _capture;
    private readonly WaveFormat _format;
    public event Action<AudioFrame>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    public WindowsAudioCapture()
    {
        _capture = new WasapiLoopbackCapture();
        try
        {
            var native = _capture.WaveFormat;
            _format = native is WaveFormatExtensible extensible
                ? extensible.ToStandardWaveFormat() : native;
            if (!((_format.Encoding == WaveFormatEncoding.IeeeFloat && _format.BitsPerSample == 32)
                || (_format.Encoding == WaveFormatEncoding.Pcm && _format.BitsPerSample is 8 or 16 or 24 or 32)))
                throw new NotSupportedException($"Unsupported audio format: {_format}");
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += OnStopped;
        }
        catch
        {
            _capture.Dispose();
            throw;
        }
    }

    public void Start() => _capture.StartRecording();

    private void OnData(object? sender, WaveInEventArgs e)
    {
        int bytes = _format.BitsPerSample / 8;
        int frames = e.BytesRecorded / _format.BlockAlign;
        if (frames == 0) return;
        var samples = new float[frames * _format.Channels];
        for (int frame = 0; frame < frames; frame++)
        for (int channel = 0; channel < _format.Channels; channel++)
        {
            int offset = frame * _format.BlockAlign + channel * bytes;
            var data = e.Buffer.AsSpan(offset, bytes);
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
        _capture.Dispose();
    }
}
