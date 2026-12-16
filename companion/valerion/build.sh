#!/bin/sh
# Builds ClipGuardValerion.jar (the Valerion's EBL+ program, not an installed app: no manifest, no signing).
# Needs a JDK and the Android SDK ($SDK: platforms;android-32 and build-tools;35.0.0), as companion/build.sh.
set -e
cd "$(dirname "$0")"
rm -rf out && mkdir -p out
javac -nowarn --release 8 -encoding UTF-8 -cp "$SDK/platforms/android-32/android.jar" -d out ValerionLaser.java
"$SDK/build-tools/35.0.0/d8" --release --min-api 31 --lib "$SDK/platforms/android-32/android.jar" --output ClipGuardValerion.jar out/*.class
echo BUILT
