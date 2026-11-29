**ClipGuard Media Player 1.2.0.** Download **ClipGuard Media Player Setup 1.2.0.exe** below and run it (no administrator rights needed). It installs over 1.1.0 and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

**New in 1.2.0**

- **48 Hz for films:** 23.976 films and Video Processor can play at 47.952 Hz, with each frame shown twice, for smoother playback with fewer skipped frames. Settings > 48 Hz for films runs a 15-second test, and OK keeps it. Needs an NVIDIA graphics card and a projector that accepts 48 Hz.
- **Low latency:** Video Processor now catches up if it falls a frame behind, instead of staying behind.
- **Info banner (F6):** moves onto the picture once a letterboxed film starts.
- **Library:** covers have depth, with a shadow, and the selected cover comes forward.
- **Settings:** long lists scroll, and the help text no longer gets cut off.

Video Processor needs an unencrypted HDMI signal.

Please report problems as [issues](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues), with what Settings > About copies and `crash.log` from `%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one.

Built from:
- engine: [unplugged-mpc-hc, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-mpc-hc/tree/clipguard-media-player)
- renderer: [unplugged-VideoRenderer, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-VideoRenderer/tree/clipguard-media-player)

Built on Unplugged's open-source engine and renderer (github.com/spedagadi), based on MPC-HC and MPC Video Renderer. RAVU-Zoom-AR by bjin and SSimDownscaler by igv (LGPL v3); JointBilateral and CfL by Artoriuz (MIT).
