#!/bin/bash
# Packages release/MacText.app into a drag-to-install disk image and writes
# its SHA-256 checksum next to it. Run ./build.sh first. With a Developer ID
# identity and NOTARY_PROFILE set, the DMG is signed and notarized as well.
set -euo pipefail

APP_NAME="MacText"
DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP="$DIR/release/$APP_NAME.app"
VERSION="$(/usr/libexec/PlistBuddy -c 'Print CFBundleShortVersionString' "$APP/Contents/Info.plist")"
DMG="$DIR/release/$APP_NAME-$VERSION.dmg"
STAGE="$(mktemp -d /tmp/MacText-dmg.XXXXXX)"
KIND="$(cat "$DIR/release/.signing-kind" 2>/dev/null || echo unknown)"

[[ -d "$APP" ]] || { echo "✗ $APP not found — run ./build.sh first."; exit 1; }
# The project folder may be synced; File Provider metadata is not part of the
# signature, so verify a clean copy.
ditto --noextattr --norsrc "$APP" "$STAGE/$APP_NAME.app"
xattr -cr "$STAGE/$APP_NAME.app"
codesign --verify --strict "$STAGE/$APP_NAME.app"
ln -s /Applications "$STAGE/Applications"

if [[ "$KIND" == "Developer ID" ]]; then
  OPEN_NOTE="Double-click MacText in Applications. It is signed and notarized by Apple."
else
  OPEN_NOTE="This copy is not notarized by Apple, so macOS asks once:
   • Double-click MacText in Applications. If macOS says it cannot verify
     the developer, click “Done”.
   • Open System Settings → Privacy & Security, scroll down and click
     “Open Anyway” next to MacText, then confirm with “Open”.
   macOS remembers this; you only do it once."
fi

cat > "$STAGE/Read Me.txt" <<README
MacText $VERSION — copy text from anywhere on your screen
=========================================================

INSTALL
1. Drag MacText onto the Applications folder in this window.
2. $OPEN_NOTE
3. Allow Screen Recording when MacText asks (System Settings → Privacy &
   Security → Screen & System Audio Recording), then click
   “Restart MacText”.
MacText runs in the background — no Dock or menu bar icon. It opens
automatically at login. Open MacText again to see its settings.

USE
Press ⇧⌘T, then drag over any text. It is recognised on-device and
copied to the clipboard as plain text. The selection is Apple's own (as
for ⇧⌘4); Esc cancels.
Click “Show” on the notice to switch between Plain Text, Keep Layout,
Single Paragraph, Table and Markdown, edit, translate or restore the
previous clipboard. The shortcut can be changed in the settings.

REQUIREMENTS
• Apple silicon Mac, macOS 15 or later (Liquid Glass on macOS 26+).
• Screen Recording permission.

PRIVACY
Everything runs locally; MacText makes no network connections. Apple's
screenshot tool hands the image over as a file in a private folder that
only you can read; MacText reads it into memory and deletes it at once.
Recent scans are kept in memory only and are gone when MacText quits.
README

rm -f "$DMG" "$DMG.sha256"
hdiutil create -volname "$APP_NAME $VERSION" -srcfolder "$STAGE" -ov -format UDZO -fs HFS+ "$DMG" >/dev/null
rm -rf "$STAGE"

if [[ "$KIND" == "Developer ID" ]]; then
  IDENTITY="$(security find-identity -v -p codesigning | awk -F'"' '/Developer ID Application/ {print $2; exit}')"
  codesign --force --sign "$IDENTITY" --timestamp "$DMG"
  if [[ -n "${NOTARY_PROFILE:-}" ]]; then
    xcrun notarytool submit "$DMG" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$DMG"
  fi
fi

# Verify the app inside the image.
MNT="$(mktemp -d /tmp/MacText-verify.XXXXXX)"
# "diskutil image" is the current tool (macOS 26+); hdiutil on older systems.
if diskutil image attach --mountOptions nobrowse --readOnly --mountPoint "$MNT" "$DMG" >/dev/null 2>&1; then :; else
  hdiutil attach -nobrowse -readonly -mountpoint "$MNT" "$DMG" >/dev/null
fi
codesign --verify --strict "$MNT/$APP_NAME.app"
diskutil eject "$MNT" >/dev/null

(cd "$DIR/release" && shasum -a 256 "$(basename "$DMG")" > "$(basename "$DMG").sha256")
echo "✓ $DMG ($(du -h "$DMG" | cut -f1), $KIND)"
echo "  SHA-256: $(cut -d' ' -f1 "$DMG.sha256")"
