# MicMuteIndicator

A tiny always-on-top badge that shows whether your VoiceMeeter mic strip is muted.
It reads the REAL mute state from VoiceMeeter (so the Ctrl+F10 shortcut, the mouse, a
macro button or a Stream Deck all show up identically) and draws a click-through,
per-pixel-transparent overlay that stays above other windows.

- Live:  a dark circle with a green mic
- Muted: a red circle with a slashed mic, softly pulsing

## Requirements

- Windows 10/11 with .NET Framework 4.x (included in Windows)
- VoiceMeeter (Standard, Banana or Potato) installed and running
- No other dependencies: MicMuteIndicator.exe runs on its own

## Run it

Double-click MicMuteIndicator.exe.

- The badge appears at the top centre of the primary screen.
- A round mic icon appears in the notification area (tray). Right-click for the menu,
  double-click to show/hide the badge.
- To see the muted look at any time, run MicMuteIndicator.exe --preview
  (or use the tray menu item "Preview muted look").
- Press Ctrl+F10, unmute in VoiceMeeter, or click the strip's mute button: the badge
  follows within about 40 ms.

## Tray menu

- Show indicator: toggle the badge (double-click the tray icon does the same)
- Display mode: "Always on screen" or "Only while muted" (which briefly confirms
  "MIC ON" after unmuting)
- Position: 9 screen anchors
- Size: 0.75x to 2x
- Preview muted look (3 s): shows the red state without touching your mic
- Start with Windows: adds/removes an HKCU Run entry
- Write log file: turns the diagnostic log on/off (same as Log=1/0 in the ini)
- Open config file / Reload config
- Exit

## Settings (MicMuteIndicator.ini)

- StripIndex (0): which mixer strip to watch. Potato: 0 = Stereo Input 1, 1-4 = the other
  hardware inputs, 5 = VAIO, 6 = AUX, 7 = VAIO3. Standard: 0-1 = Stereo Input 1/2, 2 = VAIO.
- Mode (always): "always", or "muted_only"
- Anchor (top-center): top-left, top-center, top-right, middle-left, center, middle-right,
  bottom-left, bottom-center, bottom-right
- OffsetX (0) / OffsetY (16): pixels to nudge the badge from that anchor
- Monitor (primary): "primary" or a zero-based screen index (0, 1, ...)
- Scale (1.0) / MatchDpi (1): size multiplier; MatchDpi=1 follows the monitor scaling
- PollMs (40): how often the mixer state is polled
- Pulse (1): breathing glow while muted
- UnmuteFlashMs (1500): how long "MIC ON" stays up after unmuting (muted_only mode)
- ShowWhenOffline (0): show a grey "NO VOICEMEETER" badge when VoiceMeeter is closed
- Log (0): write MicMuteIndicator.log next to the exe. Off by default; nothing is
  written (and no log file is created) unless you set Log=1 or tick "Write log file".
  Errors (e.g. an invalid StripIndex) are always logged, even when Log=0
- MutedText / LiveText / OfflineText: optional captions; empty (the default) gives an icon-only badge

Note: `;` starts a comment everywhere in the ini, including mid-line — everything from the
first `;` in a value is ignored, so caption text must not contain `;`.

## Behind the scenes

- Mute state comes from the VoiceMeeter Remote API (VBVMR_Login plus
  VBVMR_GetParameterFloat("Strip[n].Mute")) in
  C:\Program Files (x86)\VB\Voicemeeter\VoicemeeterRemote64.dll
- The overlay is a WS_EX_LAYERED + WS_EX_TRANSPARENT + WS_EX_NOACTIVATE +
  WS_EX_TOOLWINDOW window painted through UpdateLayeredWindow: it draws on top of other
  windows, never steals focus, ignores the mouse, and stays out of the taskbar and Alt+Tab.
- HWND_TOPMOST is re-asserted twice a second so the badge returns to the top if another
  application rearranges the z-order.

## Troubleshooting

- Badge says "NO VOICEMEETER": VoiceMeeter is not running (set ShowWhenOffline=0 to hide the
  badge then), or the Remote DLL lives in a non-standard folder.
- Nothing at all and no tray icon: turn logging on first (tray icon -> Write log file, or
  Log=1 in the ini), then reproduce the problem and read MicMuteIndicator.log next to the exe.
- Wrong strip: change StripIndex (e.g. 1) until the badge follows the right channel.
- Tray tooltip says the parameter was rejected: VoiceMeeter is running but the configured
  StripIndex does not exist in your edition — fix StripIndex in the ini (also in the log).
- Games: the badge sits above windowed and borderless-fullscreen games. True exclusive
  fullscreen takes over the display and no normal window can draw over it, so use
  "Borderless" or "Windowed Fullscreen" in the game's video settings.
- Only one instance runs at a time; starting it again shows a notice.

## Logging

Logging is optional and off by default: no log file is created or written until you
enable it, either with the tray menu item "Write log file" or with `Log=1` in the ini.
When enabled, mute-state changes and startup/shutdown events are appended to
`MicMuteIndicator.log` next to the executable. Errors are the exception: they are always
recorded to the log file, even when logging is off, and are shown in the tray icon's
tooltip, so configuration problems are never silently swallowed.

## Rebuilding

Run build.cmd. It compiles src\MicMuteIndicator.cs with the C# compiler that ships with
.NET Framework (%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe) and produces
MicMuteIndicator.exe.
