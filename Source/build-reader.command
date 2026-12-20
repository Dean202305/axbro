#!/bin/zsh
set -eu
cd "$(dirname "$0")/.."
APP="Runtime/axbro 额度助手.app"
mkdir -p "$APP/Contents/MacOS" .build
for arch in x86_64 arm64; do
 xcrun swiftc -parse-as-library -O -whole-module-optimization -target "$arch-apple-macosx13.0" Source/{DesktopQuota,QuotaReader}.swift -o ".build/QuotaReader-$arch" -framework AppKit
done
lipo -create .build/QuotaReader-{x86_64,arm64} -output "$APP/Contents/MacOS/QuotaReader"
cat > "$APP/Contents/Info.plist" <<'XML'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.dean.axbro.QuotaReader</string>
<key>CFBundleExecutable</key><string>QuotaReader</string>
<key>CFBundleName</key><string>axbro 额度助手</string>
<key>CFBundleDisplayName</key><string>axbro 额度助手</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleVersion</key><string>1</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>LSUIElement</key><true/>
<key>LSMinimumSystemVersion</key><string>13.0</string>
</dict></plist>
XML
codesign -s - --force "$APP"
codesign --verify --strict "$APP"
