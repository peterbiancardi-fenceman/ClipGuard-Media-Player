**ClipGuard Media Player 1.2.2.** Download **ClipGuard Media Player Setup 1.2.2.exe** below and run it (no administrator rights needed). It installs over 1.2.1 and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

**New in 1.2.2:** three fixes from Unplugged by spedagadi (github.com/spedagadi), brought into ClipGuard Media Player. Thanks to spedagadi.

- **10-bit on 10-bit displays** (Unplugged 2.3.0): 8-bit sources are now processed and sent at 10-bit when the display link is 10-bit (they were 8-bit throughout).
- **No flash when the ML grade turns on or off** (Unplugged 2.3.0): the first frame after the switch was drawn with reset settings.
- **Video Processor: no reload after a short HDMI dropout** (Unplugged 2.2.0): when the signal comes back in the same format, capture carries on instead of rebuilding.

Video Processor needs an unencrypted HDMI signal.

Please report problems as [issues](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues), with what Settings > About copies and `crash.log` from `%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one.

Built from:
- engine: [unplugged-mpc-hc, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-mpc-hc/tree/clipguard-media-player)
- renderer: [unplugged-VideoRenderer, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-VideoRenderer/tree/clipguard-media-player)

Built on Unplugged's open-source engine and renderer (github.com/spedagadi), based on MPC-HC and MPC Video Renderer. RAVU-Zoom-AR by bjin and SSimDownscaler by igv (LGPL v3); JointBilateral and CfL by Artoriuz (MIT).
