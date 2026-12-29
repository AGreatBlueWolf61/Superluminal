using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace Superluminal.Audio;

// PipeWire's PulseAudio-compatible server and PulseAudio both expose playback
// monitors. parec captures PCM from a resolved sink or one of its playback streams.
[SupportedOSPlatform("linux")]
public sealed class LinuxAudioCapture : IAudioCapture
{
    private const int SampleRate = 48000;
    private const int Channels = 2;
    private const int FramesPerBlock = 960; // 20 ms
    private readonly object _gate = new();
    private Process? _process;
    private bool _disposed;
    public LinuxAudioOutput Output { get; }
    public LinuxAudioStream? TargetStream { get; }
    public event Action<AudioFrame>? SamplesAvailable;
    public event Action<Exception?>? Stopped;

    private LinuxAudioCapture(LinuxAudioOutput output, LinuxAudioStream? stream = null)
    {
        Output = output;
        TargetStream = stream;
    }

    public static async Task<LinuxAudioCapture> CreateAsync(LinuxAudioOutput? output, LinuxAudioStream? stream = null)
    {
        if (stream != null)
        {
            var resolved = await LinuxAudioOutputs.ResolveStreamAsync(stream).ConfigureAwait(false);
            return new LinuxAudioCapture(resolved.Output, resolved.Stream);
        }
        return new LinuxAudioCapture(await LinuxAudioOutputs.ResolveAsync(output).ConfigureAwait(false));
    }

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_process != null) throw new InvalidOperationException("Linux capture is already running.");

            var info = new ProcessStartInfo("parec")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (string argument in new[]
            {
                "--record", "--raw", "--device=" + Output.MonitorName,
                "--format=float32le", "--rate=48000", "--channels=2",
                "--latency-msec=40", "--process-time-msec=20",
                "--client-name=Superluminal", "--stream-name=Playback monitor",
                // Never request fallback to an unrelated device or stream.
                "--property=node.dont-reconnect=true",
                "--property=node.dont-fallback=true",
                "--property=node.dont-move=true"
            }) info.ArgumentList.Add(argument);
            if (TargetStream != null)
                info.ArgumentList.Add("--monitor-stream=" + TargetStream.Index.ToString(CultureInfo.InvariantCulture));

            var process = new Process { StartInfo = info };
            try
            {
                if (!process.Start()) throw new InvalidOperationException("Could not start parec.");
                _process = process;
                _ = Task.Run(() => ReadAudioAsync(process));
            }
            catch (Win32Exception ex)
            {
                process.Dispose();
                throw new InvalidOperationException("Install pulseaudio-utils (pactl and parec) and try again.", ex);
            }
            catch
            {
                process.Dispose();
                throw;
            }
        }
    }

    internal static float[] DecodePcm(ReadOnlySpan<byte> bytes)
    {
        var samples = new float[bytes.Length / sizeof(float)];
        for (int i = 0; i < samples.Length; i++)
        {
            float sample = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.Slice(i * 4, 4)));
            samples[i] = float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0f;
        }
        return samples;
    }

    private async Task ReadAudioAsync(Process process)
    {
        Exception? failure = null;
        var errorReader = process.StandardError.ReadToEndAsync();
        try
        {
            var stream = process.StandardOutput.BaseStream;
            var block = new byte[FramesPerBlock * Channels * sizeof(float)];
            int filled = 0;
            while (true)
            {
                int read = await stream.ReadAsync(block.AsMemory(filled)).ConfigureAwait(false);
                if (read == 0) break;
                filled += read;
                // Pipes may split any byte or stereo frame across reads.
                if (filled < block.Length) continue;
                lock (_gate)
                {
                    if (_disposed) return;
                }
                SamplesAvailable?.Invoke(new AudioFrame(DecodePcm(block), SampleRate, Channels));
                filled = 0;
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            string detail = (await errorReader.ConfigureAwait(false)).Trim();
            failure = new IOException("Playback capture ended" +
                (detail.Length == 0 ? "." : ": " + detail));
        }
        catch (Exception ex) { failure = ex; }
        finally
        {
            lock (_gate)
            {
                // On disposal the old reader is unblocked by terminating parec.
                // The window's capture generation rejects any late samples.
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
                process.Dispose();
                _process = null;
                if (!_disposed) Stopped?.Invoke(failure);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_process == null) return;
            try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            // ReadAudioAsync owns process disposal and drains output; do not
            // block the desktop UI waiting for a pipe or child exit.
        }
    }
}
