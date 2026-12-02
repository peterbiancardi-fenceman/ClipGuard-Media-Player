**ClipGuard Media Player 1.2.5.** Download **ClipGuard Media Player Setup 1.2.5.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

## Fix in 1.2.5
- Titan Noir Max Predictive: brightness flicker in white areas and on credits is fixed. A highlight setting (the keep-band) switched on and off with every small change in the predicted laser level; it is off again.

## Fixes in 1.2.4 (RIFE 48p)
- Turning RIFE on in the middle of a film (Up bar) no longer risks stutter until the next film.
- The extra frame queue RIFE uses is put back when RIFE is turned off.
- If RIFE keeps failing (for example after a driver problem), it turns itself off and says so in the log.

## RIFE 48p (test), new in 1.2.3

Real-time frame interpolation for 23.976 films: a new picture is made between each pair of frames, so motion is smoother than showing each frame twice. Works when playing files and with the Video Processor. Needs a powerful NVIDIA RTX GPU (tested on an RTX 4070).

**Setup (once)**
1. Download these 4 files from [vs-mlrt v15.16](https://github.com/AmusementClub/vs-mlrt/releases/tag/v15.16) (about 3.5 GB in total) and put them in one folder (Downloads is found by itself):
   - `vsmlrt-cuda.v15.16.7z.001`
   - `vsmlrt-cuda.v15.16.7z.002`
   - `VSTRT-Windows-x64.v15.16.7z`
   - `models.v15.16.7z`
2. Close the Media Player. Run **Set up RIFE.bat** from the ClipGuard Media Player folder (it asks for the folder if the files aren't in Downloads). It builds RIFE for your GPU; this takes a few minutes. Run it again if you change your GPU.
3. Windows: make a custom 3840 x 2160 47.952 Hz resolution in the NVIDIA Control Panel and use it. Leave Match frame rate **off**.
4. Use 10-bit output and keep Frame lock on.

**Strength**
- Settings > RIFE 48p: Off, then 10% to 100%.
- 20-30% is a good setting: it helps motion without the "soap opera" look. 100% is the smoothest.
- Also on the Up bar while a film plays.

**Good to know**
- RIFE adds GPU load on top of the upscaler. If playback stutters with RIFE on, choose a lighter upscaler (for example RAVU instead of Neural) or use a faster GPU. On an RTX 4070, Neural with RIFE was too much for 1080p sources; RAVU fit.
- Scene cuts are detected: at a cut the earlier frame is shown instead of a blend of two shots.
- Still areas such as titles and on-screen text keep the full-resolution picture.
- Sound is delayed automatically to match when playing files.
- Video Processor: needs an unencrypted HDMI signal. With RIFE on, set lip sync on your processor or receiver; the PC can't delay that sound.

Please report problems as [issues](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues), with what Settings > About copies and `crash.log` from `%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one.

Built from:
- engine: [unplugged-mpc-hc, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-mpc-hc/tree/clipguard-media-player)
- renderer: [unplugged-VideoRenderer, branch clipguard-media-player](https://github.com/peterbiancardi-fenceman/unplugged-VideoRenderer/tree/clipguard-media-player)

Credits: RIFE by hzwer (MIT license). The TensorRT and model files come from the vs-mlrt project; NVIDIA TensorRT is subject to NVIDIA's license. Built on Unplugged's open-source engine and renderer (github.com/spedagadi), based on MPC-HC and MPC Video Renderer. RAVU-Zoom-AR by bjin and SSimDownscaler by igv (LGPL v3); JointBilateral and CfL by Artoriuz (MIT).
