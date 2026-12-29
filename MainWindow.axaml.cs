using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Superluminal.Visualizations;
using Superluminal.Visualizations.Modules;
using Superluminal.Audio;

namespace Superluminal;

public partial class MainWindow : Window
{
    private IAudioCapture? _capture;
    private int _captureGeneration;
    private bool _closed;
    private bool _switchingAudio;
    private string _sourceLabel = "System audio (default output)";
    private readonly TextBlock _sourceStatus = new() { Text = "Current source: System audio (default output)", TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly ProgressBar _left = new() { Maximum = 100, Height = 20 };
    private readonly ProgressBar _right = new() { Maximum = 100, Height = 20 };
    private readonly TextBlock _status = new() { Text = "Waiting for audio...", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _format = new() { Text = "No samples yet" };
    private readonly SoftwareModuleView _softwareModule = new() { MinHeight = 160, IsVisible = false };
    private readonly GoomModule[] _goomModules = { new(0), new(1), new(2), new(3) };
    private readonly SoftwareModuleView[] _goomViews;
    private readonly SoftwareModuleView[] _galleryViews =
    {
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Battery)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Ambience)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Plenoptic)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.MusicalColors)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.BarsWaves)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Spikes)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Particle)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Alchemy3D)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Bubbles)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Ribbons)) { MinHeight = 160, IsVisible = false },
        new(new LegacyGalleryModule(LegacyGalleryModule.Style.Gigertron3D)) { MinHeight = 160, IsVisible = false }
    };
    private const int LegacyCatalogStart = 28;
    private readonly LegacyCatalogModule _legacyModule = new();
    private readonly SoftwareModuleView _legacyView;
    private readonly AlchemyStudioModule _alchemyStudioModule = new();
    private readonly SoftwareModuleView _alchemyStudio;
    private readonly SoftwareModuleView[] _kineticViews =
    {
        new(new KineticFieldModule(KineticFieldModule.Style.VectorBloom)) { MinHeight = 160, IsVisible = false },
        new(new KineticFieldModule(KineticFieldModule.Style.Maelstrom)) { MinHeight = 160, IsVisible = false },
        new(new KineticFieldModule(KineticFieldModule.Style.ChromaticTides)) { MinHeight = 160, IsVisible = false }
    };
    private readonly RefractionView _refraction = new() { MinHeight = 160, IsVisible = false };
    private readonly TransmutationView _transmutation = new() { MinHeight = 160, IsVisible = false };
    private readonly EventHorizonView _eventHorizon = new() { MinHeight = 160, IsVisible = false };
    private long _gpuSelectedAt;
    private string? _gpuError;
    private readonly SpectrumView _spectrum = new() { MinHeight = 160, IsVisible = false };
    private readonly WaveformView _waveform = new() { MinHeight = 160 };
    private readonly Slider _gain = new() { Minimum = 1, Maximum = 12, Value = 4, Width = 280 };
    private readonly object _sampleLock = new();
    private readonly float[] _ringLeft = new float[2048], _ringRight = new float[2048];
    private readonly float[] _displayLeft = new float[2048], _displayRight = new float[2048];
    private int _writeIndex;
    private MeterReading? _latest;
    private string? _error;
    private sealed record MeterReading(float Left, float Right, double Rms, int Rate, int Channels, long Timestamp);

    public MainWindow()
    {
        _legacyView = new SoftwareModuleView(_legacyModule, sampleCount: 2048) { MinHeight = 160, IsVisible = false };
        _alchemyStudio = new SoftwareModuleView(_alchemyStudioModule) { MinHeight = 160, IsVisible = false };
        _goomViews = Array.ConvertAll(_goomModules, module => new SoftwareModuleView(module) { MinHeight = 160, IsVisible = false });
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
            ItemsSource = new[] { "Stereo waveform", "Frequency spectrum", "Pulsar", "Horizon", "Nebula", "Event Horizon", "Transmutation", "Refraction", "Prism Weave", "Goom — 320 × 240", "Goom — 480 × 360", "Goom — 600 × 480", "Goom — 800 × 600", "Vector Bloom", "Maelstrom", "Chromatic Tides", "Alchemy Studio — Original", "Battery Studio — Ion Weave", "Ambience Studio — Liquid Light", "Plenoptic Studio — Optical Field", "Musical Colors Studio — Chromatic Mosaic", "Bars and Waves Studio — Stereo Matrix", "Spikes Studio — Solar Crown", "Particle Studio — Stardust", "3D Alchemy Studio — Torus Sculpture", "Bubbles Studio — Rising Glass", "Ribbons Studio — Helix Silk", "Gigertron Studio — Neon City" }.Concat(LegacyCatalog.Names).ToArray(),
            SelectedIndex = 0,
            MinWidth = 170
        };
        var visualizationError = new TextBlock
        {
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        var legend = new TextBlock { Text = "Cyan: L   Purple: R", VerticalAlignment = VerticalAlignment.Center };
        mode.SelectionChanged += (_, _) =>
        {
            _gpuError = null;
            _waveform.IsVisible = mode.SelectedIndex == 0;
            _eventHorizon.IsVisible = mode.SelectedIndex == 5;
            _transmutation.IsVisible = mode.SelectedIndex == 6;
            _refraction.IsVisible = mode.SelectedIndex == 7;
            _softwareModule.IsVisible = mode.SelectedIndex == 8;
            for (int i = 0; i < _goomViews.Length; i++)
            {
                bool selected = mode.SelectedIndex == 9 + i;
                _goomModules[i].SetEnabled(selected);
                _goomViews[i].IsVisible = selected;
            }
            for (int i = 0; i < _kineticViews.Length; i++)
                _kineticViews[i].IsVisible = mode.SelectedIndex == 13 + i;
            for (int i = 0; i < _galleryViews.Length; i++)
                _galleryViews[i].IsVisible = mode.SelectedIndex == 17 + i;
            bool legacySelected = mode.SelectedIndex >= LegacyCatalogStart;
            if (legacySelected)
            {
                _legacyView.ClearRenderError();
                _legacyModule.Select(mode.SelectedIndex - LegacyCatalogStart);
            }
            _legacyModule.SetEnabled(legacySelected);
            _legacyView.IsVisible = legacySelected;
            _alchemyStudioModule.SetEnabled(mode.SelectedIndex == 16);
            _alchemyStudio.IsVisible = mode.SelectedIndex == 16;
            if (_eventHorizon.IsVisible || _transmutation.IsVisible || _refraction.IsVisible || _softwareModule.IsVisible || mode.SelectedIndex >= 9) _gpuSelectedAt = Environment.TickCount64;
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
                5 => "Event Horizon — OpenGL shader",
                6 => "Transmutation — recursive fluid feedback",
                7 => "Refraction — high-resolution stereo feedback",
                8 => "Prism Weave — software module / GPU presentation",
                9 or 10 or 11 or 12 => "Goom — audio-reactive software renderer",
                13 => "Vector Bloom — kinetic geometric feedback",
                14 => "Maelstrom — spiraling light currents",
                15 => "Chromatic Tides — interwoven chromatic fields",
                16 => "Alchemy Studio — original effects on the reference scheduler",
                >= 17 and <= 27 => "Legacy gallery — original Superluminal design",
                >= LegacyCatalogStart => LegacyCatalog.Names[mode.SelectedIndex - LegacyCatalogStart],
                _ => "Cyan: L   Purple: R"
            };
        };
        var autoHide = new CheckBox { Content = "Auto-hide interface", IsChecked = false };
        var cycle = new CheckBox { Content = "Cycle visualizations automatically", IsChecked = false };
        var cycleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        cycleTimer.Tick += (_, _) =>
        {
            if (mode.ItemCount > 1 && !mode.IsDropDownOpen)
                mode.SelectedIndex = (mode.SelectedIndex + 1) % mode.ItemCount;
        };
        cycle.IsCheckedChanged += (_, _) =>
        {
            if (cycle.IsChecked == true) cycleTimer.Start();
            else cycleTimer.Stop();
        };
        var preferences = new Button { Content = "Preferences" };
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
                legend,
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
        Grid.SetRow(_eventHorizon, 1);
        Grid.SetRow(_transmutation, 1);
        Grid.SetRow(_refraction, 1);
        Grid.SetRow(_softwareModule, 1);
        _softwareModule.Margin = new Thickness(0, 14);
        _refraction.Margin = new Thickness(0, 14);
        _transmutation.Margin = new Thickness(0, 14);
        _eventHorizon.Margin = new Thickness(0, 14);
        layout.Children.Add(header);
        layout.Children.Add(_waveform);
        layout.Children.Add(_spectrum);
        layout.Children.Add(_eventHorizon);
        layout.Children.Add(_transmutation);
        layout.Children.Add(_refraction);
        layout.Children.Add(_softwareModule);
        foreach (var view in _goomViews)
        {
            Grid.SetRow(view, 1);
            view.Margin = new Thickness(0, 14);
            layout.Children.Add(view);
        }
        foreach (var view in _kineticViews)
        {
            Grid.SetRow(view, 1);
            view.Margin = new Thickness(0, 14);
            layout.Children.Add(view);
        }
        Grid.SetRow(_alchemyStudio, 1);
        _alchemyStudio.Margin = new Thickness(0, 14);
        layout.Children.Add(_alchemyStudio);
        foreach (var view in _galleryViews)
        {
            Grid.SetRow(view, 1);
            view.Margin = new Thickness(0, 14);
            layout.Children.Add(view);
        }
        Grid.SetRow(_legacyView, 1);
        _legacyView.Margin = new Thickness(0, 14);
        layout.Children.Add(_legacyView);
        layout.Children.Add(footer);
        Content = layout;

        var idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        Window? preferencesWindow = null;
        bool preferencesOpen = false;
        void ShowInterface()
        {
            header.IsVisible = footer.IsVisible = true;
            layout.Margin = new Thickness(24);
            _softwareModule.Margin = _refraction.Margin = _transmutation.Margin = _eventHorizon.Margin = _waveform.Margin = _spectrum.Margin = new Thickness(0, 14);
            foreach (var view in _goomViews) view.Margin = new Thickness(0, 14);
            foreach (var view in _kineticViews) view.Margin = new Thickness(0, 14);
            _alchemyStudio.Margin = _legacyView.Margin = new Thickness(0, 14);
            foreach (var view in _galleryViews) view.Margin = new Thickness(0, 14);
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
            _softwareModule.Margin = _refraction.Margin = _transmutation.Margin = _eventHorizon.Margin = _waveform.Margin = _spectrum.Margin = new Thickness(0);
            foreach (var view in _goomViews) view.Margin = new Thickness(0);
            foreach (var view in _kineticViews) view.Margin = new Thickness(0);
            _alchemyStudio.Margin = _legacyView.Margin = new Thickness(0);
            foreach (var view in _galleryViews) view.Margin = new Thickness(0);
        };
        autoHide.IsCheckedChanged += (_, _) => ShowInterface();
        var sensitivityValue = new TextBlock { Text = $"Sensitivity: {_gain.Value:0.0}×" };
        _gain.ValueChanged += (_, _) => sensitivityValue.Text = $"Sensitivity: {_gain.Value:0.0}×";
        bool linux = OperatingSystem.IsLinux();
        bool refreshingSources = false;
        var sourceMode = new ComboBox
        {
            ItemsSource = linux
                ? new[] { "System audio (default output)", "Selected playback output", "Only selected application" }
                : new[] { "System audio (default output)", "Only selected application", "All audio except selected application" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var applications = new ComboBox { PlaceholderText = linux ? "Select a playback output" : "Select an application", HorizontalAlignment = HorizontalAlignment.Stretch };
        var refreshApps = new Button { Content = linux ? "Refresh outputs" : "Refresh applications" };
        var applyAudio = new Button { Content = "Apply audio source" };
        var sourceHint = new TextBlock
        {
            Text = "",
            TextWrapping = TextWrapping.Wrap
        };
        void UpdateAudioControls()
        {
            bool windows = OperatingSystem.IsWindows();
            bool filtering = windows && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
            bool selectable = linux || filtering;
            sourceMode.IsEnabled = (linux || windows) && !_switchingAudio && !refreshingSources;
            applications.IsEnabled = refreshApps.IsEnabled = selectable && sourceMode.SelectedIndex > 0 &&
                !_switchingAudio && !refreshingSources;
            bool linuxStream = linux && sourceMode.SelectedIndex == 2;
            applications.PlaceholderText = linux && !linuxStream ? "Select a playback output" : "Select an application";
            refreshApps.Content = linux && !linuxStream ? "Refresh outputs" : "Refresh applications";
            bool selectionReady = linux
                ? (linuxStream ? applications.SelectedItem is LinuxAudioStream : applications.SelectedItem is LinuxAudioOutput)
                : applications.SelectedItem is AudioApplication;
            applyAudio.IsEnabled = (linux || windows) && !_switchingAudio && !refreshingSources &&
                (sourceMode.SelectedIndex == 0 || (selectable && selectionReady));
            sourceHint.Text = linux
                ? (linuxStream
                    ? "Play audio in the program, refresh applications, select its playback stream and Apply. Only that stream is monitored; refresh and reapply if it restarts."
                    : "Captures a playback monitor via PipeWire/PulseAudio, not the microphone. Reapply after changing outputs.")
                : !windows ? "Audio capture is not supported on this platform." :
                !filtering ? "Application filtering requires Windows 11 or Windows Server build 20348+." :
                "Select an application and Apply. Audio sessions are listed first. Filtering covers its process tree, not individual browser tabs.";
        }
        async Task RefreshSourcesAsync()
        {
            if (refreshingSources || _switchingAudio) return;
            refreshingSources = true;
            UpdateAudioControls();
            string? refreshError = null;
            try
            {
                if (OperatingSystem.IsLinux())
                {
                    if (sourceMode.SelectedIndex == 2)
                    {
                        var previous = applications.SelectedItem as LinuxAudioStream;
                        var list = await LinuxAudioOutputs.ListStreamsAsync();
                        if (_closed) return;
                        applications.ItemsSource = list;
                        applications.SelectedItem = previous == null ? null : list.FirstOrDefault(previous.SameStream);
                        if (list.Length == 0) refreshError = "No active playback streams. Start music in the desired program and refresh applications.";
                    }
                    else
                    {
                        var previous = applications.SelectedItem as LinuxAudioOutput;
                        var list = await LinuxAudioOutputs.ListAsync();
                        if (_closed) return;
                        applications.ItemsSource = list;
                        applications.SelectedItem = previous == null ? null : list.FirstOrDefault(o => o.SinkName == previous.SinkName);
                        if (list.Length == 0) refreshError = "No playback outputs found.";
                    }
                }
                else if (OperatingSystem.IsWindows())
                {
                    var previous = applications.SelectedItem as AudioApplication;
                    var list = WindowsAudioApplications.List();
                    applications.ItemsSource = list;
                    applications.SelectedItem = previous == null ? null : list.FirstOrDefault(a =>
                        a.ProcessId == previous.ProcessId && a.StartTimeUtc == previous.StartTimeUtc);
                    if (list.Length == 0) refreshError = "No running applications found.";
                }
            }
            catch (Exception ex)
            {
                applications.ItemsSource = Array.Empty<object>();
                applications.SelectedIndex = -1;
                refreshError = "Could not refresh sources: " + ex.Message;
            }
            finally
            {
                refreshingSources = false;
                UpdateAudioControls();
                if (refreshError != null) sourceHint.Text = refreshError;
            }
        }
        sourceMode.SelectionChanged += async (_, _) =>
        {
            UpdateAudioControls();
            if (sourceMode.SelectedIndex > 0 && (linux || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)))
                await RefreshSourcesAsync();
        };
        applications.SelectionChanged += (_, _) => UpdateAudioControls();
        refreshApps.Click += async (_, _) => await RefreshSourcesAsync();
        applyAudio.Click += async (_, _) =>
        {
            if (_switchingAudio || refreshingSources || sourceMode.SelectedIndex < 0) return;
            var selectedMode = linux
                ? sourceMode.SelectedIndex switch
                {
                    1 => AudioSourceMode.OutputDevice,
                    2 => AudioSourceMode.OnlyApplication,
                    _ => AudioSourceMode.System
                }
                : (AudioSourceMode)sourceMode.SelectedIndex;
            var selectedApp = applications.SelectedItem as AudioApplication;
            var selectedOutput = applications.SelectedItem as LinuxAudioOutput;
            var selectedStream = applications.SelectedItem as LinuxAudioStream;
            if (selectedMode == AudioSourceMode.OutputDevice && selectedOutput == null) return;
            if (selectedMode == AudioSourceMode.OnlyApplication && (linux ? selectedStream == null : selectedApp == null)) return;
            if (selectedMode == AudioSourceMode.ExcludeApplication && selectedApp == null) return;
            _switchingAudio = true;
            UpdateAudioControls();
            try { await StartCaptureAsync(selectedMode, selectedApp, selectedOutput, selectedStream); }
            finally { _switchingAudio = false; UpdateAudioControls(); }
        };
        UpdateAudioControls();
        var settingsPanel = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Audio source", FontWeight = FontWeight.SemiBold },
                sourceMode,
                applications,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { refreshApps, applyAudio } },
                _sourceStatus,
                sourceHint,
                new Separator(),
                new TextBlock { Text = "Visualization", FontWeight = FontWeight.SemiBold },
                mode,
                visualizationError,
                cycle,
                new TextBlock { Text = "Changes preset every 30 seconds." },
                sensitivityValue,
                _gain,
                autoHide,
                new TextBlock { Text = "Hide interface after 3 seconds. Move the mouse to restore it.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "F: Enter fullscreen  •  Esc: Exit fullscreen", TextWrapping = TextWrapping.Wrap }
            }
        };
        preferences.Click += (_, _) =>
        {
            if (preferencesWindow != null)
            {
                preferencesWindow.Activate();
                return;
            }
            var popup = new Window
            {
                Title = "Superluminal Preferences",
                Width = 560,
                Height = 680,
                MinWidth = 360,
                MinHeight = 380,
                Background = Brush.Parse("#101827"),
                Foreground = Brush.Parse("#E5EEF8"),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new ScrollViewer { Content = settingsPanel }
            };
            preferencesWindow = popup;
            preferencesOpen = true;
            ShowInterface();
            popup.Closed += (_, _) =>
            {
                if (popup.Content is ScrollViewer scroll) scroll.Content = null;
                popup.Content = null;
                preferencesWindow = null;
                preferencesOpen = false;
                ShowInterface();
            };
            popup.Show(this);
        };
        mode.DropDownClosed += (_, _) => ShowInterface();
        AddHandler(PointerMovedEvent, (_, _) => ShowInterface(), RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, _) => ShowInterface(), RoutingStrategies.Tunnel, true);
        var previousWindowState = WindowState.Normal;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None) return;
            if (e.Key == Key.F && WindowState != WindowState.FullScreen)
            {
                previousWindowState = WindowState;
                WindowState = WindowState.FullScreen;
            }
            else if (e.Key == Key.Escape && WindowState == WindowState.FullScreen)
            {
                WindowState = previousWindowState;
            }
            else return;
            e.Handled = true;
            ShowInterface();
        }, RoutingStrategies.Tunnel, true);
        Closed += (_, _) =>
        {
            idleTimer.Stop();
            cycleTimer.Stop();
        };
        _timer.Tick += (_, _) =>
        {
            UpdateMeter();
            for (int i = 0; i < _goomViews.Length; i++)
            {
                var view = _goomViews[i];
                if (!view.IsVisible) continue;
                if (view.ShaderError != null ||
                    ((!view.HasRendered || !_goomModules[i].HasFrame) && Environment.TickCount64 - _gpuSelectedAt > 10000))
                {
                    string error = view.ShaderError ?? "No frame received from Goom or OpenGL. Check Node.js and the Git submodule.";
                    mode.SelectedIndex = 1;
                    _gpuError = "Goom unavailable: " + error;
                    _status.Text = _gpuError;
                    break;
                }
            }
            if (_alchemyStudio.IsVisible &&
                (_alchemyStudio.ShaderError != null ||
                ((!_alchemyStudio.HasRendered || !_alchemyStudioModule.HasFrame) && Environment.TickCount64 - _gpuSelectedAt > 15000)))
            {
                string error = _alchemyStudio.ShaderError ?? "No frame received. Check Node.js and npm setup.";
                mode.SelectedIndex = 1;
                _gpuError = "Alchemy Studio unavailable: " + error;
                _status.Text = _gpuError;
            }
            if (_legacyView.IsVisible &&
                (_legacyView.ShaderError != null ||
                 ((!_legacyView.HasRendered || !_legacyModule.HasFrame) && Environment.TickCount64 - _gpuSelectedAt > 45000)))
            {
                string error = _legacyView.ShaderError ?? "No frame received. Check Node.js, npm setup and the pinned submodule.";
                string preset = LegacyCatalog.Names[mode.SelectedIndex - LegacyCatalogStart];
                mode.SelectedIndex = 1;
                _gpuError = preset + " unavailable: " + error;
                _status.Text = _gpuError;
            }
            foreach (var view in _galleryViews)
            {
                if (!view.IsVisible) continue;
                if (view.ShaderError != null ||
                    (!view.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000))
                {
                    string error = view.ShaderError ?? "OpenGL context did not initialize";
                    mode.SelectedIndex = 1;
                    _gpuError = "Legacy gallery unavailable: " + error;
                    _status.Text = _gpuError;
                    break;
                }
            }
            foreach (var view in _kineticViews)
            {
                if (!view.IsVisible) continue;
                if (view.ShaderError != null ||
                    (!view.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000))
                {
                    string error = view.ShaderError ?? "OpenGL context did not initialize";
                    mode.SelectedIndex = 1;
                    _gpuError = "Kinetic visualization unavailable: " + error;
                    _status.Text = _gpuError;
                    break;
                }
            }
            if (_softwareModule.IsVisible &&
                (_softwareModule.ShaderError != null ||
                 (!_softwareModule.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000)))
            {
                string error = _softwareModule.ShaderError ?? "OpenGL context did not initialize";
                mode.SelectedIndex = 1;
                _gpuError = "Prism Weave unavailable: " + error;
                _status.Text = _gpuError;
            }
            if (_refraction.IsVisible &&
                (_refraction.ShaderError != null ||
                 (!_refraction.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000)))
            {
                string error = _refraction.ShaderError ?? "OpenGL context did not initialize";
                mode.SelectedIndex = 1;
                _gpuError = "Refraction unavailable: " + error;
                _status.Text = _gpuError;
            }
            if (_transmutation.IsVisible &&
                (_transmutation.ShaderError != null ||
                 (!_transmutation.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000)))
            {
                string error = _transmutation.ShaderError ?? "OpenGL context did not initialize";
                mode.SelectedIndex = 1;
                _gpuError = "Transmutation unavailable: " + error;
                _status.Text = _gpuError;
            }
            if (_eventHorizon.IsVisible &&
                (_eventHorizon.ShaderError != null ||
                 (!_eventHorizon.HasRendered && Environment.TickCount64 - _gpuSelectedAt > 5000)))
            {
                string error = _eventHorizon.ShaderError ?? "OpenGL context did not initialize";
                mode.SelectedIndex = 1;
                _gpuError = "Event Horizon unavailable: " + error;
                _status.Text = _gpuError;
            }
            visualizationError.Text = _gpuError ?? "";
            visualizationError.IsVisible = _gpuError != null;
        };
        Opened += async (_, _) =>
        {
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                _status.Text = "System audio capture is not supported on this platform.";
                return;
            }
            _timer.Start();
            _switchingAudio = true;
            UpdateAudioControls();
            try { await StartCaptureAsync(AudioSourceMode.System, null); }
            finally { _switchingAudio = false; UpdateAudioControls(); }
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            foreach (var module in _goomModules) module.Dispose();
            _alchemyStudioModule.Dispose();
            _legacyModule.Dispose();
            _closed = true;
            StopCapture();
        };
    }

    private void StopCapture()
    {
        lock (_sampleLock)
        {
            _captureGeneration++;
            Array.Clear(_ringLeft);
            Array.Clear(_ringRight);
            _writeIndex = 0;
            Volatile.Write(ref _latest, null);
        }
        Array.Clear(_displayLeft);
        Array.Clear(_displayRight);
        var old = _capture;
        _capture = null;
        try { old?.Dispose(); }
        catch (Exception ex) { Volatile.Write(ref _error, "Could not close the previous audio source: " + ex.Message); }
    }

    private async Task StartCaptureAsync(AudioSourceMode mode, AudioApplication? application, LinuxAudioOutput? output = null, LinuxAudioStream? stream = null)
    {
        if ((!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) || _closed) return;
        StopCapture();
        int generation = _captureGeneration;
        _sourceLabel = mode switch
        {
            AudioSourceMode.OnlyApplication => "Only " + (stream?.ToString() ?? application?.Name),
            AudioSourceMode.ExcludeApplication => "Everything except " + application?.Name,
            AudioSourceMode.OutputDevice => output?.Description ?? "Selected playback output",
            _ => "System audio (default output)"
        };
        Volatile.Write(ref _error, "Switching audio source...");
        _sourceStatus.Text = "Connecting: " + _sourceLabel;
        try
        {
            IAudioCapture capture;
            if (OperatingSystem.IsWindows())
                capture = await WindowsAudioCapture.CreateAsync(mode, application);
            else if (OperatingSystem.IsLinux())
            {
                if (mode == AudioSourceMode.ExcludeApplication)
                    throw new PlatformNotSupportedException("Linux exclusion mode is not available yet. Select the desired playback stream instead.");
                if (mode == AudioSourceMode.OnlyApplication && stream == null)
                    throw new InvalidOperationException("Choose an active playback stream.");
                var linuxCapture = await LinuxAudioCapture.CreateAsync(
                    mode == AudioSourceMode.OutputDevice ? output : null,
                    mode == AudioSourceMode.OnlyApplication ? stream : null);
                capture = linuxCapture;
                _sourceLabel = linuxCapture.TargetStream is LinuxAudioStream target
                    ? "Only " + target : linuxCapture.Output.Description;
            }
            else throw new PlatformNotSupportedException();
            if (_closed || generation != _captureGeneration) { capture.Dispose(); return; }
            _capture = capture;
            capture.SamplesAvailable += frame => OnSamples(frame, generation);
            capture.Stopped += error =>
            {
                lock (_sampleLock)
                {
                    if (generation == _captureGeneration)
                        Volatile.Write(ref _error, error?.Message ?? "Audio capture stopped.");
                }
            };
            Volatile.Write(ref _error, null);
            capture.Start();
            _sourceStatus.Text = "Current source: " + _sourceLabel;
        }
        catch (Exception ex)
        {
            if (_closed || generation != _captureGeneration) return;
            StopCapture();
            Volatile.Write(ref _error, "Audio source unavailable: " + ex.Message);
            _sourceStatus.Text = "Capture stopped — select a source and Apply.";
        }
    }

    private void OnSamples(AudioFrame frame, int generation)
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
            if (generation != _captureGeneration) return;
            for (int i = 0; i < frame.Samples.Length; i += frame.Channels)
            {
                _ringLeft[_writeIndex] = frame.Samples[i];
                _ringRight[_writeIndex] = frame.Channels > 1 ? frame.Samples[i + 1] : frame.Samples[i];
                _writeIndex = (_writeIndex + 1) % _ringLeft.Length;
            }
            Volatile.Write(ref _latest, new MeterReading(left, right,
                Math.Sqrt(squares / Math.Max(1, frame.Samples.Length)),
                frame.SampleRate, frame.Channels, Environment.TickCount64));
        }
    }

    private void UpdateMeter()
    {
        if (OperatingSystem.IsWindows() && _capture is WindowsAudioCapture windows && !windows.TargetAlive)
        {
            StopCapture();
            Volatile.Write(ref _error, "Selected application exited. Refresh applications and Apply again.");
            _sourceStatus.Text = "Capture stopped — selected application exited.";
        }
        var error = Volatile.Read(ref _error);
        if (error != null && _capture != null && !_switchingAudio)
        {
            StopCapture();
            _sourceStatus.Text = "Capture stopped — select a source and Apply.";
        }
        var reading = Volatile.Read(ref _latest);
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
        if (_spectrum.IsVisible || _eventHorizon.IsVisible || _transmutation.IsVisible || _refraction.IsVisible || _softwareModule.IsVisible || Array.Exists(_kineticViews, view => view.IsVisible) || Array.Exists(_galleryViews, view => view.IsVisible))
            _spectrum.SetSamples(_displayLeft, _displayRight, active ? reading!.Rate : 0, _gain.Value);
        if (_eventHorizon.IsVisible)
        {
            var energy = _spectrum.GetEnergy();
            _eventHorizon.SetEnergy(energy.Bass, energy.Mid, energy.Treble);
        }
        if (_transmutation.IsVisible)
        {
            var energy = _spectrum.GetEnergy();
            _transmutation.SetWaveform(_displayLeft, _displayRight, _gain.Value);
            _transmutation.SetEnergy(energy.Bass, energy.Mid, energy.Treble);
        }
        if (_refraction.IsVisible)
        {
            var energy = _spectrum.GetEnergy();
            _refraction.SetWaveform(_displayLeft, _displayRight, _gain.Value);
            _refraction.SetEnergy(energy.Bass, energy.Mid, energy.Treble);
        }
        if (_softwareModule.IsVisible)
        {
            var energy = _spectrum.GetEnergy();
            _softwareModule.SetAudio(_displayLeft, _displayRight, _gain.Value,
                energy.Bass, energy.Mid, energy.Treble);
        }
        foreach (var view in _kineticViews)
        {
            if (!view.IsVisible) continue;
            var energy = _spectrum.GetEnergy();
            view.SetAudio(_displayLeft, _displayRight, _gain.Value, energy.Bass, energy.Mid, energy.Treble);
        }
        foreach (var view in _galleryViews)
        {
            if (!view.IsVisible) continue;
            var energy = _spectrum.GetEnergy();
            view.SetAudio(_displayLeft, _displayRight, _gain.Value, energy.Bass, energy.Mid, energy.Treble);
        }
        if (_legacyView.IsVisible)
        {
            _legacyModule.SetSampleRate(reading?.Rate ?? 48000);
            _legacyView.SetAudio(_displayLeft, _displayRight, _gain.Value, 0, 0, 0);
        }
        if (_alchemyStudio.IsVisible)
            _alchemyStudio.SetAudio(_displayLeft, _displayRight, _gain.Value, 0, 0, 0);
        foreach (var view in _goomViews)
            if (view.IsVisible)
                view.SetAudio(_displayLeft, _displayRight, _gain.Value, 0, 0, 0);
        _left.Value = active ? reading!.Left * 100 : 0;
        _right.Value = active ? reading!.Right * 100 : 0;
        if (reading != null)
        {
            double rms = active ? reading.Rms : 0;
            _format.Text = $"{reading.Rate:N0} Hz | {reading.Channels} channel(s) | RMS: {rms:P1}";
        }
        _status.Text = error ?? _gpuError ?? (active ? "Receiving: " + _sourceLabel : "Waiting for audio — " + _sourceLabel);
    }
}

