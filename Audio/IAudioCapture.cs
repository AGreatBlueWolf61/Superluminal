using System;

namespace Superluminal.Audio;

public enum AudioSourceMode { System, OnlyApplication, ExcludeApplication, OutputDevice }

public sealed record AudioFrame(float[] Samples, int SampleRate, int Channels);

public interface IAudioCapture : IDisposable
{
    event Action<AudioFrame>? SamplesAvailable;
    event Action<Exception?>? Stopped;
    void Start();
}
