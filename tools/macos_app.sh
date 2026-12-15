#!/bin/sh
# Makes Starter.app of a NativeAOT publish for macOS, signed ad hoc, the same way locally and in CI.
#   tools/macos_app.sh <publish folder> <output folder> [version]
# The starter finds startercfg/ and its native libraries beside its program (AppContext.BaseDirectory).
# Contents/MacOS holds only code, or the signature fails, so startercfg/ is in Resources with a link to
# it there. Started from the bundle, the starter takes the folder the bundle is in for the game folder.
set -eu

publish=$1
out=$2
version=${3:-0.0.0}
icon="$(dirname "$0")/../StarterNG/Assets/starter.ico"
app="$out/Starter.app"

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$publish/Starter" "$publish"/*.dylib "$app/Contents/MacOS/"
cp -R "$publish/startercfg" "$app/Contents/Resources/"
ln -s ../Resources/startercfg "$app/Contents/MacOS/startercfg"
sips -s format icns "$icon" --out "$app/Contents/Resources/starter.icns" > /dev/null

# The oldest macOS the program and its libraries were linked for.
minos=$(vtool -show-build "$app/Contents/MacOS/Starter" | awk '$1 == "minos" { print $2; exit }')

cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key>
    <string>pl</string>
    <key>CFBundleDisplayName</key>
    <string>MaSzyna Starter</string>
    <key>CFBundleExecutable</key>
    <string>Starter</string>
    <key>CFBundleIconFile</key>
    <string>starter.icns</string>
    <key>CFBundleIdentifier</key>
    <string>pl.eu07.starter</string>
    <key>CFBundleInfoDictionaryVersion</key>
    <string>6.0</string>
    <key>CFBundleName</key>
    <string>Starter</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>$version</string>
    <key>CFBundleVersion</key>
    <string>$version</string>
    <key>LSMinimumSystemVersion</key>
    <string>$minos</string>
    <key>NSHighResolutionCapable</key>
    <true/>
</dict>
</plist>
EOF
plutil -lint "$app/Contents/Info.plist" > /dev/null

# Ad hoc: Apple Silicon runs no unsigned code. The libraries first, then the bundle that holds them.
codesign --force --sign - "$app"/Contents/MacOS/*.dylib
codesign --force --sign - "$app"
codesign --verify --strict "$app"
