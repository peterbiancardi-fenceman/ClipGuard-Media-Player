**ClipGuard Media Player 2.0.3.** Download **ClipGuard Media Player Setup 2.0.3.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

## New in 2.0.3

> These changes compile. They have not been run yet, on a PC or on a projector.

- **The look-ahead is automatic while DBLE+ / EBL+ is on.** At the start of each film the player takes 48 frames when the graphics card has the video memory free for them, else 24. Settings > ClipGuard > Look-ahead (Media Player) shows which, with "(automatic)" behind it. When not even 24 frames fit, a message on screen says so and the projector's own dimming is used for that film. The sound follows by itself. With DBLE+ / EBL+ off, the Look-ahead row works as before.
- **Removed, because DBLE+ / EBL+ replace them.** TITAN: DBLE off at cuts, DBLE off early by, DBLE back on after, DBLE only in dark scenes, Dark scene below. Valerion: EBL off at cuts, EBL off early by, EBL back on after, EBL only in dark scenes, Dark scene below, the High / Medium / Low values, Custom EBL with ClipPixel, Aperture 1, Aperture 3, Speed and Reset to High, and the E key's EBL bar.
- **With DBLE+ / EBL+ off, the player leaves the projector's own dimming alone**: it no longer switches DBLE / EBL off and on during a film and no longer sends EBL values. (A calibration still switches it off while it measures and puts it back.) Settings saved for the removed rows are ignored.
## New in 2.0.2

> The compare key has run on an XGIMI TITAN. The other new parts compile and have not been run; nothing here has been tried on a Valerion.

- **Compare DBLE+ / EBL+ with the projector's own dimming: C on a paused film.** The player gives the laser back, the projector's own DBLE / EBL comes on and the frame is drawn without the lift; C again takes the laser back (8 to 12 seconds on a TITAN). The film stays on the same frame, and nothing is drawn on screen for it. See Compare in the README.
- **A paused picture no longer moves on a frame** when a setting is changed, or when DBLE+ / EBL+ goes on or off.
- **Plex sign-in screen:** the player is not always on top there and doesn't take the keyboard back, so a browser on the same PC can be used to sign in.
- **Projector address: Right types a fixed address** (Left goes back to Auto). Before, only by editing clipguard.ini.
- **When a search from the menu doesn't find the projector**, the player shows the steps to do on the projector.
- README: the keys while watching (pause, skip, chapters, Home, C) are in the Keys table.

## New in 2.0.1

> Three fixes for DBLE+ and EBL+ in dark scenes. They were found on an XGIMI TITAN with two films (First Blood, Thunderbolts) and have not been tried on a Valerion.

- **The laser no longer rises before a cut.** When a bright shot followed a dark one, the laser started coming up about a second before the cut, and the dark scene was raised with it. Now the laser stays where the dark scene needs it until the cut, then climbs over half a second from the first frame of the brighter shot. Rises inside a shot and the slow way down are as before.
- **Lift per area: a wider step in very dark scenes.** The step from "no lift" to "all of the lift" is now at least half the size of the lift. Before, in a deeply dimmed scene whose black sits high (about 3% signal), things only a little brighter than black got all of the lift and glowed against the background.
- **AI per area: a face gets a little more lift than its surroundings.** Before, a found face got all of the lift, which made a face glow in a deeply dimmed scene.
## New in 2.0.0

> A public beta. This public build has not been run on a projector yet; a test copy of it was started and played a film here on a PC without a projector. Tell us what goes wrong: a log (F11) and the film's time help most.

### DBLE+ for the XGIMI TITAN (experimental)

> **Experimental. Use at your own risk.** DBLE+ takes direct control of the projector's laser. It is off unless you turn it on. **Your feedback is how it gets better:** send the film, the time in the film and what you saw.

- **The player sets the TITAN's laser for every frame itself**, in place of the projector's DBLE, and lifts the picture to match. Highlights roll off instead of clipping; pure black stays black.
- **Deepest dimming: 5x, 8x (default), 10x, 12x, 16x or 20x.** 16x and 20x only after the Deep dimming color correction has been run.
- **Lift: Whole picture, Per area or AI per area** (the default).
- **Every level has its own red, green and blue**, so the dimmed white keeps the colour of the full white. Two meter runs correct them for your projector: **Color shift correction** (1.5x to 12x) and **Deep dimming color correction** (8x to 20x).
- **A small laser app on the projector** carries the player's commands. Install it from Settings > Laser off on black > Laser app on the projector. It gives the laser back by itself after 5 seconds without a word from the player.
- **Stay dark**, **Smooth deep scenes** and **Ignore subtitles**, as for EBL+.
- Needs Look-ahead (Media Player) over 12 frames. Settings > DBLE (TITAN).

### EBL+ (Valerion VisionMaster Max, experimental)

- **EBL+ and DBLE+ now work by the same rules and have the same settings.** Each projector keeps its own values.
- Everything you set in 1.x is kept: EBL+ on / off, Lift, Deepest dimming, Stay dark, Smooth deep scenes, Ignore subtitles, and both color corrections. A LUT made with 1.20.0 is used as it is.

### Game mode (TITAN)

- The TITAN gives full 4:4:4 chroma only in Game mode. **Settings > Game mode (TITAN)** copies your own picture settings into the Game picture and sends the film's frame rate (24 or 48 Hz) while Game mode is on. Stock firmware V1.3.38 only.
- Nothing is written into Game mode until you press **Use my picture settings in Game mode** once. **Put the Game picture back to stock** undoes it.

### Files with Dolby Vision metadata

- **Dolby Vision FEL** (test, Settings > HDR & Tone Mapping): profile 7 FEL files are shown with the enhancement layer added to the base.
- **Covers:** a DV tag with the profile, and FEL or MEL once a profile 7 film has played.
- **Dolby Vision tunnel** (test, Video Processor): takes TV-led Dolby Vision from a source that sends it. Off by default.

### Picture

- **Make gamut-mapped LUT** (Settings > Calibration LUT): from your last calibration run, without measuring again.
- **Advanced banner** (Settings > Tests & Info): the scene's tone curve and the LUT's measured primaries under the info banner.
- **3D films in 2D** (Settings > Output): one eye, stretched back to the film's shape.
- **Iris in dark scenes** (test, TITAN): closes the iris in really dark scenes.

### Library and look

- **A new top bar** with icon tabs.
- **A fuller film page:** ratings, cast, chapters (Enter plays from that chapter) and More like this.
- **While watching, Up opens ClipBit's Detail and Grain** (and RIFE 48p once it is set up).
- **Motion test** (Settings > Motion & Frame Rate): a test clip at the chosen frame rate, to check that every frame is shown for the same time.

### Laser off on black

- New defaults: **Laser on early by 8 frames**, **Laser off timing 1 frame early on the TITAN** (on the first black frame on the Valerion).
- **DBLE off early by** defaults to 14 frames.
- **DBLE only in dark scenes** goes by the picture's average level now. **Dark scene below** defaults to 10%.

### Coming from 1.x

- These keep your choice: EBL+ on / off, Lift, Deepest dimming, Stay dark, Smooth deep scenes, Ignore subtitles (EBL and DBLE), both color corrections, the Valerion's Shortest black to switch, your screen geometry and colour fringe.
- These start at their new defaults, because their meaning changed: **Laser on early by**, **Laser off timing**, **Dark scene below**. Look at them once after updating.
- The TITAN's laser app is updated from the menu: Settings > Laser off on black > Laser app on the projector, Right.

## New in 1.20.0

> For the Valerion VisionMaster Max with EBL+ (experimental, use at your own risk), plus two general changes. Compiled and checked here. The two correction runs were made on one Valerion with our own build on 29 December 2026; **this public build itself has not been run on a projector yet.**

### EBL+ — colours through the laser levels: three separate runs
When the laser dims, its three colours don't dim by the same amount, so the white can shift. With a meter you can now correct that on your own projector, in three separate runs:

1. **The 3D LUT**, as before: Settings › Picture › Calibration LUT › **Calibrate a projector...**, then choose it in the LUT row. **It must be made with 1.20.0**: it now keeps the correction file (.ccss) and meter mode it was made with, and the two runs below use exactly those.
2. **Color shift correction** (new): Settings › EBL (Valerion) › **Color shift correction**, directly under Deepest dimming. Enter, aim the meter, Enter again. It reads white, red, green and blue at 1.5x, 2x, 3x, 4x, 5x, 6x, 7x, 8x, 10x and 12x dimming and corrects each laser so the dimmed white keeps the full-laser white's colour. About 10 minutes.
3. **Deep dimming color correction** (new): the row below it. The same at 8x, 12x, 16x and 20x, about 5 minutes. Needed only for Deepest dimming 16x and 20x.

- Both new rows are greyed out, with the reason shown, until a LUT made with 1.20.0 is chosen and Laser projector is set to Valerion.
- No LUT is built or changed by them. The correction is saved in the player's settings on the PC and sent to the projector each time the player takes the laser. Nothing is saved on the projector.
- Both read 8x and 12x: the run made last decides those two levels.
- Each level's best of four rounds is kept; the last screen shows each level's distance from the full-laser white before and after.
- **Changed:** the 3D LUT calibration no longer measures the lasers at its end (1.16.0 to 1.19.2 did), and the laser numbers it saved (`valerion-laser.txt`) are no longer used. The Color shift correction replaces it: run it once.
- On one Valerion, with our own build: 1.5x to 12x were 0.0004 to 0.0087 u'v' off the full-laser white before the Color shift correction and 0.0002 to 0.0014 after. The Valerion shifts a little with heat (its uncorrected readings at 8x and 12x moved by up to 0.004 between two runs 15 minutes apart), so let it warm up first.

### EBL+ — Deepest dimming: 16x and 20x
- **Settings › EBL (Valerion) › Deepest dimming** now also offers **16x** and **20x**. They can be chosen only after the Deep dimming color correction has been run and saved; until then the row stops at 12x and says so.
- For this the program the player starts on the Valerion (version 105) no longer has a lowest laser current of its own. Levels under 12x had never been sent to a Valerion before 29 December 2026; on one unit the lasers stayed lit and every colour could be read at 16x and 20x (white 0.0149 and 0.0263 u'v' off before the correction, 0.0042 and 0.0013 after; real dimming 17.5x and 22.7x). Not tested on other units.
- Deeper gives darker blacks, but the picture is lifted more to make up for it.

### Tone models: Gen 1 / Gen 2
- **Settings › Picture › Zion ML Grade › Tone models: Gen 1 / Gen 2.** Gen 1 is as before and stays the default. Gen 2 uses the newer tone models of **Unplugged DTM by spedagadi** ([github.com/spedagadi/unplugged-dtm](https://github.com/spedagadi/unplugged-dtm), GPL-3.0-only), which that project calls a shipping candidate. Thank you, spedagadi.
- Only the three numbers the models give for gamma, highlight and shadow in Tone mode Auto change; nothing else in the grade is different. Our reading of the models was checked against that project's own published test values: 48 of 48 the same. How it looks against Gen 1 has not been judged on a projector yet.

### Smaller changes
- **ClipGuard on / off is remembered.** It starts the way you left it (before, it was on again at every start).
- **laser.log** is written by its own thread, so the laser loop no longer waits for the disk, and at 1 MB it is kept as `laser.old.log` instead of being deleted.

## New in 1.19.2

### Frame lock follows a change of refresh rate
- **Fixed:** when the display's refresh rate changed after frame lock had started (for example from 60 Hz to 24 Hz for the film), frame lock could keep timing the frames for the old rate. It now takes over the new rate once Windows' own setting agrees with what it measures; a single missed refresh still doesn't count.
- Found, fixed and tested by **greg1999** ([GitHub issue #2](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues/2)): with the fix their logs followed 23.976 and 24 Hz films. Thank you again!
- Compiled and checked here; not yet run on a projector here.

## New in 1.19.1

### EBL+: moving static in the black bars fixed (16-bit float)
- **Fixed:** with EBL+ on and 16-bit float, moving static could show in the black bars. The roll-off's maths turned pixels a touch below black into bright specks. Below where the roll-off starts it now leaves every pixel exactly as it is; bright pixels are handled as before. It did not show with 10-bit.
- Found, fixed and tested on a VMax by **greg1999** ([GitHub issue #2](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player/issues/2)). Thank you!
- The fix compiles and checks out here; not yet run on a projector here.

## New in 1.19.0

> The same changes as in our own build. Compiled and checked here, not yet tried on a projector. Both new settings are **Off** by default: nothing changes until you turn them on.

### EBL+ — new setting: Smooth deep scenes
- **Settings › EBL (Valerion) › Smooth deep scenes: Off / Mild / Strong.** With Lift Per area or AI per area, the deeper the dimming, the more evenly the lift is spread: dark areas get a share of the lift the bright ones get, so neighbouring areas differ less.
- Fewer halos and less flicker, a less processed look. The cost: some depth (dark areas sit a little brighter) and a little more visible grain in them.
- Nothing changes up to 2x dimming; the most at 12x. **Mild**: dark areas get up to half the lift. **Strong**: up to three quarters.
- Tested on 450 films at 8-12x with the TITAN's rules (halos / contrast / grain against Off): Mild 18.9 -> 9.8 / -0.22 stop / +13%; Strong 18.9 -> 5.7 / -0.37 stop / +20%. Not yet measured on a Valerion.
- No effect with Lift: Whole picture. The laser is not changed.

### New setting: Ignore subtitles (EBL and DBLE)
- **Settings › EBL (Valerion) › Ignore subtitles** and **Settings › DBLE (TITAN) › Ignore subtitles: Off / On.** Asked for by a user: subtitles that are part of the picture (burned into the film, or put in by a source before ClipGuard gets it) can make the laser rise.
- **On**: the measurements the dimming goes by leave out the black bars and the bottom 14% of the picture (the part EBL+'s lift per area already left out):
  - EBL+: its laser level and roll-off;
  - EBL off at cuts, EBL only in dark scenes, DBLE off at cuts, DBLE only in dark scenes: the level they go by;
  - DBLE: ClipGuard's estimate of DBLE's laser.
- Bright things in that strip (a lamp at the bottom of the picture) don't lift the laser either.
- **Laser off on black still counts subtitles**, so a subtitle on a black screen stays readable.
- The projector's own DBLE or EBL (without EBL+) still measures the whole picture it receives, subtitles included: this setting changes only what ClipGuard decides.
- Subtitles ClipGuard draws itself (from Plex or a file) never counted: they are drawn after the dimming has been measured.

## New in 1.18.1

> Asked for on AVS. Compiled and checked here, not yet tried on a film.

### Subtitles — smaller, and MPC-HC's Override placement
- **Settings › Subtitles › Subtitle size** now goes down to **25%** (was 50%). As before, it sizes subtitles that have no size of their own (SRT).
- **New: Override placement (Off / On), Horizontal position, Vertical position**, copied from MPC-HC (Options › Subtitles), with MPC-HC's defaults (50% / 90%) and its own code for placing them. On puts text subtitles (SRT, and ASS/SSA even with their own position) and DVD subtitles at that spot: lower the vertical position to lift subtitles off a bottom black bar. When On, it takes over from Subtitle position.
- **Blu-ray (PGS) subtitles are not moved**, the same as in MPC-HC.
- A placement change shows at once, on a separate subtitle file and on a subtitle track in the film. A size change shows at once on a separate subtitle file; a track in the film takes it the next time the track is chosen (as in 1.17.2).

## New in 1.18.0

> These are the same changes as in our own build. This public build was compiled and checked here, but has **not been run on a projector yet**. Your feedback (film, time in the film, what you saw) is how it gets better.

### EBL+ — new setting: Stay dark
- **Settings › EBL (Valerion) › Stay dark: Off / Mild / Strong / Max.** How much small bright areas (a lamp, a window, a flash) may lift the laser.
  - **Off** (default): as before, halfway between the area rule and the light the brightest 0.05% of the picture needs.
  - **Mild**: the area rule alone.
  - **Strong**: the area rule, and a bright area must be 3x bigger to lift the laser as much.
  - **Max**: 10x bigger.
- Darker blacks, but small highlights are shown dimmer. Measured over the whole of *Thunderbolts\** with the same rules on a TITAN (deepest dimming 12x; every frame's decision recorded):

  | Stay dark | Laser in dark scenes | Blacks darker | Small highlights dimmer (worst 10% of dark frames) |
  |---|---|---|---|
  | Off | 49% | – | – |
  | Mild | 45% | 9% | 0.3 stop |
  | Strong | 37.5% | 23% | 1 stop |
  | Max | 27% | 44% | 2 stops |

  Not yet measured on a Valerion.

### EBL+ — nothing restarts at a change of shot
- The laser, the lift per area, faces and people and the roll-off no longer start over at every change of shot: they flow through it. Past a change of shot a rise is spread over the look-ahead in small steps. Only a film start, a seek and the first picture after black start fresh (there the laser still rises 50%, 30%, 20% in the first three frames).
- Why: in flowing scenes every change of shot was a small restart, and the laser climbed in steps there.

### ML grade — no more bright frames at cuts
- **Fixed:** each frame was graded with the numbers of a frame 2 earlier (4 with RIFE). At a cut to a brighter shot, its first 2–4 frames got the old, darker shot's lift: a short bright burst (*Thor: Love and Thunder* 0:57:08.9: picture 7.6% → 37.4% for 4 frames → 29.1%). Now each frame waits until its own numbers are there and is graded with them, on every frame, not only at cuts.
- The picture is 2 frames later (4 with RIFE): 83 / 167 ms at 23.976. The sound, the subtitles and RIFE's motion check follow. The look-ahead stays 48 frames. With the ML grade off nothing changes.
- Tested in our own build: the *Thor* section played by itself in a test copy, all 7 bursting cuts became one clean step, RIFE on and off.

### TITAN — dynamic contrast forced off
- On a TITAN the player switches the projector's dynamic contrast off when it connects, at every film start, capture start and calibration, and reads it every 5 seconds while connected: if it is on again, it is switched off again. Every change is written to the log.
- Only on a TITAN, and only when the projector answers whether it is on or off; otherwise it is left alone. Found on a TITAN Noir Max; not tried on other firmware. In game mode the projector may refuse it: then it is logged and left.

### Fixes
- **A crash right after black** (in the ML grade's measurement of an all-black frame) is fixed.
- **The Valerion program is copied only to a Valerion.** The projector's model is asked again right before the copy (a player set to Valerion once copied it to a TITAN). On an XGIMI projector, our two Valerion files are removed if they were ever left there.
- **Calibration:** the laser dimming line in the calibration now follows the player while it runs, instead of showing only the answer from the start (it could warn that dimming wasn't off although it was a moment later).
- **Valerion colours while the laser moves (EBL+):** the program on the Valerion (version 104) no longer jumps its estimate of the laser's own temperature when the level changes; it eases in over about 20 s, as the laser itself does (metered on a VisionMaster Max: within 0.8 points in the first 20 s, was up to 4.6). An older version still running is replaced by itself.

### Screensaver
- After 3 minutes without a key, remote button or mouse input, on the menus only, a random film's backdrop from your Plex library fills the screen, a new one every 30 seconds. Never while a film plays, the capture card runs or a dialog is up. Any key, click or mouse move ends it (that first key only wakes it).

## New in 1.17.2

### Subtitles — set your own size, colour, font and position
- **New Subtitles settings** (Settings → Subtitles): the **size**, **colour**, **font** and **on-screen position** of subtitles that carry no style of their own (SRT files). This answers a request on AVS; the default size is a notch smaller than before too.
- Experimental, and not yet checked on a projector here — please say if the size or position looks off.

### EBL+ — faint moving speckle in near-black scenes fixed
- **Fixed:** with the lift on, scenes that are almost entirely black could show faint moving speckle, because the picture's darkest grain was lifted along with real detail. The lift now fades to nothing as a scene nears pure black, so the grain stays down and pure black stays black. Reported by a Valerion user on AVS.

## New in 1.17.1

- **Text subtitles (SRT) show now,** the ones inside the film and separate SRT files (reported on AVS). Before, nothing was drawn, in a window or fullscreen.
- Tested on a PC with a test film: started in a small window, at 3440x1440 and at 3840x2160. Not tested yet: HDR films, ASS / SSA / VTT files, a projector. If subtitles are still missing or look wrong, please send the film, the kind of subtitle and the engine log.
- Known, not fixed yet: resizing the window while a film plays leaves the picture at its old size.

## New in 1.17.0

### EBL+ (Valerion VisionMaster Max, experimental): the lift, retuned

> **Still experimental. Use at your own risk.** These changes were tested on film frames on a PC with the player's own code, and the same changes in our own build were watched on one Valerion. This public build itself has not been run on a projector yet. **Your feedback is how EBL+ gets better:** send the film, the time in the film and what you saw.

- **Lift: AI per area is now the default** (a choice you already saved stays). Whole picture, the traditional lift, and Per area are still there.
- **Cleaner edges around lifted areas:** fewer halos and less shimmer; gentle in fog and flat pictures.
- **Roll-off by the shot:** the room under the laser goes to the brightness levels that are really in the shot (all three lifts).
- **Whole people, not only faces,** keep the lift (AI per area).
- **Highlights kept** instead of cut, then rolled off (AI per area, Texture format 16-bit float).
- **Laser up faster after a cut** to a brighter shot (50%, 30%, 20% in the first three frames) and out of black.
- **A better cut finder,** for cuts between two dark or two similar shots.
- Tested on 436 films (450 sections, 1,344 moments), plus a fresh exam on 300 sections never used before. Every number, the films used and the known weak spots: README, "EBL+ (experimental)", and docs/EBL-plus-test-films.md.

### Plex
- **One library at a time** (suggested on AVS). Movies and TV Shows: OK on the tab opens Sort by, and with more than one library a **Library** list: All libraries, or one of them (trailers, test patterns, demos in their own library). Remembered.

### Laser projector
- **Wrong setting reminder:** if the player finds a Valerion while Laser projector is set to TITAN, or the other way round, it tells you on screen and on the Laser projector row.

### Picture
- **Texture format: 16-bit float by default.** "Auto" is gone; a saved Auto becomes 16-bit float. 8-bit and 10-bit are still there.
- **Colours no longer lean slightly green** with CfL and JointBilateral chroma upsampling: red and blue were about 1% low.
- **BT.2020 SDR and HLG** keep their colours when Output gamut is BT.2020.

### Fixed
- **At a film's start and after a seek** the first frames of the look-ahead were measured as black: the laser, cuts and faces read 0 there.
- **Film start:** the renderer's shaders are kept on disk and the LUT is read faster, so a film starts with fewer skipped frames (the first film after an update still builds them once).

## New in 1.16.3

- **Clear learned remote buttons** (suggested on AVS). **Settings › Clear learned buttons**: Enter, then Enter again, clears every learned button, back to no learned remote. To clear only some, run **Learn remote** and press **Delete** on the keyboard when it asks for those buttons. Waiting still keeps what a button had.

## New in 1.16.2

### EBL+ (Valerion VisionMaster Max, experimental)

> **Still experimental and not deeply tested.** AI per area and the new roll-off have not been tried on a Valerion yet: they were tested on film frames on a PC. Turn them off if anything looks wrong.

- **Lift: AI per area** (new, a third choice next to Whole picture and Per area). As Per area, and:
  - **faces keep all of the lift.** It looks for faces on the processor in every second frame, and follows them through the shot.
  - **the detail in dark areas is made stronger**, so it doesn't sink into the dimmed laser. Pure black stays black, film grain is left alone, and nothing gets more than the full lift.
  - It uses about 30 MB more video memory than Per area. Settings › EBL (Valerion) › **Lift**.
- **Highlights keep more detail.** The roll-off used to start at the same point in every picture. Now it starts where it keeps the most detail in each one. A bright face or white clothes that fit under the laser are no longer squeezed to make room for one tiny glint. In a test on 11,242 film frames at 12x: more detail in the bright areas (92% to 97%), the brightest small spots in a bright scene lose a little.

## Fixed in 1.16.2

- **Capture card sound about 2 seconds ahead of the picture** with **Look-ahead (Media Player)** on **48 frames** and a 23.976 fps source. Same cause as the film fix in 1.16.1, in the capture card's sound.

## Fixed in 1.16.1

- **Sound about 2 seconds ahead of the picture** with **Look-ahead (Media Player)** on **48 frames** and films at 23.976 fps. The player could miss how long the picture is held back, and then the sound stayed early until the player was restarted. If you use 48 frames, please update.
- The log now shows how long the picture and the sound are held back.

## New in 1.16.0

### Valerion VisionMaster Max: EBL+ (EXPERIMENTAL, use at your own risk)

> **EBL+ is experimental and has not been deeply tested.** It was built and tried on one projector for a short time. It takes direct control of the projector's laser. Expect rough edges, and turn it off if anything looks wrong. It's off unless you turn it on.

The player sets the laser for every frame itself, instead of the projector's own EBL. The look-ahead works out how much laser each frame needs and has it there before a bright shot needs it.

- **Dims to 5x, 8x (default), 10x or 12x**, and lifts the picture to match. Highlights roll off instead of clipping.
- **White keeps its colour.** Every level has its own red, green and blue, and they follow the laser's temperature.
- **Nothing is installed on the projector.** The player starts a small program there over USB debugging, which has to stay on.
- **Off by default.** Settings › EBL (Valerion) › **EBL+ (experimental)**. It needs Laser projector Valerion and a look-ahead over 12 frames. F6 shows what it's doing.
- **Colours made for your own projector:** with a meter, turn EBL+ on and run a full calibration. At the end it also measures your lasers, and EBL+ uses the result if it's better than the built-in numbers.
- **Good to know:** it was built and measured on one VisionMaster Max, at laser level 10. On another one, dark scenes can lean slightly to a colour until you calibrate. The timing was measured with the projector's Game mode off. The laser measurement at the end of a calibration has only been tested in a simulation, never with a real meter. This public version itself has not been run on a projector yet; the private version it comes from has. Other Valerion models are refused.
- The laser goes back to the projector when the player closes, if the player is gone for 5 seconds, or at 53 °C.

How to set it up: README, "EBL+ (experimental)".

### Picture
- **HDR films with a calibration LUT had shadows that were too dark.** The tone mapping writes a gamma 2.2 picture, and nothing turned it into the gamma the LUT was made for. With a 2.4 LUT, a 10% grey was shown as 8.1%. It's now converted. SDR films don't change. It needs a LUT made by this player's calibration in 1.3.0 or later.
- **RIFE 48p:** a 24.000 fps film on a 47.952 Hz screen lost a whole film frame about every 40 seconds. One frame is now shown a little shorter about every 20 seconds instead, and almost none are lost (in simulation: from 35 to 0.5 in 20 minutes).
- **Look-ahead: 48 frames** (about 2 seconds at 24p), after Ultra High Performance. It uses more video memory. The sound follows by itself.
- The first picture of a film stays still until the look-ahead is full, then plays on. Before, it ran and jumped back to the start.

### Calibration
- **Laser dimming goes off by itself.** When the player is connected to a TITAN or Valerion, a calibration switches DBLE or EBL (and EBL+) off first, checks that it's off, and puts it back when you close it.
- **Read again** at the primaries check now reads white and black again too.

### Also
- Closing the player always gives the projector's laser, DBLE and EBL back, and a "light on" that gets no answer is sent again until it does.
- A Plex server that doesn't answer is marked "not answering" and tried again by itself. Its films come back with it.
- Pausing or skipping during the refresh rate change at a film's start is kept.

