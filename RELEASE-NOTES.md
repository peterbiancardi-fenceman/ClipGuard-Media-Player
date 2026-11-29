**ClipGuard Media Player 1.2.1.** Download **ClipGuard Media Player Setup 1.2.1.exe** below and run it (no administrator rights needed). It installs over 1.2.0 and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

**New in 1.2.1**

- **Frame lock (smoother film playback):** films from the library are now timed to the display's refreshes. Before, each frame landed on whichever refresh came first, so small timing jitter could make frames hitch, most noticeably at 48 Hz. Now each frame is aimed at its own refresh, so motion stays even. On by default; Settings > Frame lock turns it off. The picture is about 11 ms later than before.

Video Processor needs an unencrypted HDMI signal.

Please report problems as [issues](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues), with what Settings > About copies and `crash.log` from `%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one.

Built from:
- engine: [unplugged-mpc-hc, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-mpc-hc/tree/clipguard-media-player)
- renderer: [unplugged-VideoRenderer, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-VideoRenderer/tree/clipguard-media-player)

Built on Unplugged's open-source engine and renderer (github.com/spedagadi), based on MPC-HC and MPC Video Renderer. RAVU-Zoom-AR by bjin and SSimDownscaler by igv (LGPL v3); JointBilateral and CfL by Artoriuz (MIT).
