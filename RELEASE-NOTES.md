**ClipGuard Media Player 1.12.0.** Download **ClipGuard Media Player Setup 1.12.0.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

## New in 1.12.0

**A new look**
- Home, Movies and TV Shows: a panel at the top stays in place and shows the chosen title (backdrop, title, year, running time, time left, summary). Only the covers under it move.
- An **A to Z strip** on Movies and TV Shows: Up from the covers, Left / Right to pick a letter, Down or OK to go back to the covers.
- Menus: a new theme (Slate), the Inter font, rounded rows, smoother text. Settings › Theme changes the theme back.
- Info banner: a rounded bar with pill badges and plain headings.

**Menus reorganised** (nothing renamed or removed)
- ClipGuard's settings moved into **Picture**, as the sections **ClipGuard** and **Guard & Hot spot**. The ClipGuard tab is gone.
- "Display & Output" is split into **Laser off on black**, **DBLE (TITAN)**, **Motion & Frame Rate**, **Output** and **Tests & Info**.
- Picture lists its sections down the left, with the chosen section's settings on the right.

**DBLE only in dark scenes (XGIMI TITAN, test)**
The player keeps the TITAN's DBLE on only in dark scenes and switches it off everywhere else, where DBLE only gets in the way.
1. Set up as for DBLE off at cuts (below): the TITAN connection, DBLE on High, Projector = Titan Noir Max DBLE High (Predictive), Look-ahead on.
2. Picture › DBLE (TITAN): **DBLE only in dark scenes (TITAN) = On**.
3. **Dark scene below** (default **120**): the banner shows a live **DBLE level** (0 to 255). Under this value DBLE is on; at or over it DBLE is off. To tune it, read DBLE level in scenes you call really dark and in scenes you do not, and set the value between them.
- DBLE goes off after 3 seconds of a brighter scene and comes back about 1 second into a dark one.
- The banner shows DBLE on / off, and "ClipGuard idle (DBLE off)" while DBLE is off.
- Off by default. Media Player only, TITAN only. Tested on a TITAN Noir Max on Lumen OS, DBLE High, by eye, at 24p.
- Full instructions: README, "DBLE only in dark scenes".

## Also new since 1.10.1 (1.11.0, not announced separately): DBLE off at cuts (XGIMI TITAN, test)

With DBLE on High, a cut from a dark shot to a bright one clips the bright shot's highlights for about a second, until DBLE has brought the laser back up. The player now sees such a cut coming, switches the TITAN's DBLE off just before it and back on once the bright shot is running. Everywhere else DBLE stays on.

**How to use it**
1. Connect the player to the TITAN as for laser off on black (README, steps 1 and 2: ADB over network on, Laser projector: TITAN).
2. Projector: DBLE on **High**.
3. Picture › ClipGuard: **Projector = Titan Noir Max DBLE High (Predictive)** and **Look-ahead (Media Player) = Ultra High Performance**.
4. Picture › DBLE (TITAN): **DBLE off at cuts (TITAN) = On**.

**Settings**
- **DBLE off early by:** default **22 frames**, the most the look-ahead allows. Lower it only if the dark shot lifts before the cut.
- **DBLE back on after:** default **32 frames** (1.3 s at 24p). Raise it if the picture dips when DBLE comes back.

**Good to know**
- Off by default. Media Player only (not the Video Processor), TITAN only.
- The banner shows **DBLE off (cut)** while DBLE is off. DBLE goes back on for pause, menus, seeking, stop and when the player closes.
- Keep the projector's own menus closed while checking: any on-screen display on the TITAN turns DBLE off by itself.
- Tested on a TITAN Noir Max running Lumen OS, DBLE High, by eye, at 24p. Stock firmware, DBLE Low and other frame rates: not yet tested.
- Full instructions: README, "DBLE off at cuts".

## New in 1.10.1: a much better laser switch for the Valerion

1.10.0 switched the Valerion's light with its Audio Only function. We have since found the Valerion's direct laser switch (the projector's own laser screen on/off, reached through its video service), and 1.10.1 uses it instead:

- **5 to 15 times faster.** The projector answers in about 35-155 ms, against 270-360 ms (off) and 580-710 ms (on) with Audio Only. Audio Only also waited about 0.2 s on purpose before turning the light off.
- **No side effects.** Audio Only turned VRR, motion clearness and game mode off and back on with every switch; the direct switch doesn't touch them.
- **Short blacks look clean.** With Audio Only, short blacks between shots (under about 1 s) could blink; with the direct switch they switch like on the TITAN.
- **The TITAN's defaults now work on the Valerion too:** Laser on early by 12 frames, Laser off timing 0, Shortest black 0.3 s. If you changed the Valerion's values for 1.10.0, set them back to these to start.
- Each switch is sent a second time 0.3 s later, because the projector ignores a command while the laser is still switching. A repeat in the same state does nothing.
- Tested on a VisionMaster Max (Android 12, build 00.00.00.166), by eye: off and on every time, fully dark, and short blacks clean. Other Valerion models and firmware: not yet tested.

## New in 1.10.0: laser off on black for the Valerion (test)

- **Valerion VisionMaster Max** support. New row **Laser projector: TITAN / Valerion** in Picture › Display & Output. The Valerion's light is switched through its own Audio Only function over the network (ADB).
- **Finds the projector by itself.** Choosing the projector searches the network for that model; at each start the remembered address is checked and searched again if it changed. A fixed address can still be set in clipguard.ini (`TitanAdbIp` / `ValerionAdbIp`).
- **Timing kept per projector:** Laser on early by and both Laser off timing rows. The on/off switches and Shortest black are shared.
- **Valerion setup:** Settings › Device Preferences › About, press OK on Build 7 times, then Developer options › USB debugging on.
- **Tested** on a VisionMaster Max (Android 12, build 00.00.00.166), by eye: the light goes off and back on every time. **Not tuned yet:** the Valerion starts at the TITAN's defaults (on 12 frames early, off 0, Video Processor off 1 frame late). Please report how it looks.
- Good to know: the Valerion's Audio Only waits about 0.2 s on its own before the light goes off, and turns VRR and motion clearness off while the light is off (back on with the light).

## New in 1.9.0: laser off on black for the Video Processor, and settings in frames

- **Video Processor:** laser off on black now works in the Video Processor too, with its own switch, **Laser off on black (Video Processor)**, separate from the Media Player's. Its **Laser off timing (Video Processor)** defaults to **1 frame late**, the earliest it can do. With no look-ahead it can't bring the light back early, so each scene after a black can start dark for about half a second. The Video Processor needs an unencrypted HDMI signal.
- **Media Player:** **Laser on early by** is now set in frames: default **12 frames** (about 0.5 s at 24p). **Laser off timing** is in frames too: default **0**, on the first black frame. These are what the renderer works in, so there's no rounding.
- **Shortest black to switch (Media Player):** new. Blacks shorter than this keep the light on. Default **0.3 s** (1.8.x used about 1 second).
- A black that was relit for its picture isn't switched off again.
- The settings are new, so the defaults above apply even if you changed the old ones.
- How the Media Player and Video Processor differ, and how to set each: README, "Laser off on black (FFTB)".
- Tested on a TITAN Noir Max running Lumen OS, by eye, at 24p. Stock firmware and other frame rates: not yet tested.

## New in 1.8.2: laser off lands on black

- **Laser off timing** (was "Laser off early by") now defaults to **250 ms late**. Measured with an i1Display: the TITAN's light goes off about 0.15–0.2 s *before* a picture sent at the same moment reaches the screen, so 1.8.1's 0 ms could darken the last few frames of a shot. It can be set from 500 ms late to 1000 ms early.

## New in 1.8.1: laser off on black timing

- **Laser off early by** now defaults to **0 ms** and **Laser on early by** to **450 ms**. On the TITAN the light goes off almost at once and takes about 0.45 s to come back (measured with a 240 fps camera); 1.8.0 timed both from the projector's command answers (about 0.6 s), which sent off about half a second early and could darken the end of a shot before a black. Auto is still there for "on".

## New in 1.8.0: laser off on black (XGIMI TITAN) and Ultra High Performance look-ahead

**Laser off on black (FFTB).** The TITAN's light goes off on fully black screens and back on for the first frame with picture, over the network (ADB). Every frame is measured as it enters the look-ahead, and each switch is sent early by the projector's own switching time (Auto learns it as you watch). Blacks shorter than about 1 second keep the light on. Setup: README, "Laser off on black (FFTB)".
- Tested on a TITAN Noir Max running Lumen OS, by eye (not metered). Stock firmware uses the same screen-off call and should work, not yet tested. Valerion: not yet.
- Google's adb tool is downloaded once on first use; it is not part of the installer.

**Look-ahead: High Performance (12) and Ultra High Performance (24) for everyone** (Media Player; Video Processor stays at 12 or less). Ultra High Performance holds the picture 24 frames (about 1 s at 24 fps) for on-time laser switching; ClipGuard itself works as at High Performance inside it. It uses about 0.6–1.2 GB more video memory at 4K.

**Lip sync follows the real picture delay.** The sound is held by the renderer's actual hold (frames × the film's own frame length), not an estimate at 23.976 fps, so lip sync stays right at any frame rate and when the look-ahead or laser off on black changes. This also fixes the look-ahead's lip sync on 30 and 60 fps films. Set it once with Settings › Lip sync test.

## New in 1.7.1: fewer RIFE warps at quick cuts

RIFE showed a warp at some scene changes: quick cuts between shots of similar brightness and colour were missed by the cut check and blended.

- A cut is now also found when the picture changes suddenly in one frame (6% or more, and at least twice the change of the frame before), not only when it changes 10% or more. Those frames show the real frame again instead of a blend.
- Steady pans build up over several frames and stay smoothed.
- The log's RIFE line adds quick= (cuts found by the new rule) and near= (changes that were blended), with a list of them and their times for the last 30 seconds, so a warp can be matched to the log.
- Tested on fast-cut scenes on an RTX 4070 (Media Player).

## New in 1.7.0: RIFE when moving

RIFE now only makes frames where the picture moves. Still and slow shots show each real frame twice, so nothing warps there, and pans get the smooth motion.

- **Settings > Picture > Display & Output > RIFE when moving:** Off (every frame, as before), **Low** (the fewest made frames: about 20 pixels of motion a frame at 3840 wide, a pan crossing the screen in about 8 seconds), **Medium** (about 10 pixels, 16 seconds) or **High** (the most made frames: about 4 pixels, 40 seconds). **Low is the default.**
- The motion is measured on the GPU as each frame enters the look-ahead, so RIFE switches on a few frames before a pan starts and off a few frames after it ends.
- Your RIFE strength is used as it is.
- Media Player only, and it needs the Media Player look-ahead on (4 or 6 frames). Video Processor is unchanged.

## New in 1.6.0: better gamut mapping and a safer calibration

**Gamut mapping keeps saturation near the projector's edge.** Works on the gamut-mapped LUTs you already have; no new calibration needed.
- Before, every colour the projector couldn't reach was pulled towards grey of the same brightness. Colours just past the edge lost far more saturation than needed: on a Valerion Max, BT.2020 yellow measured a colour error of 15.3 and blue 4.7 through the LUT.
- Now a colour slightly too bright for the projector is dimmed a little (up to 15%) instead, a colour just outside its colours goes to the nearest edge, and only colours well outside are still pulled towards grey, smoothly.
- Measured on the same Valerion Max: yellow 15.3 to 4.0, blue 4.7 to 2.2. Green trades a little hue for more saturation (2.4 to 2.9).

**Calibration**
- **Bad readings are caught.** After the patches, any reading that doesn't fit its colour ramp is read twice more and the middle of the three is kept, before the LUT is built. On the Valerion Max one 83% red reading had read like 67% red, which made the LUT push red up between 70% and 95% (red 75% measured 4.5 through the LUT; 0.6 once fixed). The results say how many were read again.
- **Run: Check only.** Measures the check patches before and through the LUT you already have, with the gamut mapping, and makes a report. Nothing is changed.
- **Run: Fix bad readings.** Takes the last run's readings, reads again the ones that don't fit, rebuilds the LUT, checks it and installs it: a few minutes instead of a full run. Keep the projector's settings as they were for that run.

## New in 1.5.1: sharper colour fringe correction

- **One resample instead of two.** With screen geometry on, the colour fringe correction now happens inside the geometry's own EWA Lanczos resample: red and blue are each read from their own shifted position. Before, the picture was resampled for the geometry and then again for the fringe.
- **Lanczos3 when geometry is off.** The separate fringe pass uses Lanczos3 (6 x 6, with anti-ringing) instead of Catmull-Rom: sharper.
- **Menus:** the fringe shift on the player's menus and on-screen bar is bicubic instead of bilinear.
- Your fringe settings carry over unchanged.

## New in 1.5.0: lens colour fringe correction

An anamorphic lens bends red, green and blue slightly differently, so white edges get red and blue fringes, mostly towards the sides of the screen. 1.5.0 corrects it zone by zone.

- **Colour fringe (lens)...** (Settings > Picture): plays a scope test pattern (grid lines and 15 numbered rings) stretched for your lens, with a panel that stays on screen.
- **15 zones (5 x 3).** Pick a zone, then RED or BLUE, and move it with the arrows in quarter-pixel steps (hold for faster) until the white lines have no coloured edges. Green stays put. The correction is smooth between zones.
- **The panel:** the zone map (a dot marks zones already set), the values, RED / BLUE, Undo zone, Zero zone, Save & exit and Cancel. It moves to the other side of the screen so it never covers the zone you're on. Remote (arrows, OK, Back, Play/Pause switches red and blue, Stop undoes the zone) or mouse.
- **Applies everywhere:** films, Video Processor, and the player's own menus and on-screen bar. It runs after the screen geometry, so set the geometry first, with the lens where you watch.
- **Colour fringe correction** turns it on or off; **Reset colour fringe** clears every zone. Saved with the screen settings.

## New in 1.4.0
- **Separate subtitle files.** SRT, ASS, SSA and VTT subtitle files Plex has for a film now show in the Subtitles menu (A, or Menu on a remote) after the film's own tracks. Picking one fetches it from your Plex server and shows it. If Plex has one chosen for the film, it is on from the start. Picture subtitle files (SUP, IDX/SUB) are not supported.
- **Windowed** (Settings): the player in a normal window that can be moved, resized and maximised, instead of full screen. Its place and size are kept, and the window's close button closes the player. Frame rate matching and 48 Hz for films work the same as in full screen.

## New in 1.3.0: gamut mapping to your projector's measured primaries

The calibration now measures where your projector's red, green and blue actually are, and the player maps colours to those measured primaries.

- **Primaries check before the full run.** Right after the white and black readings, the calibration reads full red, green and blue and shows them on a CIE xy chart against BT.2020 and BT.709, with x, y and the coverage of BT.2020, DCI-P3 and BT.709. Enter starts the full run; R or Left reads again (after changing the projector's picture mode or settings); Esc stops. A wrong setting shows here before the long run.
- **One gamut-mapped LUT per calibration.** Colours your projector can't show are pulled onto the edge of its measured gamut just before the LUT: towards grey of the same brightness, keeping the hue, with the BT.2020 (or BT.709) edge landing on the projector's own edge and colours well inside left alone. Saturated colours that are too bright for a primary are brought inside too. The LUT itself has no edge fade, so saturated colours the projector can reach are fully corrected.
- **The check measures what you watch.** The calibration's check goes through the same gamut mapping and the LUT, and it also measures where red, green and blue land through the LUT.
- **Measured primaries** (Picture > Calibration LUT): the chosen LUT's primaries on the chart (raw dashed, through the LUT solid), listed, with the coverage. The calibration report PDF has the same on a second page.
- Works for BT.2020 and BT.709 targets. Needs the output gamut set to the LUT's target and LUT mode Full 3D. The info banner shows "Gamut mapped to the projector's primaries" when it is on.
- LUTs made before 1.3.0 still work as before (edge kept native). Run the calibration again to get the gamut-mapped LUT and the primaries.

**Good to know**
- NVIDIA graphics cards: tick **Override to reference mode** in NVIDIA Control Panel > Display > Adjust desktop color settings, before calibrating and for watching. Without it the driver can change the colours the meter measures (in our test it cut BT.2020 coverage from 97% to about 86%). The primaries check shows it.
- Keep the projector's picture mode and settings the same for calibrating and watching.

## Also new in 1.3.0
- RIFE 48p strength in 5% steps (Settings and the Up bar), so 15% or 25% can be tried.
- RIFE upscale (Settings): how RIFE's made pictures are scaled up to the screen, Lanczos (light) or RAVU-Zoom-AR (sharper edges, more GPU).
- Chroma test (4:4:4) (Settings): test patterns drawn pixel for pixel to check that colour reaches the screen at full resolution and isn't cut to 4:2:2 or 4:2:0 on the way. Each pattern has a 4:2:2 / 4:2:0 reference beside it.
- Screen geometry: where the correction shrinks the picture the filter is widened to match (no shimmer there), and the result is dithered.
- Info banner: OUTPUT shows the signal; the drawn rate, frame lock, RIFE, ClipBit and GPU load moved to a PLAYBACK block under HDR.
- Plex: films added to Plex show up in the library without restarting the player.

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
- Settings > RIFE 48p: Off, then 5% to 100% (1.3.0: 5% steps).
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
