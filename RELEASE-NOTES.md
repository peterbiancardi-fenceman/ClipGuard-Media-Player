**ClipGuard Media Player 1.17.2.** Download **ClipGuard Media Player Setup 1.17.2.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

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

