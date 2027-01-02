# ClipGuard Media Player

A home theater player for Windows, made for projectors with dynamic laser dimming.
It plays films and TV shows from your Plex server, and it can show a live HDMI source
through a capture card, with the same picture processing.

## What it does

- **ClipGuard.** It protects highlights on projectors whose laser dims in dark
  scenes. It looks ahead a few frames and keeps bright details from clipping when the
  laser is dimmed.
- **DBLE+ (XGIMI TITAN) and EBL+ (Valerion VisionMaster Max), experimental.** The
  player sets the projector's laser for every frame itself, deeper than the
  projector's own dimming, and lifts the picture to match. See
  [DBLE+ and EBL+](#dble-titan-and-ebl-valerion-experimental).
- **Plex library.** Movies and TV shows from your Plex server: Continue Watching, Next
  Up, Recently Added Movies and TV, seasons and episodes, next episode, resume, watched
  status, sound and subtitle tracks, including separate SRT / ASS / SSA / VTT subtitle
  files Plex has for a film. A film's page shows its ratings, cast, chapters and More
  like this.
- **Bitstream audio.** Lossless and surround tracks go untouched to your AV receiver
  or processor.
- **Frame rate matching.** The display's refresh rate follows the film (23.976,
  24, 50, 59.94, 60 Hz).
- **HDR to SDR tone mapping.** For projectors that look best with SDR, with picture
  settings organised in sections. Files with Dolby Vision metadata (profiles 5, 8
  and 7) use it; see [Files with Dolby Vision metadata](#files-with-dolby-vision-metadata).
- **ClipBee.** A picture enhancement that adds snap and depth: texture, outlines and
  the separation of foreground from background, on brightness only, so colours stay
  as they are. One setting, 0 to 100 (off by default, 25 recommended). Grain in flat
  areas, near-black and highlights are left alone. While watching, Down opens it and
  Left / Right change it.
- **ClipBit.** Brings back fine texture and adds fine grain on low-bitrate 4K films
  (Settings > Enhancement). While watching, Up opens it.
- **Projector calibration.** It builds a 3D LUT for any projector with a supported
  meter, with or without a colorimeter correction file (any .ccss in the Calibration
  folder), with a check and a PDF report. Three runs: Full calibration, Check only
  (measures the LUT you have, changes nothing) and Fix bad readings (re-reads the last
  run's suspect readings and rebuilds the LUT). Two white point targets: Dangbei
  (x 0.3034, y 0.3061) and BlackJoker (x 0.3058, y 0.3175), CIE 1931 2°.
- **Anamorphic lens and screen geometry.** With a lens set and a 2.35 or 2.40 screen,
  a scope film fills the screen with its letterbox cut off, and any other film fills
  the screen's height with black at the sides. Lens upscale: Lightweight (Lanczos3),
  Standard (RAVU-Zoom-AR) or Neural 2x first (FSRCNNX, then SSimDownscaler; a powerful
  GPU is required). Define screen sets 12 points on the screen's edges. All are in
  Settings > Geometry.
- **Lens colour fringe correction.** Colour fringe (lens) plays a test pattern; in
  each of 15 zones (5 x 3) red and blue are moved until the white lines have no
  coloured edges. Settings > Geometry.
- **Scaling.** Upscaling: Lanczos3, Jinc2, FSRCNNX or ArtCNN C4F32 (the two neural
  ones for about 2x). RAVU-Zoom-AR for other sizes. SSimSuperRes after scaling.
  SSimDownscaler as a Downscaling choice. JointBilateral and CfL chroma upsampling.
- **Video Processor.** It shows a capture card's HDMI input full screen, with
  ClipGuard and the picture settings applied. It needs an unencrypted HDMI signal (see
  below).
- **Remote control and mouse.** It learns your remote's buttons (see [Remote control](#remote-control)),
  and works with a mouse (see [Mouse](#mouse)).
- **Covers.** A gold resolution badge and an HDR tag on each cover.
- **Full screen or windowed.** Settings > Player > Windowed puts the player in a normal window
  that can be moved and resized.
- **Made for a home theater PC.** A Power tab (restart or close the player, shut down
  the HTPC), Start with Windows, six colour themes, soft menu sounds, and Sort /
  Show (unwatched only) for Movies and TV Shows.

## Requirements

- Windows 10 or 11, 64-bit.
- A graphics card with DirectX 11 (a recent NVIDIA, AMD or Intel GPU).
- A Plex Media Server for the library.
- For Video Processor: a Blackmagic DeckLink capture card and Blackmagic Desktop
  Video, the card's driver, from Blackmagic Design's website.
- For calibration: a meter supported by ArgyllCMS.
- Nothing else: the decoders, the renderer and the calibration tools come with the
  player.

## Install

1. Download **ClipGuard Media Player Setup <version>.exe** from
   [Releases](../../releases).
2. Run it. It installs for your Windows user (no administrator rights needed), adds a
   Start menu entry and, if you want, a desktop shortcut.
3. Start it and sign in to Plex with the code shown on screen. While that screen is
   up the player does not stay on top, so a browser on the same PC can be used.

To update, download the newest Setup from Releases and run it: it installs over the old
version and keeps your settings. To remove it, use Windows Settings > Apps.

Settings and logs are kept in `%LOCALAPPDATA%\ClipGuard`.

### At start: your projector

At every start the player looks for your projector by itself. When a Titan Noir Max or a
Valerion Max answers, its settings are loaded with no screen: its calibration LUT, its
DBLE setting, its laser control and its lens and screen geometry. When neither answers,
a screen asks which projector you have: Titan Noir Max, Valerion Max or a different
projector. If you answered "a different projector" before, it doesn't ask again.

### Coming from 1.x

2.0.0 keeps your settings file. Carried over by themselves: EBL+ on / off, its Lift,
Deepest dimming, Stay dark, Smooth deep scenes and Ignore subtitles (EBL and DBLE), the
Valerion's Shortest black to switch, and your screen geometry and colour fringe file.
Your color corrections and a LUT made with 1.20.0 are used as they are. Three settings
changed their meaning and start at their new defaults: **Laser on early by**, **Laser off timing** and **Dark scene below**. Look at
them once after updating.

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
| F11 | Saves a log (see [Reporting problems](#reporting-problems)) |
| A | Sound and subtitles |
| Space or Enter | Pause / play, while watching |
| Left / Right | Back / forward 10 seconds (with Shift: 60 seconds). While paused: step back / forward |
| Page Up / Page Down | Previous / next chapter |
| Home | Back to the start of the film |
| C | While paused, with DBLE+ / EBL+ on: compare with the projector's own dimming (see [Compare](#compare-with-the-projectors-own-dimming)) |
| Down | ClipBee, while watching (Left / Right change it) |
| Up | ClipBit's Detail and Grain, while watching (and RIFE 48p, once it is set up) |
| L | Lens upscale, while watching: Lightweight / Standard / Neural 2x first (works paused too) |
| I | The film's bar (in a film); Info (in Video Processor) |
| Alt+F4 | Close the player (or Power > Close ClipGuard Media Player) |

The play, pause, stop and chapter buttons of a media remote or keyboard work too.

On Movies and TV Shows, OK on the tab opens Sort by and Show (all, or unwatched only);
with more than one Plex library it also lists Library: All libraries, or one of them.

Settings > Player > About shows the version and build, your PC and the Plex server.

## DBLE+ (TITAN) and EBL+ (Valerion), experimental

> **DBLE+ and EBL+ are experimental. Use them at your own risk.** They take direct
> control of the projector's laser. They are off unless you turn them on. If anything
> looks wrong, turn them off; closing the player also gives the laser back.

**DBLE+** is for the XGIMI TITAN, **EBL+** for the Valerion VisionMaster Max. They
work the same way: the player sets the laser for every frame itself, in place of the
projector's own dimming (DBLE on the TITAN, EBL on the Valerion).

### What it does

- The laser is one light for the whole picture. Every frame gets its own laser level
  from what the frame needs: bright areas count by their size. In dark scenes the
  laser goes down, at most to **Deepest dimming**.
- From one frame to the next the level changes by at most 10%; a bigger change is
  spread over the frames it needs.
- The picture is lifted to match the dimmed laser, and its highlights roll off instead
  of clipping. Pure black stays black.
- Every level has its own red, green and blue, so the dimmed white keeps the colour of
  the full white.
- Paused: the frame keeps its level. Menus: full laser.
- While it is on, the projector's own dimming is off, and DBLE / EBL off at cuts, DBLE /
  EBL only in dark scenes and Custom EBL are off. Your settings come back when you turn
  it off.

### What gives the laser back

- Closing the player.
- **5 seconds without a word from the player**: the program on the projector gives the
  laser back by itself.
- **Valerion: the laser at 53 °C.** It is not taken again until it is under 50 °C.
- Valerion: each colour's laser is never driven above the value the projector itself
  uses for its white.

What we have not done: measured a projector's temperatures or its laser's life over
time with DBLE+ / EBL+ against without it.

### Set it up: TITAN (DBLE+)

1. Connect the player to the TITAN: steps 1 and 2 of
   [Laser off on black](#laser-off-on-black-fftb--xgimi-titan-and-valerion) below.
2. **Settings > Laser off on black > Laser app on the projector**: press **Right** to
   install it. It is a small app that takes the player's commands over your home
   network. It only answers this PC. Left removes it.
3. **Settings > ClipGuard**: set **Look-ahead (Media Player)** to **Ultra High
   Performance** or **48 frames** (DBLE+ needs more than 12 frames).
4. **Settings > DBLE (TITAN)**: **DBLE+ = On**.
5. After changing the laser level, zoom or iris on the projector, close and open the
   player.

### Set it up: Valerion (EBL+)

1. Connect the player to the Valerion: steps 1 and 2 of Laser off on black below.
   **Leave USB debugging on.** Nothing is installed on the projector: the player starts
   a small program there each time it connects.
2. **Settings > ClipGuard**: **Look-ahead (Media Player)** at **Ultra High
   Performance** or **48 frames**.
3. **Settings > EBL (Valerion)**: **EBL+ = On**.
4. Other Valerion models are refused: EBL+ only starts when the projector has the
   VisionMaster Max's laser table.

F6 shows the laser level, or why the laser is not being held.

### Compare with the projector's own dimming

To see DBLE+ / EBL+ against the projector's own DBLE / EBL on the same frame:

1. Play a film with DBLE+ (or EBL+) on and **pause** on the frame you want. Wait for
   the playback bar to go away (3 seconds).
2. Press **C**. The player gives the laser back to the projector, the projector's own
   dimming comes on, and the frame is drawn without the player's lift. Wait until the
   picture has stopped changing.
3. Press **C** again. The player takes the laser back and the frame is shown as DBLE+ /
   EBL+ showed it in the film. On a TITAN this took 8 to 12 seconds.
4. Press C as often as you like. The film stays on the same frame. Play takes the
   laser back first, then the film goes on.

Nothing is drawn on screen for C, on purpose: the projector's own dimming would react
to it. For the same reason leave the banner (F6) off and press no other key while you
compare: most other keys bring the playback bar up.

It compares still frames. It does not show how the projector's own dimming behaves
while the picture moves. It has run on an XGIMI TITAN, not yet on a Valerion.

### The settings

Each projector keeps its own.

- **Deepest dimming**: 5x, 8x (default), 10x, 12x, 16x or 20x. Deeper gives darker
  blacks, but the picture is lifted more to make up for it, and small bright spots in
  a very dark scene get dimmer. 16x and 20x only after the Deep dimming color
  correction has been run.
- **Lift**: how the picture is lifted while the laser is down.
  - **Whole picture**: everything gets the same lift.
  - **Per area**: the scene's darkest content gets no lift, the brighter areas get all
    of it. More depth, but dark and middle areas are darker than in the film.
  - **AI per area** (default): as Per area, but a face gets a little more lift than
    its surroundings, and the detail in the dark areas is made stronger.
- **Stay dark**: Off (default), Mild, Strong or Max. How much small bright areas (a
  lamp, a window, a flash) may lift the laser. Darker blacks, but small highlights are
  shown dimmer.
- **Smooth deep scenes**: Off (default), Mild or Strong. With Lift Per area or AI per
  area, the deeper the dimming, the more evenly the lift is spread: fewer halos and
  less flicker, at the cost of some depth.
- **Ignore subtitles**: Off by default. On: the measurements the dimming goes by leave
  out the black bars and the bottom 14% of the picture, so subtitles that are part of
  the picture don't lift the laser.
- **Color shift correction** and **Deep dimming color correction**: two meter runs
  (about 10 minutes each) that correct each laser so the dimmed white keeps the
  full-laser white's colour, from 1.5x to 12x and from 8x to 20x. No LUT is built or
  changed. They need a 3D LUT calibration first, with that LUT chosen.
- **Texture format** (Settings > Scaling): leave it at 16-bit float. It keeps the
  highlights with DBLE+ / EBL+.

### Feedback

DBLE+ and EBL+ get better with reports from real rooms and real films. Please send
(GitHub Issues or the AVS thread):
1. the film,
2. the time in the film (for example 1:19:20),
3. what you saw (flicker, a halo, a shot too dark, a highlight that clips),
4. your projector, your Lift choice and Deepest dimming,
5. a log (F11 while the problem shows).

The films and times the 1.17.0 lift was tested on are listed in
[EBL+ test films](docs/EBL-plus-test-films.md).

## Game mode (TITAN)

The TITAN gives full 4:4:4 chroma only in Game mode, and Game mode has its own
picture values and 60 Hz. **Settings > Game mode (TITAN)** brings your own picture and
the film's frame rate into it. For stock firmware V1.3.38 only.

1. Set the picture up with Game mode **off**, as always. The player reads those values
   from the projector and keeps them.
2. Turn Game mode **on** with the projector's own remote. The player doesn't switch it.
3. **Use my picture settings in Game mode**: press Enter. Every value that differs is
   written into the Game picture and read back. The projector stores them, so once is
   enough until you change your picture. Not copied: 11-point white balance and colour
   management.
4. From then on the player sends the projector its film timing by itself whenever Game
   mode is on and a 24 or 48 Hz signal comes in. Nothing is written into Game mode
   unless you have done step 3.

**Put the Game picture back to stock** writes the Game picture's own values back and
stops sending the film timing. Every step is in `laser.log`.

## Files with Dolby Vision metadata

- **Settings > HDR & Tone Mapping > Prefer DV over PQ/HLG**: On uses the file's Dolby
  Vision metadata when it has it (profile 5, profile 8, profile 7 MEL).
- **Dolby Vision FEL** (test): profile 7 FEL files are shown with the enhancement
  layer added to the base. Off: the HDR10 base.
- **Dolby Vision tunnel** (test, Video Processor): takes TV-led Dolby Vision from a
  source that sends it. Off by default.

## RIFE 48p (test)

Real-time frame interpolation for 23.976 films: a new picture is made between each
pair of frames, so motion is smoother than showing each frame twice. Needs an NVIDIA
GPU with TensorRT.

**Setup (once)**
1. Download these 4 files from
   [vs-mlrt v15.16](https://github.com/AmusementClub/vs-mlrt/releases/tag/v15.16)
   and put them in one folder (Downloads is found by itself):
   - `vsmlrt-cuda.v15.16.7z.001`
   - `vsmlrt-cuda.v15.16.7z.002`
   - `VSTRT-Windows-x64.v15.16.7z`
   - `models.v15.16.7z`
2. Close the Media Player. Run **Set up RIFE.bat** from the ClipGuard Media Player
   folder (it asks for the folder if the files aren't in Downloads). It builds RIFE
   for your GPU; this takes a few minutes.
3. Windows: use a custom 3840 x 2160 47.952 Hz mode. Leave Match frame rate **off**.
4. Use 10-bit output and keep Frame lock on.

**Settings > Motion & Frame Rate**
- **RIFE 48p**: Off, then 5% to 100% in 5% steps. Lower settings keep more of the film
  look; 100% is the smoothest. Also on the Up bar while a film plays.
- **RIFE when moving**: Off (every frame), Low, Medium or High. RIFE only makes frames
  where the picture moves; still and slow shots show each real frame twice. In the
  Media Player it needs the look-ahead on (2 frames or more).
- **RIFE upscale**: how RIFE's made pictures (worked out at 1080p) are scaled up:
  Lanczos (light) or RAVU-Zoom-AR (sharper edges, more GPU).

At a scene cut the earlier frame is shown again instead of a blend of two shots. The
sound is held back to match.

## Laser off on black (FFTB) — XGIMI TITAN and Valerion

Turns the projector's light off on black screens and back on before the picture
returns. Works for films and the Video Processor.

### 1. On the projector (once)
- **Valerion:** Settings > Device Preferences > About, press OK on **Build** 7 times,
  then Developer options > **USB debugging** on.
- **TITAN:** turn on **ADB over network** on the projector.
- The projector and the PC must be on the same network.

### 2. Connect (once)
1. Go to **Settings > Laser off on black**.
2. Set **Laser projector** to **TITAN** or **Valerion**.
3. **Projector address** shows **Auto**. It finds the projector on this PC's network
   and remembers it; Enter searches again. To fix it to one address, press **Right**
   and type it; Left goes back to Auto. If a search finds nothing, the player shows
   the steps to do on the projector.
   - If adb isn't there yet, the player downloads Google's adb tool into
     `%LOCALAPPDATA%\ClipGuard\adb`. It is not part of the installer.
4. Select **Laser off (ADB test)** and press **Enter**. The first time, the projector
   asks to allow this PC. The light goes off for 2 seconds and comes back.
5. If the player finds a TITAN while set to Valerion, or the other way round, it tells
   you on screen.

### 3. Settings
1. Set **Laser off on black** to **On**.
2. In **Settings > ClipGuard**, set **Look-ahead (Media Player)** to **Ultra High
   Performance** (24 frames): the picture is held so the light can be told early.
3. Leave the rest at their defaults to start:
   - **Laser on early by: 8 frames** (about 0.33 s at 24p). Raise it if the first
     moment of picture after a black is dark; lower it if the light comes back before
     the picture.
   - **Laser off timing:** 1 frame early on the TITAN, on the first black frame on the
     Valerion. Right = earlier, Left = later.
   - **Shortest black to switch: 0.3 s** (0.2 to 1.5 s, or Auto). Blacks shorter than
     this keep the light on.

These three are kept for each projector.

### 4. Video Processor
Its look-ahead depends on **Settings > Video Processor > Capture sound**:
- **This PC:** the Video Processor works like files, with the same settings as above.
- **Receiver** (the default): set **Laser off on black (Video Processor)** to On. It is
  separate from the films' switch. **Laser off timing (Video Processor)**: 1 frame
  late is the default and the earliest.

See [Capture sound](#capture-sound-receiver-or-this-pc).

### Good to know
- The light always comes back on for pause, menus, seeking and stop, and when the
  player closes.
- Every switch is written to `laser.log` (in `%LOCALAPPDATA%\ClipGuard\MediaPlayer`);
  its last 300 lines are saved next to each log you save with F11.
- The TITAN's dynamic contrast is switched off by the player when it connects, at a
  film's start and for a calibration.

## DBLE off at cuts (test) — XGIMI TITAN

For stock DBLE, without DBLE+. With DBLE on High, when a film cuts to a brighter shot
that needs more laser than DBLE will have ready, the player switches the projector's
DBLE **off** just before it and back **on** once the shot is running, so the shot's
start is not clipped while the laser climbs. Everywhere else DBLE stays on.

1. Connect the player to the TITAN (Laser off on black, steps 1 and 2).
2. On the projector, set **DBLE** to **High**.
3. **Settings > ClipGuard**: **Projector** = **Titan Noir Max DBLE High (Predictive)**,
   and **Look-ahead (Media Player)** = **Ultra High Performance**.
4. **Settings > DBLE (TITAN)**: **DBLE off at cuts (TITAN)** = On.

- **DBLE off early by: 14 frames** (0 to 22). Raise it if the start of the bright shot
  still clips; lower it if the black lifts before the cut. More than 10 needs
  Look-ahead at Ultra High Performance.
- **DBLE back on after: 32 frames** (0 to 72). Raise it if the picture dips when DBLE
  comes back.
- The banner shows **DBLE off (cut)** while it is off. The DBLE level set in the
  projector is not changed, only on and off. DBLE is switched back on for pause,
  menus, seeking and stop, and when the player closes.

The Valerion has the same rows for its EBL under **Settings > EBL (Valerion)**.

## DBLE only in dark scenes (test) — XGIMI TITAN

For stock DBLE, without DBLE+. The player keeps the projector's DBLE **on only in dark
scenes** and switches it **off everywhere else**. While DBLE is off ClipGuard is idle.

- Set-up as for DBLE off at cuts, then **DBLE only in dark scenes (TITAN)** = On.
- A scene is dark while the banner's **Average level** (the whole picture's average)
  stays under **Dark scene below**. Default **10%** (0.5% to 50%).
- The level has to stay at or over the line for 3 seconds before DBLE is switched off,
  and under it for about a second before it comes back on.
- To set it: play scenes you call dark and scenes you do not, read Average level on
  the banner for each, and put the value between them. Lower = DBLE on in fewer scenes.

## Finding your way around

- **Home, Movies and TV Shows:** the top bar has the tabs; a panel shows the chosen
  title, and the covers move under it. On Home, Down and Up change the row.
- **A film's page:** Play, its versions, ratings, cast, chapters (Enter plays from
  that chapter) and More like this.
- **A to Z:** on Movies and TV Shows a strip of letters sits above the covers.
- **Settings:** one page. The sections are listed down the left, the chosen section's
  settings are on the right. OK or Right opens a section, Back returns to the list.
- **Standard / Expert:** Settings > General > **Menu**. Standard (the default) hides
  the expert rows; Expert shows them all. Hidden rows keep their settings.
- **Start in:** Settings > General. The library, or the capture card's picture.
- **Look:** Settings > Player > Theme. Midnight, Cinema, Ocean, Graphite, High Contrast, Slate.
- **Subtitles:** Settings > Subtitles sets the size (25 to 150%), colour, font and
  position of subtitles that carry no style of their own (SRT). **Override placement**,
  as in MPC-HC, puts text and DVD subtitles at the horizontal and vertical position
  you set, for example to keep them off the black bars. Blu-ray (PGS) subtitles are
  not moved.
- **Tests:** Chroma test (4:4:4), Motion test, Lip sync test.

## Mouse

- Pointing at a tab, cover, row or button selects it; a click opens it.
- Right-click is Back. The wheel moves up and down.
- While watching, moving the mouse shows the film's bar.
- The pointer hides after 3 seconds without moving.

## Remote control

The player works with a remote whose buttons reach Windows as keys or media buttons,
through a USB receiver or Bluetooth. To set it up:

1. Go to **Settings > Remote > Learn remote** and press Enter.
2. The player asks for each button in turn: Up, Down, Left, Right, OK, Back,
   Play / Pause, Stop, Next chapter, Previous chapter, Skip forward, Skip back, Menu,
   Video Processor, Media Player and Banner. Press that button on your remote.

**Settings > Remote > Clear learned buttons** (Enter, then Enter again) clears them all. The
keyboard keys keep working alongside the remote.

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
look-ahead delays the picture by one frame.

### Capture sound: Receiver or This PC
Settings > Video Processor > **Capture sound**.
- **Receiver** (default; the capture card after your receiver): your receiver plays
  the sound. Look-ahead for capture is at most 12 frames.
- **This PC** (your source straight into the capture card): set the source to send
  7.1 or 5.1 PCM. This PC plays the capture card's sound, held back to match the
  picture. The Video Processor then works like files: the full look-ahead, laser off
  on black, DBLE off at cuts and DBLE only in dark scenes, with the files' settings,
  and one lip sync for both. Capture cards cannot take Dolby or DTS bitstream, so your
  source decodes the sound.

**Game audio delay** (Settings > Sound) fine-tunes the capture card's sound with
Receiver.

## Reporting problems

Open an [issue](../../issues) on this repository with what you did, what you expected,
and what happened. Please add:
- what Settings > Player > About shows,
- a log: press **F11** while the problem shows. It saves a screenshot, the numbers and
  the last lines of `laser.log` in `%LOCALAPPDATA%\ClipGuard\logs` and opens that
  folder. Nothing is sent anywhere.
- `crash.log` from `%LOCALAPPDATA%\ClipGuard\MediaPlayer` if there is one.

Don't attach screenshots of copy-protected content.

## Privacy

No telemetry. Your Plex sign-in, settings and logs stay on your PC.

## Credits

Built on Unplugged's open-source engine and renderer
([github.com/spedagadi](https://github.com/spedagadi)), based on MPC-HC and MPC Video
Renderer.

It also uses:
- LAV Filters (GPL)
- MPC-BE's MPC Audio Renderer (GPL v3)
- ArgyllCMS (AGPL v3)
- ONNX Runtime (MIT)
- Unplugged DTM's Gen 2 tone models (GPL v3)
- YuNet face detection model from OpenCV Zoo (MIT)
- FSRCNNX (LGPL)
- ArtCNN by Joao Chrisostomo and Kacper Michajlow (MIT)
- RAVU-Zoom-AR by bjin (LGPL v3)
- SSimDownscaler by igv (LGPL v3)
- SSimSuperRes by Shiandow (LGPL v3)
- JointBilateral and CfL chroma upsampling by Artoriuz (MIT)
- Ultralytics YOLO models (AGPL v3)
- RIFE by hzwer (MIT), set up from the vs-mlrt release the user downloads; NVIDIA
  TensorRT (downloaded by the user, NVIDIA's license); 7-Zip's 7zr.exe (LGPL)
- Inter font (SIL Open Font License)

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

Plex, Dolby, Dolby Vision, DTS, Blackmagic Design, DeckLink, PlayStation, NVIDIA, AMD,
Intel, Windows and the names of projectors are trademarks of their owners. They are
named here only to describe what the player works with. This software is not made,
endorsed or supported by them.

## No warranty

This software is provided as is, without warranty of any kind. See the GPL v3
licence.
