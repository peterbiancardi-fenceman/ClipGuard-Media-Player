#!/bin/bash
# Builds ClipGuardLaser.apk (needs the Android SDK: platforms;android-32 and build-tools;35.0.0 in $SDK)
set -e
SDK=${SDK:-/opt/asdk}; BT=$SDK/build-tools/35.0.0; JAR=$SDK/platforms/android-32/android.jar
cd "$(dirname "$0")"; rm -rf out; mkdir -p out/classes
$BT/aapt2 link -o out/base.apk --manifest AndroidManifest.xml -I $JAR
javac -source 8 -target 8 -bootclasspath $JAR -classpath $JAR -d out/classes $(find src -name '*.java') 2>&1 | grep -v "warning\|^Picked\|^Note" || true
(cd out/classes && jar cf ../classes.jar .)
$BT/d8 --min-api 26 --lib $JAR --output out out/classes.jar
cp out/base.apk out/u.apk; (cd out && zip -q u.apk classes.dex)
$BT/zipalign -f 4 out/u.apk out/a.apk
$BT/apksigner sign --ks companion.keystore --ks-pass pass:clipguard --out ClipGuardLaser.apk out/a.apk
$BT/apksigner verify ClipGuardLaser.apk && echo BUILT
