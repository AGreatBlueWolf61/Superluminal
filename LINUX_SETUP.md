# Superluminal on Ubuntu

The Linux backend captures a playback monitor or an individual active playback
stream on PulseAudio or PipeWire-Pulse, using `pactl` to discover sources and `parec` for
stereo 48 kHz float PCM. It uses the same sample pipeline, diagnostics, and
visualizer selection as Windows. It does not change audio routing or volume.
Only playback outputs and playback streams are offered; microphone inputs are not in the list.

## Install the development dependencies

On supported Ubuntu releases with .NET 10 in the Ubuntu package feed:

```bash
sudo apt update
sudo apt install -y git curl dotnet-sdk-10.0 pulseaudio-utils libx11-6 libice6 libsm6 libfontconfig1 libgl1
dotnet --version
pactl info
```

If .NET 10 is not available in your package feed, see the official
[Ubuntu installation instructions](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu-install)
for your release. Do not replace PipeWire with PulseAudio: the
`pulseaudio-utils` command-line clients work through PipeWire-Pulse.

Run Superluminal as your desktop user (not with sudo) so the application can
connect to the logged-in user's audio server.

## Clone and run

```bash
mkdir -p ~/Projects
cd ~/Projects
git clone --branch feature/audio-engine --recurse-submodules https://github.com/AGreatBlueWolf61/Superluminal.git
cd Superluminal
code .
dotnet run
```

For an existing checkout, use `git pull --ff-only origin feature/audio-engine`
and `git submodule update --init --recursive` instead of cloning again.

The native visualizers and meters can be tested without Node. The legacy and
Goom renderers additionally require Node.js 24 or newer on PATH. Install a
supported LTS version using the [official Node.js download instructions](https://nodejs.org/en/download),
then from the Superluminal directory:

```bash
node --version
npm --version
npm ci --prefix Visualizations/Modules
node Visualizations/Modules/legacy-catalog-worker.mjs "$PWD" --catalog >/dev/null
dotnet run
```

The catalog command is a quick check of the Node runtime and the pinned source
imports; it does not test GPU presentation. If legacy entries switch back to
the spectrum, read the renderer error in Preferences. When Node is managed by
nvm, run the app from the same VS Code integrated terminal where `node --version`
reports 24 or newer. Alternatively:

```bash
export SUPERLUMINAL_NODE="$(command -v node)"
dotnet run
```

## Check Linux audio

1. Play music in an application.
2. Start Superluminal and open Diagnostics; the stereo meters should react.
3. In Preferences, choose **System audio (default output)** or select
   **Selected playback output**, choose an output, then click **Apply audio source**.
4. With music playing, choose **Only selected application**, click **Refresh
   applications**, choose the program's playback stream, and click **Apply audio source**.
   Play another application's audio at the same time, then pause the selected
   stream: only the selected stream should drive the meters.
5. Try Stereo waveform, Frequency spectrum, then an OpenGL effect and a legacy effect.
6. Stop playback and confirm the meters return to silence. Close the window
   and confirm the recording stream has gone away.

The default output is resolved when capture starts or Apply is clicked.
If the output changes or disappears, reopen Preferences, refresh the outputs,
and apply the desired source. The backend does not intentionally fall back to
a microphone or a different sink.

For troubleshooting, share the output of these commands and the application's
status/error message:

```bash
lsb_release -ds
dotnet --version
pactl info
pactl list short sinks
pactl list short sources
pactl list short sink-inputs
node --version
```

Linux inclusion currently monitors **one playback stream**, rather than all
streams in a process tree. Start audio to make the stream discoverable; one
application can have several streams, and browser tabs can share one stream.
If the selected stream disappears or restarts, refresh and apply again.
All-audio-except-one-application mixing is still planned on Linux. To ignore
Discord for now, select your music player's stream. Windows retains its
existing process-tree include/exclude modes.

The new Linux capture path needs a live Ubuntu audio and graphical test.
