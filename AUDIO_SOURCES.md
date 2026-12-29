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
Linux supports default playback-output monitoring and selecting a specific playback output.
See [Linux setup](LINUX_SETUP.md). Application inclusion/exclusion remains Windows-only for now.

The NAudio 3.3 WasapiRecorderBuilder replaces the obsolete
WasapiLoopbackCapture for both device and application capture. All visualizers
use the same selected source, and pending frame callbacks from the old source
are ignored when switching.
