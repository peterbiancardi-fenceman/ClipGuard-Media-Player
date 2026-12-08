**ClipGuard Media Player 1.14.0.** Download **ClipGuard Media Player Setup 1.14.0.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

## New in 1.14.0

### Video Processor: the full 24-frame look-ahead, with the sound in sync

New setting: **Capture sound** (Settings › Video Processor).

- **Receiver** (default; the capture card after your receiver): as before. Your receiver plays the sound, bitstream and Atmos included. Look-ahead for capture stays at most 12 frames, because the receiver's own lip-sync delay has to cover it.
- **This PC** (your source straight into the capture card): set your source to send **7.1 or 5.1 PCM**. The capture card takes the sound in with the picture, and this PC plays it, delayed by exactly as long as the picture spends in the PC. The Video Processor then works like files: the full 24-frame look-ahead, laser off on black, DBLE off at cuts and DBLE only in dark scenes, all with the same settings as files. One lip sync setting covers both. Leave your receiver on the PC's input.

**Why.** With the capture card after the receiver, the receiver plays the sound, and a receiver can only delay sound by a limited amount (often around 250 ms). That capped capture sources at a few frames of look-ahead, while files got the full second. The features that matter most, full fade to black and DBLE off at cuts, need that second: the projector takes up to 0.7 s to act on a command, so ClipGuard has to see what's coming and send it early.

With the source going straight into the capture card and sending multichannel PCM, the PC can delay the sound by exactly the picture's time, however long that is. Capture cards can't take Dolby or DTS bitstream, so the source decodes the sound itself. **You give up Atmos height channels to get the full look-ahead.** You keep the 7.1 bed, and your receiver's upmixer can still fill the height speakers, but not with the film's actual Atmos objects. If Atmos matters more to you than full fade to black on your capture source, choose Receiver.

### Capture sound fixes
- **No more broken-up sound.** The capture card delivers sound one video frame at a time (about 42 ms at 24p). The old code cut or went silent almost every frame. The PC and the card also run on slightly different clocks, so the sound is now resampled by a tiny amount (at most 0.1%, inaudible) to follow the card's clock, with no cuts or gaps.
- **Held by the picture's real time.** The sound delay follows what the picture actually goes through in the PC (capture, processing, look-ahead, RIFE 48p), measured every frame, plus your lip sync setting (This PC) or Game audio delay (Receiver).
- **Large offsets fixed at once.** After the source starts or changes format, the card can deliver a burst of sound. That's now corrected within a second instead of drifting back over minutes.
- **Clean start.** The sound starts once the delay has settled, so there's no skipping in the first seconds; expect a second or two of silence instead.

### Also
- Home: Continue Watching keeps its HDR tags after it reloads.
