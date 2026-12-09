#!/usr/bin/env bash
# Build signe de l'APK. Toolchain utilisateur (aucun sudo), keystore dedie dans ./keystore (chmod 700).
set -euo pipefail
cd "$(dirname "$0")"
P="$PWD"; T="$P/toolchain"
export JAVA_HOME="$T/jdk" ANDROID_HOME="$T/sdk" PATH="$T/jdk/bin:$T/gradle/bin:$PATH"
echo "sdk.dir=$ANDROID_HOME" > local.properties
mkdir -p keystore && chmod 700 keystore
if [ ! -f keystore/proxkey-release.jks ]; then
  umask 077
  head -c 24 /dev/urandom | base64 | tr -d '/+=' > keystore/keystore.pass
  keytool -genkeypair -keystore keystore/proxkey-release.jks -alias proxkey -keyalg EC -groupname secp256r1 \
    -sigalg SHA256withECDSA -validity 9125 -dname "CN=Proximite PC, O=Enzo Koenig" \
    -storepass:file keystore/keystore.pass -keypass:file keystore/keystore.pass >/dev/null 2>&1
  chmod 600 keystore/*
  echo "keystore cree"
fi
export PXK_KEYSTORE="$P/keystore/proxkey-release.jks"
PXK_KS_PASS="$(cat keystore/keystore.pass)"; export PXK_KS_PASS
gradle --no-daemon -q assembleRelease
unset PXK_KS_PASS
APK="app/build/outputs/apk/release/app-release.apk"
OUT_NAME="${PXK_APK_NAME:-ProximitePC-1.2.0.apk}"
mkdir -p sortie && cp "$APK" "sortie/$OUT_NAME"
BT="$ANDROID_HOME/build-tools/34.0.0"
"$BT/apksigner" verify --print-certs "sortie/$OUT_NAME" | grep -E "Signer #1 certificate (DN|SHA-256)"
"$BT/aapt" dump badging "sortie/$OUT_NAME" | grep -E "^(package|sdkVersion|targetSdkVersion|application-label|uses-permission)"
sha256sum "sortie/$OUT_NAME"
echo BUILD_OK