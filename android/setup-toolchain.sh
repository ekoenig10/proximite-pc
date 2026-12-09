#!/usr/bin/env bash
# Installe JDK 17, Android SDK (cmdline-tools, platform 34, build-tools 34) et Gradle 8.7
# au niveau utilisateur dans ~/projets/ble-proximite-android/toolchain. Aucun sudo.
set -euo pipefail
T="$HOME/projets/ble-proximite-android/toolchain"
mkdir -p "$T" && cd "$T"
if [ ! -x jdk/bin/java ]; then
  curl -fsSL -o jdk.tgz "https://api.adoptium.net/v3/binary/latest/17/ga/linux/x64/jdk/hotspot/normal/eclipse"
  mkdir -p jdk && tar xzf jdk.tgz -C jdk --strip-components=1 && rm jdk.tgz
fi
export JAVA_HOME="$T/jdk" PATH="$T/jdk/bin:$PATH"
if [ ! -x sdk/cmdline-tools/latest/bin/sdkmanager ]; then
  curl -fsSL -o clt.zip "https://dl.google.com/android/repository/commandlinetools-linux-11076708_latest.zip"
  mkdir -p sdk/cmdline-tools && unzip -q clt.zip -d sdk/cmdline-tools && mv sdk/cmdline-tools/cmdline-tools sdk/cmdline-tools/latest && rm clt.zip
fi
export ANDROID_HOME="$T/sdk"
yes | sdk/cmdline-tools/latest/bin/sdkmanager --sdk_root="$ANDROID_HOME" --licenses >/dev/null || true
sdk/cmdline-tools/latest/bin/sdkmanager --sdk_root="$ANDROID_HOME" "platforms;android-34" "build-tools;34.0.0" >/dev/null
if [ ! -x gradle/bin/gradle ]; then
  curl -fsSL -o gradle.zip "https://services.gradle.org/distributions/gradle-8.7-bin.zip"
  unzip -q gradle.zip && mv gradle-8.7 gradle && rm gradle.zip
fi
java -version 2>&1 | head -1
gradle/bin/gradle --version | grep -E "^Gradle"
ls sdk/build-tools sdk/platforms
echo TOOLCHAIN_OK