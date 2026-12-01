ClipGuard Media Player
======================

A home theater player for Windows, made for projectors with dynamic laser dimming:
films and TV shows from your Plex server, and a capture card's HDMI input (Video
Processor), with ClipGuard and the picture settings.

The full guide, updates and problem reports:
https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player

Keys: Arrows / Enter move and select, Esc or Backspace back, F4 Video Processor (in
the library) or back to the library (while watching), F6 ClipGuard's banner, F7
ClipGuard menu, F5 calibration LUT off / on, A sound and subtitles, I the film's bar
or info, Down ClipBee while watching (Left / Right change it), Alt+F4 (or Power >
Close) close the player.

RIFE 48p (test): smoother motion for 23.976 films on an NVIDIA RTX GPU. Run "Set up
RIFE.bat" once after downloading the 4 vs-mlrt v15.16 files (see the guide on GitHub),
use a custom 3840 x 2160 47.952 Hz mode with Match frame rate off, then Settings >
RIFE 48p (20-30% is a good start). Up changes it while watching.

Mouse: point to select, click to open, right-click back, the wheel moves up and down.
While watching, a click is Play / Pause and a right-click is back.

Video Processor needs an unencrypted HDMI signal. ClipGuard Media Player does not
decrypt, remove or bypass HDCP or any other copy protection, and it cannot record or
save the video it shows.

Settings and logs: %LOCALAPPDATA%\ClipGuard. If the player closes or misbehaves,
crash.log in %LOCALAPPDATA%\ClipGuard\MediaPlayer has the details: attach it to an
issue on GitHub, with what Settings > About copies.

Built on Unplugged's open-source engine and renderer (github.com/spedagadi), based
on MPC-HC and MPC Video Renderer. Licences: LICENSE.txt and the licenses folder.
No telemetry. No warranty (GPL v3).
