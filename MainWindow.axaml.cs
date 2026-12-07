using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Superluminal.Audio;

namespace Superluminal;

public partial class MainWindow : Window
{
    private IAudioCapture? _capture;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly ProgressBar _left = new() { Maximum = 100, Height = 20 };
    private readonly ProgressBar _right = new() { Maximum = 100, Height = 20 };
    private readonly TextBlock _status = new() { Text = "Waiting for audio...", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _format = new() { Text = "No samples yet" };
    private MeterReading? _latest;
    private string? _error;
    private sealed record MeterReading(float Left, float Right, double Rms, int Rate, int Channels, long Timestamp);

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Width = 700;
        Height = 360;
        MinWidth = 360;
        MinHeight = 320;
        Background = Brush.Parse("#101827");
        Foreground = Brush.Parse("#E5EEF8");
        Content = new StackPanel
        {
            Margin = new Thickness(32),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "S U P E R L U M I N A L", FontSize = 26, FontWeight = FontWeight.Light, Foreground = Brush.Parse("#67E8F9") },
                new TextBlock { Text = "System audio diagnostics" },
                new TextBlock { Text = "Left / first channel" },
                _left,
                new TextBlock { Text = "Right / second channel" },
                _right,
                _format,
                _status
            }
        };
        _timer.Tick += (_, _) => UpdateMeter();
        Opened += (_, _) => StartCapture();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _capture?.Dispose();
            _capture = null;
        };
    }

    private void StartCapture()
    {
        if (!OperatingSystem.IsWindows())
        {
            _status.Text = "System audio capture on Linux is planned.";
            return;
        }

        try
        {
            _capture = new WindowsAudioCapture();
            _capture.SamplesAvailable += OnSamples;
            _capture.Stopped += error => Volatile.Write(ref _error, error?.Message ?? "Audio capture stopped.");
            _capture.Start();
            _status.Text = "WASAPI loopback active — play audio on your default output.";
            _timer.Start();
        }
        catch (Exception ex)
        {
            _capture?.Dispose();
            _capture = null;
            _status.Text = $"Capture could not start: {ex.Message}";
        }
    }

    private void OnSamples(AudioFrame frame)
    {
        float left = 0, right = 0;
        double squares = 0;
        for (int i = 0; i < frame.Samples.Length; i++)
        {
            float value = frame.Samples[i];
            float magnitude = Math.Abs(value);
            int channel = i % frame.Channels;
            if (channel == 0) left = Math.Max(left, magnitude);
            if (channel == 1) right = Math.Max(right, magnitude);
            squares += (double)value * value;
        }
        if (frame.Channels == 1) right = left;
        Volatile.Write(ref _latest, new MeterReading(left, right,
            Math.Sqrt(squares / Math.Max(1, frame.Samples.Length)),
            frame.SampleRate, frame.Channels, Environment.TickCount64));
    }

    private void UpdateMeter()
    {
        var reading = Volatile.Read(ref _latest);
        var error = Volatile.Read(ref _error);
        bool active = error == null && reading != null && Environment.TickCount64 - reading.Timestamp < 250;
        _left.Value = active ? reading!.Left * 100 : 0;
        _right.Value = active ? reading!.Right * 100 : 0;
        if (reading != null)
        {
            double rms = active ? reading.Rms : 0;
            _format.Text = $"{reading.Rate:N0} Hz | {reading.Channels} channel(s) | RMS: {rms:P1}";
        }
        _status.Text = error ?? (active ? "Receiving system audio" : "Listening — waiting for audio");
    }
}
