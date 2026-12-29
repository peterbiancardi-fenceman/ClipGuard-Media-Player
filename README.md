# ClipGuard Media Player

A home theater player for Windows, made for projectors with dynamic laser dimming.
It plays films and TV shows from your Plex server, and it can show a live HDMI source
through a capture card, with the same picture processing.

## What it does

- **ClipGuard.** It protects highlights on projectors whose laser dims in dark
  scenes. It looks ahead a few frames and keeps bright details from clipping when the
  laser is dimmed.
- **Plex library.** Movies and TV shows from your Plex server: Continue Watching, Next Up, Recently Added Movies and TV,
  seasons and episodes, next episode, resume, watched status, sound and subtitle
  tracks, including separate SRT / ASS / SSA / VTT subtitle files Plex has for a film.
- **Bitstream audio.** Lossless and surround tracks go untouched to your AV receiver
  or processor.
- **Frame rate matching.** The display's refresh rate follows the film (23.976,
  24, 50, 59.94 Hz and so on).
- **HDR to SDR tone mapping.** For projectors that look best with SDR, with picture
  settings organised in sections.
- **ClipBee.** A picture enhancement that adds snap and depth: texture, outlines and
  the separation of foreground from background, on brightness only, so colours stay
  as they are. One setting, 0 to 100 (off by default, 25 recommended). Grain in flat
  areas, near-black and highlights are left alone, and it adds no delay. While
  watching, Down opens it and Left / Right change it.
- **Projector calibration.** It builds a 3D LUT for any projector with a supported
  meter, with or without a colorimeter correction file (any .ccss in the Calibration
  folder). Black and white check screens come first, and colours the projector can't
  reach keep its own most saturated colour instead of shifting hue. The white and
  black it measures set the display levels for tone mapping when its LUT is in use.
  White point: the default is the **Dangbei White Point** (x 0.3034, y 0.3061, CIE 1931
  2°), which should be perceptually correct for triple laser projectors. A live R / G / B
  meter beside the white window shows how far each is from it while you set the
  projector's gains. Two other choices: As set (the white you set by eye), or set by the
  LUT, for a projector mode whose own controls can't reach it (the LUT turns the
  channels down, and the results say how much of the projector's white is kept).
  Readings that break their colour ramp (a meter glitch) are read again before the LUT
  is built. Two more runs: Check only (measures the LUT you have, changes nothing) and
  Fix bad readings (re-reads the last run's suspect readings and rebuilds the LUT).
- **Anamorphic lens and screen geometry.** With a lens set (1.25x, 1.33x or 1.5x)
  and a 2.35 or 2.40 screen, a scope film fills the screen with its letterbox cut off,
  and any other film fills the screen's height at its own shape (a 2.00 or 2.10
  letterbox is cut off too) with black at the sides. Each film is decided from its own
  active-area metadata when it has it (at once), otherwise from the picture (credits
  ignored), or set by hand. Once a film is scope it stays scope (taller IMAX scenes are
  cropped top and bottom). Lens
  upscale: Lightweight (Lanczos3), Standard (RAVU-Zoom-AR) or Neural 2x first (FSRCNNX,
  then SSimDownscaler; a powerful GPU with at least 8 GB of video memory is required). Define screen sets 12 points on the
  screen's edges; the picture is redrawn to fit them with EWA Lanczos, menus included.
  All are in Settings > Picture.
- **Lens colour fringe correction.** An anamorphic lens puts red and blue slightly off
  white edges, more towards the sides. Colour fringe (lens) plays a test pattern with an
  on-screen panel: in each of 15 zones (5 x 3) red and blue are moved, in quarter-pixel
  steps, until the white lines have no coloured edges. The correction is smooth between
  zones and applies to films, Video Processor and the menus. Remote or mouse; Settings >
  Picture.
- **Scaling and detail.** RAVU-Zoom-AR upscales anything that isn't about 2x (FSRCNNX
  takes 2x). SSimDownscaler is a Downscaling choice. JointBilateral and CfL chroma
  upsampling. ClipBit brings back fine texture and adds fine grain on low-bitrate 4K
  films (on by itself under 25 Mbps; Settings > Enhancement).
- **Video Processor.** It shows a capture card's HDMI input full screen, with
  ClipGuard and the picture settings applied. It needs an unencrypted HDMI signal (see
  below).
- **Remote control and mouse.** It learns your remote's buttons (see [Remote control](#remote-control)),
  and works with a mouse (see [Mouse](#mouse)).
- **Covers.** A gold resolution badge (4K, 1080p, 720p) and an HDR or HLG tag on each cover.
- **Full screen or windowed.** Settings > Windowed puts the player in a normal window
  that can be moved, resized and maximised.
- **Made for a home theater PC.** A Power tab (close or restart the player, shut down
  the HTPC), Start with Windows, five dark colour themes, soft menu sounds, and Sort /
  Show (unwatched only) for Movies and TV Shows.

## Requirements

- Windows 10 or 11, 64-bit.
- A graphics card with DirectX 11 (a recent NVIDIA, AMD or Intel GPU).
- A Plex Media Server for the library.
- For Video Processor: a Blackmagic DeckLink capture card (tested with the DeckLink
  Mini Recorder 4K) and Blackmagic Desktop Video, the card's driver, from Blackmagic
  Design's website.
- For calibration: a meter supported by ArgyllCMS.
- Nothing else: the decoders, the renderer and the calibration tools come with the
  player.

## Install

1. Download **ClipGuard Media Player Setup <version>.exe** from
   [Releases](../../releases).
2. Run it. It installs for your Windows user (no administrator rights needed), adds a
   Start menu entry and, if you want, a desktop shortcut.
3. Start it and sign in to Plex with the code shown on screen.

To update, download the newest Setup from Releases and run it: it installs over the old
version and keeps your settings. To remove it, use Windows Settings > Apps.

Settings and logs are kept in `%LOCALAPPDATA%\ClipGuard`.

## Keys

| Key | Action |
| --- | --- |
| Arrows, Enter | Move, select |
| Esc, Backspace / Back | Back (it never closes the player) |
| F4 | Video Processor (in the library); back to the library (while watching) |
| Ctrl+V / Ctrl+M | Video Processor / back to the Media Player, from anywhere |
| F6 | ClipGuard's banner at the top, on / off |
| F7 | ClipGuard menu |
| F5 | Calibration LUT off / on |
| A | Sound and subtitles |
| Down | ClipBee, while watching (Left / Right change it, Down closes it) |
| Up | RIFE 48p strength, while watching (Left / Right change it, Up closes it) |
| L | Lens upscale, while watching: Lightweight / Standard / Neural 2x first (works paused too) |
| I | The film's bar (in a film); Info (in Video Processor) |
| Alt+F4 | Close the player (or Power > Close ClipGuard Media Player) |

On Movies and TV Shows, OK on the tab opens Sort by (title, date added, release year,
running time) and Show (all, or unwatched only); each remembers its own choice.

Settings > About shows the version and build, your PC (Windows, processor, memory,
graphics card and driver, display mode) and the Plex server; OK copies it to the
clipboard for an issue.

## RIFE 48p (test)

Real-time frame interpolation for 23.976 films: a new picture is made between each
pair of frames, so motion is smoother than showing each frame twice. Works when
playing files and with the Video Processor. Needs a powerful NVIDIA RTX GPU (tested
on an RTX 4070).

**Setup (once)**
1. Download these 4 files from
   [vs-mlrt v15.16](https://github.com/AmusementClub/vs-mlrt/releases/tag/v15.16)
   (about 3.5 GB in total) and put them in one folder (Downloads is found by itself):
   - `vsmlrt-cuda.v15.16.7z.001`
   - `vsmlrt-cuda.v15.16.7z.002`
   - `VSTRT-Windows-x64.v15.16.7z`
   - `models.v15.16.7z`
2. Close the Media Player. Run **Set up RIFE.bat** from the ClipGuard Media Player
   folder (it asks for the folder if the files aren't in Downloads). It builds RIFE
   for your GPU; this takes a few minutes. Run it again if you change your GPU.
3. Windows: make a custom 3840 x 2160 47.952 Hz resolution in the NVIDIA Control
   Panel and use it. Leave Match frame rate **off**.
4. Use 10-bit output and keep Frame lock on.

**Strength**
- Settings > RIFE 48p: Off, then 10% to 100%.
- 20-30% is a good setting: it helps motion without the "soap opera" look. 100% is
  the smoothest.
- Also on the Up bar while a film plays.

**RIFE when moving** (Media Player)
- Settings > RIFE when moving: Off (every frame), Low (the fewest made frames, the
  default), Medium or High (the most made frames).
- RIFE only makes frames where the picture moves; still and slow shots show each real
  frame twice, so nothing warps there. Low needs about 20 pixels of motion a frame (a
  pan crossing the screen in about 8 seconds), Medium 10, High 4.
- It uses the Media Player look-ahead to switch on just before a pan and off just after,
  so keep the look-ahead on (4 frames or more).

**Good to know**
- RIFE adds GPU load on top of the upscaler. If playback stutters with RIFE on, choose
  a lighter upscaler (for example RAVU instead of Neural) or use a faster GPU. On an
  RTX 4070, Neural with RIFE was too much for 1080p sources; RAVU fit.
- Scene cuts are detected: at a cut the earlier frame is shown instead of a blend of
  two shots. Quick cuts and whip pans that jump in one frame count as cuts too; steady
  pans that build up over several frames are still smoothed.
- Still areas such as titles and on-screen text keep the full-resolution picture.
- Sound is delayed automatically to match when playing files.
- Video Processor: with **Capture sound: This PC** (1.14.0) the PC plays the capture card's
  sound and delays it for RIFE too. With **Receiver**, set lip sync on your processor or
  receiver; the PC can't delay that sound.
- The log's `# frame lock:` line shows what RIFE made.

## Laser off on black (FFTB) — XGIMI TITAN and Valerion

Turns the projector's light off on black screens and back on when the picture returns. Works in the Media Player (films from Plex) and the Video Processor, each with its own on/off switch.

**Tested:** TITAN Noir Max on Lumen OS, judged by eye, Media Player at Ultra High Performance and Video Processor, at 24p.
**Not tested yet:** stock XGIMI firmware (it uses the same screen-off call, so it should work) and frame rates other than 24p.
**Valerion (VisionMaster Max):** new in 1.10.0. Tested by eye on Android 12 build 00.00.00.166: the light goes off and comes back every time. Since 1.10.1 it uses the Valerion's direct laser switch, which is about as fast as the TITAN's, so the same default timing works; please report what you see.

### 1. On the projector (once)
**Valerion:** Settings › Device Preferences › About, press OK on **Build** 7 times to unlock Developer options, then Developer options › **USB debugging** on. That also opens network ADB.

**TITAN:**
1. Turn on network ADB:
   - **Lumen OS:** For developers › System › ADB over network. It turns itself off each time the projector restarts, so turn it back on after a restart.
   - **Stock firmware:** turn on network ADB in the projector's developer options.
2. Make sure the projector and the PC are on the same network.

### 2. Connect (once)
1. Go to **Settings › Laser off on black**.
2. Set **Laser projector** to **TITAN** or **Valerion**. Changing it searches the network for that projector.
3. **Projector address** shows **Auto**. Press **Enter** to find the projector; it shows the address it found and remembers it. (To fix it to one address instead, put `TitanAdbIp=<address>` in the `[MediaPlayer]` part of clipguard.ini.)
   - The first time, the player downloads Google's adb tool (a few MB) into `%LOCALAPPDATA%\ClipGuard\adb`. It is not part of the installer.
4. Select **Laser off (ADB test)** and press **Enter**.
   - The first time, the projector shows an **Allow** prompt for this PC. Tick "always allow" and accept it on the projector, then press **Enter** again.
   - The light should go off for 2 seconds and come back.

### 3. Media Player settings
1. Set **Laser off on black (Media Player)** to **On**.
2. In **Settings › ClipGuard**, set **Look-ahead (Media Player)** to **Ultra High Performance**. The banner should show **Ultra High Performance**. This holds the picture about 1 second so ClipGuard can see each black, and each return of the picture, before you do. It uses about 0.6–1.2 GB more video memory at 4K.
3. Leave the rest at their defaults to start:
   - **Laser on early by (Media Player): 12 frames** (about 0.5 s at 24p). How many frames before the picture returns the light is told to come back on. If the first moment of a scene after a black is dark, press **Right** to raise it. If the light comes back while the screen is still black, press **Left** to lower it.
   - **Laser off timing (Media Player): 0 frames**, so the light goes off on the first black frame. **Right** = earlier, **Left** = later. If the end of a scene goes dark just before a black, press **Left**.
   - **Shortest black to switch (Media Player): 0.3 s.** Blacks shorter than this keep the light on.

### 4. Video Processor settings
**1.14.0: Capture sound: This PC.** If your source goes straight into the capture card and sends 7.1 or 5.1 PCM, set **Settings › Video Processor › Capture sound** to **This PC**. The Video Processor then works like files: the full look-ahead, and laser off on black with the Media Player settings above (the two Video Processor rows below no longer apply). See [Capture sound](#capture-sound-receiver-or-this-pc-1140).

With **Capture sound: Receiver** (the capture card after your receiver):
1. Set **Laser off on black (Video Processor)** to **On**. It's separate from the Media Player switch.
2. **Laser off timing (Video Processor): 1 frame late** (default). That's the earliest it can be; **Left** makes it later.

The Video Processor needs an unencrypted HDMI signal.

### 5. Lip sync (once)
1. Go to **Settings › Sound › Lip sync test** and press **Enter**. A test clip with a yellow marker and a beep plays.
2. At each beep, watch where the marker is. Press **Left/Right** to move the sound 10 ms at a time until the beep lands on the marker.
3. Press **Enter** to save (**Esc** leaves without saving).

You only do this once. The player adds the picture hold on top automatically, so lip sync stays right when you change the look-ahead or turn laser off on black on or off, at any frame rate. Redo it only if something outside the player changes, such as projector game mode or receiver settings.

### How Media Player and Video Processor differ
Both turn the light off on black. The difference is how far ahead each can see.

**Media Player sees ahead.** At Ultra High Performance it holds the picture about 1 second (the sound is held to match), so ClipGuard knows a black is coming, and when the picture will return, before you see it.
- **Off:** right on the first black frame.
- **On:** told early, so the light is back by the time the picture returns. No dark start.
- **Short blacks:** it knows how long each black lasts, so it can skip ones shorter than **Shortest black to switch**.

**Video Processor: its look-ahead depends on Capture sound** (below).
- **This PC:** the same look-ahead and the same laser off on black settings as the Media Player.
- **Receiver:** a look-ahead of at most 12 frames (Settings › ClipGuard › Look-ahead (Video Processor)), because your receiver's own lip-sync delay has to cover it. Laser off on black has its own switch and its own **Laser off timing (Video Processor)** (default and earliest: 1 frame late).
- **Look-ahead (Video Processor): Off** (for games): each frame is shown as it arrives, so nothing can be seen ahead. The light can only be told once the picture has returned, and the TITAN takes about half a second to come back, so a scene after a black can start dark.

**In short:** the most look-ahead gives the best result, because the light can be brought back in time. That's the Media Player, or the Video Processor with Capture sound: This PC.

### Capture sound: Receiver or This PC (1.14.0)
Settings › Video Processor › **Capture sound**.
- **Receiver** (default; the capture card after your receiver): your receiver plays the sound, bitstream and Atmos included. Look-ahead for capture is at most 12 frames, because the receiver's own lip-sync delay has to cover it.
- **This PC** (your source straight into the capture card): set the source to send **7.1 or 5.1 PCM**. This PC plays the capture card's sound, held back exactly as long as the picture spends in the PC (capture, processing, look-ahead, RIFE 48p), plus your lip sync. The Video Processor then works like files: the full 24-frame look-ahead, laser off on black, DBLE off at cuts and DBLE only in dark scenes, with the same settings as files, and one lip sync for both. Leave your receiver on the PC's input.

Capture cards can't take Dolby or DTS bitstream, so with **This PC** your source decodes the sound: **you give up Atmos height channels to get the full look-ahead**. You keep the 7.1 bed, and your receiver's upmixer can still fill the height speakers.

### Good to know
- The light always comes back on when you pause, open a menu, seek, stop or close the player.
- Every switch is written to `laser.log` (in `%LOCALAPPDATA%\ClipGuard\MediaPlayer`); its last 300 lines are saved next to each log you save.

## DBLE off at cuts (test) — XGIMI TITAN

**What it fixes.** With DBLE on High, the TITAN dims its laser in dark scenes. When a film cuts from a dark shot to a bright one, DBLE needs about a second to bring the laser back up, and until it has, the bright shot's highlights clip (a bright window or curtain shows as a flat white patch for the first moments).

**What it does.** The player sees the cut coming in its look-ahead, switches the projector's DBLE **off** just before the cut, and switches it back **on** once the bright shot is running. Everywhere else DBLE stays on, including dark scenes with small bright lights.

**Tested:** TITAN Noir Max on Lumen OS with DBLE High, judged by eye at 24p, Media Player. **Not tested yet:** stock XGIMI firmware, DBLE Low, other frame rates. Not for the Valerion. In the Video Processor only with Capture sound: This PC.

### Set it up
1. Connect the player to the TITAN: steps 1 and 2 of **Laser off on black (FFTB)** above (ADB over network on, **Laser projector: TITAN**, and the **Laser off (ADB test)** works). Laser off on black itself can be on or off.
2. On the projector, set **DBLE** to **High**.
3. In **Settings › ClipGuard**, set **Projector** to **Titan Noir Max DBLE High (Predictive)**.
4. In **Settings › ClipGuard**, set **Look-ahead (Media Player)** to **Ultra High Performance**.
5. In **Settings › DBLE (TITAN)**, set **DBLE off at cuts (TITAN)** to **On**.
6. Play a film. Keep the projector's menus closed and don't press keys on its remote while you check: any on-screen display on the TITAN turns DBLE off by itself.

### The two timing settings
- **DBLE off early by: 22 frames** (default, and the most the look-ahead allows). How many frames before the bright shot DBLE is told to switch off. The TITAN takes about 0.6 s to answer, so the full 22 is the place to start. Lower it only if you see the dark shot lift before the cut.
- **DBLE back on after: 32 frames** (default; 1.3 s at 24p, the time DBLE itself takes to bring the laser up). How many frames into the bright shot DBLE is told to switch back on. Raise it if the picture dips when DBLE comes back.

### Good to know
- The info banner shows **DBLE off (cut)** while DBLE is off.
- A cut is picked up when the coming shot needs at least 10% more laser than DBLE has ready.
- The DBLE level set in the projector (High) is not changed, only on and off.
- DBLE is switched back on when you pause, open a menu, seek, stop or close the player, and once each time the player connects to the TITAN.
- With a look-ahead shorter than Ultra High Performance, DBLE can be switched off at most 10 frames early, which is usually too late.
- Every switch is written to `laser.log`.

## DBLE only in dark scenes (test) — XGIMI TITAN

**What it fixes.** DBLE is there to deepen black in dark scenes. In brighter scenes it still dims the laser, where it only gets in the way of the picture.

**What it does.** The player keeps the projector's DBLE **on only in dark scenes** and switches it **off everywhere else**. While DBLE is off there is no clipping to fight, so ClipGuard is idle.

### Set it up
1. Do the set-up for **DBLE off at cuts** above (steps 1 to 4: the TITAN connection, DBLE on High, Projector Titan Noir Max DBLE High (Predictive), Look-ahead on).
2. In **Settings › DBLE (TITAN)**, set **DBLE only in dark scenes (TITAN)** to **On**. It can be on together with DBLE off at cuts.

### The one setting: Dark scene below
- The info banner shows a number called **DBLE level** (0 to 255) while a film plays. It is the level of the brightest 0.05% of the picture, the same thing DBLE itself goes by; lights smaller than that are ignored.
- Under the **Dark scene below** value the scene counts as dark and DBLE is on. At or over it DBLE is off.
- **Default 120**, on the safe side: DBLE stays on in more scenes. Steps of 5, from 5 to 250.
- **To set it for your taste:** play scenes you would call really dark and scenes you would not, read DBLE level on the banner for each, and put the value between them. Lower means DBLE is on in fewer scenes.

### Good to know
- DBLE goes off only after the picture has stayed at or over the line for **3 seconds**, so a dark scene that passes a window keeps DBLE on. It comes back on after about **1 second** under the line.
- The banner shows **DBLE on (dark: under 120)** or **DBLE off (not dark: 120 or more)**, and **ClipGuard idle (DBLE off)** while DBLE is off.
- DBLE is switched back on when you pause, open a menu, seek, stop or close the player.
- Keep the projector's own menus closed while checking: any on-screen display on the TITAN turns DBLE off by itself.
- Tested on a TITAN Noir Max on Lumen OS with DBLE High, by eye, at 24p, Media Player. Not for the Video Processor or the Valerion.

## EBL+ (experimental) — Valerion VisionMaster Max

> **EBL+ is experimental. Use at your own risk.** It takes direct control of the projector's laser. It's off unless you turn it on. If anything looks wrong, turn it off; closing the player also gives the laser back.
>
> **Your feedback is how EBL+ gets better.** If something looks wrong, send us the film, the time in the film (for example 1:19:20), and a short description of what you saw. We look at every report and keep improving it as much as we can. See **Feedback** below.

The player sets the Valerion's laser for every frame itself, instead of the projector's own EBL.

### Use at your own risk
A forum member has raised a concern that controlling the laser this way could harm the projector. We take that seriously, so: **use EBL+ at your own risk.**

What the code does to protect the projector:
- **It never drives the laser above the projector's own full setting.** Each colour's laser is capped at the value the projector itself uses for full white.
- **Most of the time it runs the laser lower than that.** Dimming means less current, and less current means less heat.
- **It gives the laser back** to the projector when the player closes, when the player is gone for 5 seconds, or at 53 °C.

What we have not done: measured the projector's temperatures or the laser's life over time with EBL+ against without it.

### How EBL+ dims (up to 20x) and lifts
The laser is one light for the whole picture. EBL+ never dims it more than the scene allows: it goes only as low as it can while the brightest part of the scene still fits. Then the picture is lifted by the same amount, so the scene looks as bright as before, but black is deeper.

Frame by frame:
1. **What the frame needs.** The player measures every frame in the look-ahead, before it is shown. It counts how much of the screen sits at each brightness level, from the top down.
2. **Bright areas count by their size.** An area of at least 1% of the screen counts in full. Smaller areas count less, sliding down to nothing below 0.05% of the screen. A single tiny glint can't hold the laser up; a lamp, a window or a lit face can.
3. **Halfway with the brightest specks.** The laser level is then set halfway between that and the light the brightest 0.05% of the picture needs. So small bright specks still count, but only half. What doesn't fit is rolled off smoothly, never clipped. **Stay dark** (Settings › EBL (Valerion), new in 1.18.0) changes this step: **Off** (default) is as just described; **Mild** leaves the brightest-specks half out (step 2 alone); **Strong** also counts every bright area as 3x smaller (ignored under 0.15%, in full from 3%); **Max** 10x smaller (ignored under 0.5%, in full from 10%). The darker it stays, the dimmer small highlights are shown.
4. **Never below your Deepest dimming.** Settings › EBL (Valerion) › Deepest dimming: 5x, 8x (default), 10x, 12x, 16x or 20x. At 12x the laser can go down to 1/12 of full (about 8%), at 20x to 1/20 (5%). 16x and 20x can be chosen only after the Deep dimming color correction has been run (below). A bright scene keeps the laser at full: no dimming at all.
5. **The lift.** Light lost by dimming is put back in the picture. With the laser at 1/4, the picture is lifted 4x; at 1/12, 12x. With **Texture format: 16-bit float** (the default from 1.17.0) the renderer does this at full precision and rounds only once at the end, so the lift adds no banding of its own. Black stays black: 12x of nothing is still nothing.
6. **Smooth over time.** The laser moves at most 10% from one frame to the next, and a rise is timed from the 48-frame look-ahead to be there when the brighter frame appears. From 1.18.0 a change of shot restarts nothing: the laser, the lift per area, faces, people and the roll-off flow through it, and past a change of shot a rise is spread over the look-ahead in small steps. Only a film start, a seek and the first picture after black start fresh; there the laser rises faster (50%, 30% and 20% in the first three frames).

Example: a night scene whose brightest real area only needs a quarter of the laser's light. EBL+ sets the laser to a quarter and lifts the picture 4x. The scene looks the same, and black is 4x deeper. A daylight scene needs the full laser, so nothing changes.

### Faithful sometimes, an enhancement sometimes
How the picture is lifted is your choice, under Settings › EBL (Valerion) › **Lift**:
- **Whole picture**: the traditional lift. Everything is lifted by the same amount.
- **Per area**: the darkest parts of the scene stay down.
- **AI per area** (the default from 1.17.0): as Per area, and faces and people keep the full lift, and the detail in dark areas is kept visible.

AI per area is not always faithful to the film. Sometimes it is closer to the film than the other two. Sometimes it is an enhancement: people stand out a little more, dark areas stay deeper. If you don't like it, Whole picture and Per area are still there. A choice you already saved stays as it is.

### New in 1.17.0: the lift, retuned
- **Cleaner edges around lifted areas.** Fewer halos, less shimmer. In fog and flat pictures the areas stay gentle.
- **Roll-off by the shot.** The room under the laser goes to the brightness levels that are really in the shot (all three lifts).
- **Whole people, not only faces**, keep the lift (AI per area). The people finder (YOLO26n-seg) runs on the processor, every second frame.
- **Highlights kept** instead of cut, then rolled off (AI per area, Texture format 16-bit float).
- **Laser up faster after a cut** to a brighter shot, and out of black.
- **A better cut finder**, for cuts between two dark or two similar shots.

### How it was tested
On film frames from a real film library, run through the player's own code on a PC. The full list of films and times: **[EBL+ test films](docs/EBL-plus-test-films.md)**.
- **Tuning set:** 107 sections from 93 films, 318 moments. The rules were tuned on these.
- **Exam set:** 343 sections, one each from 343 other films, 1,026 moments. Never used for tuning.
- **Fresh exam:** 300 new sections never used in any lift test; 234 gave usable moments, 700 moments.
- **Rule check:** both first sets together (450 sections from 436 films, 1,344 moments), each rule switched off on its own.
- **Laser check:** 593 pieces of film, 290,204 frames.

Results:
- **Edges** (exam, 1,026 moments): halos -25%, flicker -11%, dark and middle detail +1.7%, 3 moments worse. Then closer still (fresh exam, 700 moments): halos 4.24 to 3.81 (better in 457 moments, worse in 17), shimmer 5.12 to 4.85 (better in 230, worse in 71), grain +1.7%.
- **Roll-off by the shot** (exam): flattened highlights -71%, halos -5%, bright detail -0.2%, 18 of 1,026 moments a little worse.
- **People** (exam): people stand out +0.06 stop, dark detail +0.8%, overall contrast -0.05 stop, 1 of 1,026 moments worse.
- **Laser after cuts** (laser check): worse without it in 83 pieces, better in none.
- **Rule check:** every rule clearly helps; none was taken out. Without the people rule, shimmer was worse in 494 moments (better in 3). Without the roll-off by the shot, halos were worse in 307 (better in 95). Without the edges rule, halos were worse in 1,211 (better in 17).

Known weak spots:
- Videodrome 0:00:02 (logos) and The Evil Dead 0:50:59: more shimmer than before.
- Apocalypse Now 0:56:45 and The Empty Man 1:30:40: a little less highlight shape than before.

The same changes in our own build were watched on one Valerion. **This public build itself has not been run on a projector yet.** Not tested: other Valerion units, and a meter.

### Set it up
1. Connect the player to the Valerion as for laser off on black (above, steps 1 and 2: USB debugging on, Laser projector: Valerion). **Leave USB debugging on.** If the player finds a TITAN or Valerion while set to the other one, it tells you on screen.
2. **Settings › ClipGuard**: set **Look-ahead (Media Player)** to **Ultra High Performance** or **48 frames**.
3. **Settings › EBL (Valerion)**: **EBL+ (experimental) = On**. F6 shows EBL+, the laser level and the lift, or why it isn't holding the laser.

### Colours made for your projector: three separate runs (1.20.0)
When the laser dims, its three colours don't dim by the same amount, so the white can shift. With a meter you can correct that on your own projector. There are three separate runs, in this order:

1. **The 3D LUT.** Settings › Picture › Calibration LUT › **Calibrate a projector...** (Full calibration), then choose that LUT in the LUT row. It has to be made with 1.20.0 or later: it now keeps the correction file (.ccss) and meter mode it was made with, and the two runs below use exactly those. This run no longer measures the lasers at its end (1.16.0 to 1.19.2 did).
2. **Color shift correction.** Settings › EBL (Valerion) › **Color shift correction**, directly under Deepest dimming. Press Enter, aim the meter, press Enter again. It reads white, red, green and blue at 1.5x, 2x, 3x, 4x, 5x, 6x, 7x, 8x, 10x and 12x dimming and corrects each laser so the dimmed white keeps the full-laser white's colour. About 10 minutes. Enough for Deepest dimming up to 12x.
3. **Deep dimming color correction.** The row below it. The same at 8x, 12x, 16x and 20x, about 5 minutes. Only needed if you want Deepest dimming 16x or 20x: those two can't be chosen until this run has been saved.

Good to know about the two correction runs:
- Both rows are greyed out, with the reason shown, until a LUT made with 1.20.0 or later is chosen and the Laser projector setting is Valerion.
- No LUT is built or changed by them. Only the correction is saved, in the player's settings on the PC. Nothing is saved on the projector; the player sends the correction each time it takes the laser.
- Both read 8x and 12x: the run made last decides those two levels.
- Without them everything works as before, up to 12x, with the laser numbers built into the program.
- The laser numbers a calibration of 1.16.0 to 1.19.2 measured for your projector (`valerion-laser.txt`) are no longer used. Run the Color shift correction once instead.
- Each level's best of four rounds is kept, and the last screen shows how far each level's white was from the full-laser white before and after (u'v'). The Valerion shifts a little with heat, so let it warm up first.
- On one Valerion (29 December 2026) the white was 0.0004 to 0.0087 u'v' off from 1.5x to 12x before the Color shift correction and 0.0002 to 0.0014 after; at 16x and 20x 0.0149 and 0.0263 before the Deep dimming color correction, 0.0042 and 0.0013 after. Those runs were made with our own build; this public build's runs have not been made on a projector yet.

### Good to know
- Nothing is installed on the projector. The player starts a small program there each time it connects.
- The projector's own EBL is off while EBL+ holds the laser, and goes back to what it was.
- While EBL+ is on, EBL off at cuts, EBL only in dark scenes and Custom EBL are off. Your settings come back when you turn it off.
- Other Valerion models are refused: EBL+ only starts when the projector has the VisionMaster Max's laser table.

### Feedback
EBL+ only gets better with reports from real rooms and real films. Please send (GitHub Issues or the AVS thread):
1. the film,
2. the time in the film,
3. what you saw (flicker, a halo, a shot too dark, a highlight that clips),
4. your Lift choice and Deepest dimming.

## Finding your way around (1.13.0)

- **One Plex library at a time (1.17.0):** on Movies or TV Shows, OK on the tab opens Sort by; with more than one library it also lists **Library**: All libraries, or one of them. Remembered.
- **Home, Movies and TV Shows:** a panel at the top stays in place and shows the chosen title (its backdrop, title, year, running time, time left, resolution and video type, and summary). Only the covers under it move. On Home, Down and Up change the row.
- **A to Z:** on Movies and TV Shows a strip of letters (# then A to Z) sits between the panel and the covers. Press Up from the covers (or Back) to move onto it, Left / Right to pick a letter (the covers jump to its first title as you go), Down or OK to return to the covers. Letters with no titles are greyed and skipped. Using the strip sorts the list by title.
- **Settings:** one page. The sections are listed down the left under four headings (PICTURE, SOUND, LIBRARY, SYSTEM), the chosen section's settings are on the right. OK or Right opens a section, Back returns to the list.
- **Standard / Expert:** Settings › General › **Menu**. Standard (the default) hides the expert rows; Expert shows them all. Hidden rows keep their settings.
- **ClipGuard's settings** are the sections **ClipGuard** and **Guard & Hot spot** under PICTURE.
- **Look:** Settings › Player › Theme changes the theme.

## Mouse

- Pointing at a tab, cover, row or button selects it; a click opens it (a setting with
  a value steps to the next one).
- Right-click is Back. The wheel moves up and down (Shift + wheel moves along a row of
  covers).
- While watching, moving the mouse shows the film's bar, a click is Play / Pause and a
  right-click is Back.
- The pointer hides after 3 seconds without moving.

## Remote control

The player works with a remote whose buttons reach Windows as keys or media buttons,
through a USB receiver or Bluetooth. (Remotes made for one device, such as an Apple TV
or Fire TV remote, usually don't send their buttons to Windows.) To set it up:

1. Go to **Settings > Learn remote** and press Enter.
2. The player asks for each button in turn: Up, Down, Left, Right, OK, Back,
   Play / Pause, Stop, Next chapter, Previous chapter, Skip forward, Skip back, Menu,
   Video Processor, Media Player and Banner. Press that button on your remote.
3. If your remote doesn't have a button, wait 8 seconds and the player moves on (a
   button you skip keeps what it had). To clear a button instead, press Delete on the
   keyboard while it is asked for.

The row shows how many buttons have been learned. Run it again at any time to change
them. **Settings > Clear learned buttons** (Enter, then Enter again) clears them all, back
to no learned remote. The keyboard keys keep working alongside the remote. While watching, Menu opens
the sound and subtitle menu (Up from its first line reaches the Sound / Subtitles tabs).
A remote's Home button shows or hides ClipGuard's banner, like F6, while the player is
in front.

## Video Processor and copy protection

**Video Processor needs an unencrypted HDMI signal.**

ClipGuard Media Player does not decrypt, remove or bypass HDCP or any other copy
protection. It cannot record or save the video it shows; it only displays it. You are
responsible for using it with sources and content you are permitted to use, and in
line with the laws where you live and the terms of your devices and services.

Sources that give an unencrypted signal include game consoles with HDCP turned off in
their own settings (for example PlayStation 5: Settings > System > HDMI > Enable
HDCP; while it is off, the console's video apps and disc playback do not play), PCs,
cameras and test pattern generators.

**Gaming:** set ClipGuard > Look-ahead (Video Processor) to Off. Every frame of
look-ahead delays the picture by one frame (about 17 ms at 60 Hz).

**Sound with Video Processor:**
- *Through the capture card (games):* when the source sends PCM (on a PlayStation 5,
  Settings > Sound > Audio Output > Audio Format (Priority) > Linear PCM), the player
  plays it on this PC's default sound device, delayed to match the picture. Fine-tune
  it with Settings > Game audio delay.
- *Straight to your receiver:* for Dolby, DTS and lossless sound, connect the source's
  audio to your receiver and set that input's audio delay there to match the picture.

## Reporting problems

Open an [issue](../../issues) on this repository with what you did, what you expected, and what
happened. Paste what Settings > About copies, and attach `crash.log` from
`%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one. Don't attach screenshots of copy-protected content.

## Privacy

No telemetry. Your Plex sign-in, settings and logs stay on your PC.

## Credits

Built on Unplugged's open-source engine and renderer
([github.com/spedagadi](https://github.com/spedagadi)), based on MPC-HC and MPC Video
Renderer.

The tone models are spedagadi's: Gen 1 as before, and from 1.20.0 the Gen 2 tone models of
Unplugged DTM ([github.com/spedagadi/unplugged-dtm](https://github.com/spedagadi/unplugged-dtm),
GPL-3.0-only), chosen in Settings › Picture › Zion ML Grade › Tone models. Thank you, spedagadi.

It also uses:
- LAV Filters (GPL)
- MPC-BE's MPC Audio Renderer (GPL v3)
- ArgyllCMS (AGPL v3)
- ONNX Runtime (MIT)
- YuNet face detection model from OpenCV Zoo (MIT), for EBL+'s AI per area
- FSRCNNX (LGPL)
- RAVU-Zoom-AR by bjin (LGPL v3)
- SSimDownscaler by igv (LGPL v3)
- JointBilateral and CfL chroma upsampling by Artoriuz (MIT)
- Ultralytics YOLO models (AGPL v3)
- RIFE by hzwer (MIT), set up from the vs-mlrt release the user downloads; NVIDIA
  TensorRT (downloaded by the user, NVIDIA's license); 7-Zip's 7zr.exe (LGPL)

Full notices are in [licenses/THIRD-PARTY-NOTICES.txt](licenses/THIRD-PARTY-NOTICES.txt) and
in the `licenses` folder of every install.

## Licence

GPL v3; see [LICENSE](LICENSE). The source:
- the player: this repository (each release is tagged)
- the engine: [peterbiancardi-fenceman/unplugged-mpc-hc](https://github.com/peterbiancardi-fenceman/unplugged-mpc-hc/tree/clipguard-media-player), branch `clipguard-media-player`
- the renderer: [peterbiancardi-fenceman/unplugged-VideoRenderer](https://github.com/peterbiancardi-fenceman/unplugged-VideoRenderer/tree/clipguard-media-player), branch `clipguard-media-player`

Building: `build\build.ps1` on Windows with Visual Studio 2022 (it fetches the rest), or
the GitHub Actions workflow in this repository.

## Trademarks

Plex, Dolby, DTS, Blackmagic Design, DeckLink, PlayStation, NVIDIA, AMD, Intel,
Windows and the names of projectors are trademarks of their owners. They are named
here only to describe what the player works with. This software is not made,
endorsed or supported by them.

## No warranty

This software is provided as is, without warranty of any kind. See the GPL v3
licence.
