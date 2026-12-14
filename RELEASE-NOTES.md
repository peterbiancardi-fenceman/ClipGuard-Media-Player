**ClipGuard Media Player 1.15.0.** Download **ClipGuard Media Player Setup 1.15.0.exe** below and run it (no administrator rights needed). It installs over earlier versions and keeps your settings. See the [README](https://github.com/peterbiancardi-fenceman/ClipGuard-Media-Player#readme) for requirements, setup, keys, the remote and the mouse.

## New in 1.15.0

### TITAN: a more accurate predictive model

The **Titan Noir Max DBLE High (Predictive)** model is now based on confirmed DBLE behaviour, not only on meter readings:

- **Lowest DBLE level 20%** (was 23%).
- **Small lights handled the way DBLE does it.** Tiny lights (under about 0.05% of the screen) don't move DBLE at all; a light around 0.1% of the screen pulls it most of the way up; 1% or more pulls it all the way.
- **Rise speed depends on how big the bright area is.** Half the screen or more: at once. About 10% of the screen: about 0.6 s. 1% or less: about 2.5 s.
- **Falls take 2.5 s.**
- **The first frame of a rise is protected** (DBLE is assumed to act a frame late, the safe side).

DBLE Low (Predictive) is unchanged.

### TITAN: the laser app (new, optional)

A small app that ClipGuard installs on the TITAN, so the player's projector commands no longer go over ADB.

**What it does.** It takes the player's two TITAN switches over your home network: the light off / on for **Laser off on black**, and DBLE off / on for **DBLE off at cuts** and **DBLE only in dark scenes**. Nothing else is accepted, and it only answers the PC it was paired with (a key made when you install it).

**Why.** Over ADB, every command is sent at the moment it's needed and has to cross the network before the projector acts. Wi-Fi isn't steady: a command that usually takes a few milliseconds sometimes takes a few hundred, and the switch lands late. With the app, the player and the projector keep their clocks in step, and each switch is sent **about half a second ahead**, together with the exact moment its frame is shown. The app holds it and makes the call at that moment. A slow moment on the network no longer makes a switch late.

**How the player decides.** Nothing about the decisions changes: the look-ahead works out exactly the same switches with your same settings, only further ahead (the next 12 frames). If the plan changes (a cut, more frames measured), a switch already sent is cancelled and replaced. Pause, menus, seeking and stopping cancel everything queued, and the player then works as before.

**If the app doesn't answer,** the player uses ADB, as before. Nothing breaks.

**To install:** with the TITAN connected (Laser projector TITAN, ADB over network on), go to **Settings › Laser off on black › Laser app on the projector** and press **Right**. Left removes it. ADB is only needed for the install.

**On the banner (F6):** `Laser via app, N ms` (the time for the last switch to reach the app) or `Laser via ADB, N ms` when the app isn't in use. Every switch is in laser.log.

**After installing:** switches can land a little earlier than over ADB. Watch one fade to black and adjust **Laser off timing** if needed.

### Valerion: EBL off at cuts and EBL only in dark scenes (test)

New section **Settings › EBL (Valerion)**, the Valerion's own copy of the TITAN's DBLE switches, with its own values (taken from your DBLE rows the first time):

- **EBL off at cuts (Valerion)**, with **EBL off early by** and **EBL back on after**. EBL is switched off just before a brighter shot that the dimming isn't ready for, which fixes clipping like the Tron headlight, then back on once the shot is running.
- **EBL only in dark scenes (Valerion)**, with **Dark scene below**.

EBL off is the projector's own Off; back on is the EBL level the projector had when the player connected (Low, Medium or High). Needs Laser projector Valerion with ADB on. The banner shows EBL off (cut), EBL off (not dark) or EBL on, and the EBL level.
