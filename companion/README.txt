ClipGuard Laser (the laser app for the XGIMI TITAN)
===================================================
A small Android app the ClipGuard Media Player installs on the TITAN (Settings > Laser off on black > Laser app on
the projector). It takes the player's two TITAN switches over the home network in place of ADB: the light off / on
for Laser off on black (IDisplayManager 168) and DBLE off / on (IDisplayManager 172), plus the iris read / set calls
the player may use. Nothing else is accepted. Only a player that sends the pairing key made at install is answered.

The player and the app keep their clocks in step; each switch is sent about half a second ahead with the moment its
frame is shown, and the app makes the call then, so a slow moment on the network doesn't make it late.

ClipGuardLaser.apk is the built app the installer ships. build.sh builds it from src with the Android SDK; the
release is signed with ClipGuard's own key, which is not in this repository (sign a build of your own with yours).

valerion\ValerionLaser.java: EBL+'s program for the Valerion VisionMaster Max (1.16.0, experimental). Not an app: nothing is installed.
The player copies ClipGuardValerion.jar to /data/local/tmp and starts it with app_process over USB debugging, with a new key each time.
valerion/build.sh builds the jar.
