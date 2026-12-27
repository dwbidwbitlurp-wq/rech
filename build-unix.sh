#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
set -euo pipefail
cd "$(dirname "$0")"
version=2.3.1
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
mkdir -p dist "$stage/models"
shasum -a 256 -c weights.sha256
for model in en-ru-uk.tzf silero_vad.onnx tinypar.tpar; do
  gzip -dc "weights/$model.gz" > "$stage/models/$model"
done
(cd "$stage" && shasum -a 256 -c -) < models.sha256
if [[ $(uname) == Darwin ]]; then export MACOSX_DEPLOYMENT_TARGET=13.0; fi
export CARGO_TARGET_DIR="$stage/cargo"
export RUSTFLAGS="--remap-path-prefix=$PWD=project --remap-path-prefix=$(rustc --print sysroot)=rust"
cargo build --locked --offline --release --manifest-path src/engine/Cargo.toml
engine=$CARGO_TARGET_DIR/release/rech-asr
notices=(LICENSE THIRD_PARTY_NOTICES.md docs/LICENSE-Silero.txt models.sha256)
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64|Darwin-x86_64)
    app="$stage/Rech.app/Contents"
    res="$app/Resources"
    mkdir -p "$res"/{en,ru}.lproj "$app/MacOS"
    cp macos/Info.plist "$app/Info.plist"
    plutil -lint "$app/Info.plist"
    cp "${notices[@]}" "$res/"
    mv "$stage/models" "$res/"
    echo '"NSMicrophoneUsageDescription" = "Речь использует микрофон для локальной диктовки, когда вы начинаете запись.";' > "$res/ru.lproj/InfoPlist.strings"
    echo '"NSMicrophoneUsageDescription" = "Rech uses the microphone for offline dictation when you start recording.";' > "$res/en.lproj/InfoPlist.strings"
    icons="$stage/AppIcon.iconset"
    mkdir "$icons"
    for n in 16 32 128 256 512; do
      sips -z "$n" "$n" docs/icon.png --out "$icons/icon_${n}x${n}.png" >/dev/null
      sips -z $((2*n)) $((2*n)) docs/icon.png --out "$icons/icon_${n}x${n}@2x.png" >/dev/null
    done
    iconutil -c icns "$icons" -o "$res/AppIcon.icns"
    install -m755 "$engine" "$app/MacOS/rech-asr"
    swiftc -swift-version 5 -O -target "$(uname -m)-apple-macos13.0" macos/*.swift -o "$app/MacOS/Rech"
    codesign --force --sign - "$app/MacOS/rech-asr"
    codesign --force --sign - "$stage/Rech.app"
    codesign --verify --deep --strict --verbose=2 "$stage/Rech.app"
    ditto -c -k --norsrc --keepParent "$stage/Rech.app" "dist/Rech-$version-macos-$(uname -m).zip"
    ;;
  Linux-x86_64)
    deb="$stage/package"
    dest="$deb/usr/lib/rech"
    mkdir -p "$dest" "$deb/DEBIAN" "$deb/usr/bin" "$deb/usr/share/"{applications,pixmaps}
    install -m644 linux/control "$deb/DEBIAN/control"
    install -m644 "${notices[@]}" linux/{app,keys,store,engine}.py "$dest/"
    install -m755 "$engine" "$dest/rech-asr"
    mv "$stage/models" "$dest/"
    install -m755 linux/rech "$deb/usr/bin/"
    install -m644 linux/rech.desktop "$deb/usr/share/applications/"
    install -m644 docs/icon.png "$deb/usr/share/pixmaps/rech.png"
    find "$deb" -type d -exec chmod 755 {} +
    chmod 644 "$dest"/models/*
    dpkg-deb -Zgzip --root-owner-group --build "$deb" "dist/Rech-$version-linux-amd64.deb"
    ;;
  *) echo 'Unsupported platform' >&2; exit 1 ;;
esac
