# Audio sources

Open Preferences > Audio source. System audio (default output) keeps the
previous behavior. On Windows 11 (and supported Windows Server builds), you
can also select Only selected application or All audio except selected
application, choose a running process, then Apply audio source.

To exclude a Discord call, run Discord, choose All audio except selected
application, choose the Discord root process (audio sessions are listed first),
and Apply. Test by playing music and then pausing it while someone speaks.
The diagnostics meters should respond to music, not the Discord process tree.

This is WASAPI process-tree loopback, not muting: nothing changes in the
audio sent to your speakers. Browser tabs sharing a process tree cannot be
individually filtered. If an application has independent process roots, select
the relevant one. If the target exits or restarts, capture stops; refresh and
apply again. Capture never silently switches back to system-wide capture.
The selection is session-only and System audio remains the startup default.
## Linux

Linux supports **System audio (default output)**, **Selected playback output**,
and **Only selected application**. For the application mode, begin playback in
the desired program, refresh applications, select its playback stream and Apply.
The stream is monitored directly with `parec --monitor-stream` rather than
recording the entire output device. No routing or volume changes are made.
Microphones are not offered. An application with several playback streams may
appear several times. Refresh and reapply when a stream is recreated.
Linux does not yet implement the Windows-style "all audio except" mode or
combine multiple selected streams; choose the music stream to leave Discord
out of the visualizer. See [Linux setup](LINUX_SETUP.md).

The NAudio 3.3 WasapiRecorderBuilder replaces the obsolete
WasapiLoopbackCapture for both device and application capture. All visualizers
use the same selected source, and pending frame callbacks from the old source
are ignored when switching.
