using System;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Superluminal.Visualizations;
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
    private readonly SpectrumView _spectrum = new() { MinHeight = 160, IsVisible = false };
    private readonly WaveformView _waveform = new() { MinHeight = 160 };
    private readonly Slider _gain = new() { Minimum = 1, Maximum = 12, Value = 4, Width = 140 };
    private readonly object _sampleLock = new();
    private readonly float[] _ringLeft = new float[2048], _ringRight = new float[2048];
    private readonly float[] _displayLeft = new float[2048], _displayRight = new float[2048];
    private int _writeIndex;
    private MeterReading? _latest;
    private string? _error;
    private sealed record MeterReading(float Left, float Right, double Rms, int Rate, int Channels, long Timestamp);

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        Width = 850;
        Height = 580;
        MinWidth = 460;
        MinHeight = 470;
        Background = Brush.Parse("#101827");
        Foreground = Brush.Parse("#E5EEF8");

        var diagnostics = new StackPanel
        {
            IsVisible = false,
            Spacing = 5,
            Children =
            {
                new TextBlock { Text = "System audio diagnostics", FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = "Left / first channel" },
                _left,
                new TextBlock { Text = "Right / second channel" },
                _right,
                _format
            }
        };
        var toggle = new Button { Content = "Show diagnostics" };
        toggle.Click += (_, _) =>
        {
            diagnostics.IsVisible = !diagnostics.IsVisible;
            toggle.Content = diagnostics.IsVisible ? "Hide diagnostics" : "Show diagnostics";
        };
        var mode = new ComboBox
        {
            ItemsSource = new[] { "Stereo waveform", "Frequency spectrum", "Pulsar", "Horizon", "Nebula" },
            SelectedIndex = 0,
            MinWidth = 170
        };
        var legend = new TextBlock { Text = "Cyan: L   Purple: R", VerticalAlignment = VerticalAlignment.Center };
        mode.SelectionChanged += (_, _) =>
        {
            _waveform.IsVisible = mode.SelectedIndex == 0;
            _spectrum.IsVisible = mode.SelectedIndex is 1 or 2 or 3 or 4;
            _spectrum.IsRadial = mode.SelectedIndex == 2;
            _spectrum.IsHorizon = mode.SelectedIndex == 3;
            _spectrum.IsNebula = mode.SelectedIndex == 4;
            _spectrum.InvalidateVisual();
            legend.Text = mode.SelectedIndex switch
            {
                1 => "20 Hz — 20 kHz (or Nyquist)",
                2 => "Pulsar — radial spectrum",
                3 => "Horizon — spectral landscape",
                4 => "Nebula — cosmic particle field",
                _ => "Cyan: L   Purple: R"
            };
        };
        var autoHide = new CheckBox { Content = "Auto-hide interface", IsChecked = false };
        var preferencesFlyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "Preferences", FontWeight = FontWeight.SemiBold },
                    autoHide,
                    new TextBlock { Text = "Hide controls after 3 seconds of inactivity." },
                    new TextBlock { Text = "Left / Right: cycle visualizations" },
                    new TextBlock { Text = "Up / Down: adjust sensitivity" },
                    new TextBlock { Text = "Space: random visualization" }
                }
            }
        };
        var preferences = new Button { Content = "Preferences", Flyout = preferencesFlyout };
        var header = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "S U P E R L U M I N A L", FontSize = 26, FontWeight = FontWeight.Light, Foreground = Brush.Parse("#67E8F9") },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children =
                    {
                        mode,
                        toggle,
                        preferences
                    }
                }
            }
        };
        var footer = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 12,
                    Children =
                    {
                        new TextBlock { Text = "Gain", VerticalAlignment = VerticalAlignment.Center },
                        _gain,
                        legend
                    }
                },
                _status,
                diagnostics
            }
        };
        var layout = new Grid
        {
            Margin = new Thickness(24),
            RowDefinitions = new RowDefinitions("Auto,*,Auto")
        };
        Grid.SetRow(header, 0);
        Grid.SetRow(_waveform, 1);
        Grid.SetRow(footer, 2);
        _waveform.Margin = new Thickness(0, 14);
        _spectrum.Margin = new Thickness(0, 14);
        Grid.SetRow(_spectrum, 1);
        layout.Children.Add(header);
        layout.Children.Add(_waveform);
        layout.Children.Add(_spectrum);
        layout.Children.Add(footer);
        Content = layout;

        var idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        bool preferencesOpen = false;
        void ShowInterface()
        {
            header.IsVisible = footer.IsVisible = true;
            layout.Margin = new Thickness(24);
            _waveform.Margin = _spectrum.Margin = new Thickness(0, 14);
            idleTimer.Stop();
            if (autoHide.IsChecked == true && !preferencesOpen && !mode.IsDropDownOpen)
                idleTimer.Start();
        }
        idleTimer.Tick += (_, _) =>
        {
            idleTimer.Stop();
            if (autoHide.IsChecked != true || preferencesOpen || mode.IsDropDownOpen) return;
            header.IsVisible = footer.IsVisible = false;
            layout.Margin = new Thickness(0);
            _waveform.Margin = _spectrum.Margin = new Thickness(0);
        };
        autoHide.IsCheckedChanged += (_, _) => ShowInterface();
        preferencesFlyout.Opened += (_, _) => { preferencesOpen = true; ShowInterface(); };
        preferencesFlyout.Closed += (_, _) => { preferencesOpen = false; ShowInterface(); };
        mode.DropDownClosed += (_, _) => ShowInterface();
        AddHandler(PointerMovedEvent, (_, _) => ShowInterface(), RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, _) => ShowInterface(), RoutingStrategies.Tunnel, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (preferencesOpen || mode.IsDropDownOpen || e.KeyModifiers != KeyModifiers.None) return;
            int count = mode.ItemCount;
            int current = mode.SelectedIndex;
            switch (e.Key)
            {
                case Key.Left:
                    if (count > 0) mode.SelectedIndex = (current + count - 1) % count;
                    break;
                case Key.Right:
                    if (count > 0) mode.SelectedIndex = (current + 1) % count;
                    break;
                case Key.Up:
                    _gain.Value = Math.Min(_gain.Maximum, _gain.Value + .5);
                    break;
                case Key.Down:
                    _gain.Value = Math.Max(_gain.Minimum, _gain.Value - .5);
                    break;
                case Key.Space:
                    if (count > 1) mode.SelectedIndex = (current + Random.Shared.Next(1, count)) % count;
                    break;
                default:
                    return;
            }
            e.Handled = true;
            ShowInterface();
        }, RoutingStrategies.Tunnel, true);
        Closed += (_, _) => idleTimer.Stop();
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
        lock (_sampleLock)
        {
            for (int i = 0; i < frame.Samples.Length; i += frame.Channels)
            {
                _ringLeft[_writeIndex] = frame.Samples[i];
                _ringRight[_writeIndex] = frame.Channels > 1 ? frame.Samples[i + 1] : frame.Samples[i];
                _writeIndex = (_writeIndex + 1) % _ringLeft.Length;
            }
        }
        Volatile.Write(ref _latest, new MeterReading(left, right,
            Math.Sqrt(squares / Math.Max(1, frame.Samples.Length)),
            frame.SampleRate, frame.Channels, Environment.TickCount64));
    }

    private void UpdateMeter()
    {
        var reading = Volatile.Read(ref _latest);
        var error = Volatile.Read(ref _error);
        bool active = error == null && reading != null && Environment.TickCount64 - reading.Timestamp < 250;
        if (active)
        {
            lock (_sampleLock)
            {
                for (int i = 0; i < _displayLeft.Length; i++)
                {
                    int index = (_writeIndex + i) % _ringLeft.Length;
                    _displayLeft[i] = _ringLeft[index];
                    _displayRight[i] = _ringRight[index];
                }
            }
        }
        else
        {
            Array.Clear(_displayLeft);
            Array.Clear(_displayRight);
            lock (_sampleLock)
            {
                // Recheck freshness under the lock before clearing stale history.
                var newest = Volatile.Read(ref _latest);
                if (newest == null || Environment.TickCount64 - newest.Timestamp >= 250)
                {
                    Array.Clear(_ringLeft);
                    Array.Clear(_ringRight);
                }
            }
        }
        if (_waveform.IsVisible)
            _waveform.SetSamples(_displayLeft, _displayRight, _gain.Value);
        if (_spectrum.IsVisible)
            _spectrum.SetSamples(_displayLeft, _displayRight, active ? reading!.Rate : 0, _gain.Value);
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
