# MacText

Copy text from anywhere on your screen. Press **⇧⌘T**, drag over text in any app, image, video frame or PDF, and the recognised text is on your clipboard as plain text — on-device, typically within 0.1–0.4 seconds of letting go.

MacText runs quietly in the background: no Dock icon, no menu bar icon. It is a sibling of [MacFlow](../MacFlow) and uses the same glass design.

## Features

- **Global shortcut** ⇧⌘T (changeable). Press it again or press Esc to cancel.
- **Apple's own screenshot selection.** MacText opens the very same selection as ⇧⌘4 (via the system's `screencapture` tool): Apple's crosshair with coordinates, no dimming, Space to pick a whole window, Esc to cancel — on every display, Space and full-screen app. MacText hides its notices before the selection appears.
- **Instant copy.** Only Apple's hand-over and text recognition sit between letting go and the clipboard; Vision's models are loaded in the background at launch and after wake, so even the first scan is fast. Tables, lists and titles are analysed afterwards, for the result panel.
- **On-device OCR** with Apple Vision (accurate mode, language correction, automatic language detection). German, English, French and Italian are enabled by default; every language Vision supports on your Mac can be added. On macOS 26 and later, Vision's document analysis additionally reports tables, lists and titles.
- **Plain text on the clipboard.** Nothing else is written. If no text is found, the clipboard stays exactly as it was. A QR code or barcode with no text around it is copied as its content.
- **"Text copied" notice** with a **Show** button that opens the result panel:
  - **Modes:** Plain Text · Keep Layout · Single Paragraph (joins lines and resolves hyphenation) · Table (TSV or Markdown) · Markdown (lists and headings). Table and Markdown appear only when MacText actually found that structure.
  - **Editable text.** Your edits are kept per mode until you revert them.
  - **Detected items:** links, e-mail addresses, phone numbers and dates, plus QR code and barcode content, each with Open and/or Copy.
  - **Translate** with Apple's on-device Translation framework.
  - **Restore Previous Clipboard** puts back exactly what was on the clipboard before MacText copied (all items and types).
  - **History** of the last 20 scans, kept in memory only.
- **Keyboard** in the result panel:

  | Key | Action |
  |---|---|
  | Esc | Close |
  | ⌘C | Copy all, or the selection |
  | ⌘↩ | Copy and close |
  | Tab / ⇧Tab | Next / previous mode |
  | ← / → | Next / previous mode, when not editing |
  | ⌘1–⌘5 | Pick a mode |

### What OCR cannot do

OCR returns characters and their positions — not fonts, sizes, colours, bold or italic. MacText never pretends otherwise: every mode is plain text, and structure (paragraphs, indentation, tables, lists, headings) is derived from the layout of the text.

## Requirements

- Apple silicon Mac with macOS 15 or later (Liquid Glass on macOS 26+).
- **Screen Recording** permission (System Settings → Privacy & Security → Screen & System Audio Recording). macOS applies the permission only after a restart of MacText; the permission popup has a **Restart MacText** button.

## Install

1. Download `MacText-<version>.dmg` from the [Releases](https://github.com/graf-julian08/MacFlow/releases) page and check its SHA-256 checksum against the `.sha256` file.
2. Drag MacText into Applications and open it.
3. This build is signed with an Apple Development certificate, **not notarized**. The first time, macOS says it cannot verify the developer: click **Done**, open **System Settings → Privacy & Security**, click **Open Anyway** next to MacText and confirm.
4. Allow Screen Recording when asked, then click **Restart MacText**.

MacText opens at login (switch it off in its settings). Open MacText again at any time — from Finder, Spotlight or Launchpad — to see its settings: shortcut, login item, sounds, recognition languages, permission status and **Quit**.

### Shortcut conflicts

⇧⌘T is also "Reopen closed tab" in Safari, Chrome and Firefox. While MacText runs, the global shortcut takes precedence. If you rely on that browser shortcut, choose another one in MacText's settings (for example ⌃⇧⌘T). If macOS refuses a shortcut, MacText says so and keeps your previous one. macOS does not report shortcuts that another app has registered the same way, so if ⇧⌘T does nothing, pick a different one.

## Privacy

- Recognition runs entirely on your Mac. MacText makes no network connections.
- Apple's screenshot tool can only hand over a file. MacText gives it a fresh folder that only your user account can read (inside your private temporary folder, not synced or backed up), reads the image into memory the moment the tool finishes and deletes the file and folder immediately. Leftovers from a crash are removed at the next launch. Recognition itself works in memory only.
- Holding Control while selecting makes macOS copy the screenshot to the clipboard instead; MacText then reads it from there and replaces it with the text.
- The history and the clipboard backup live in memory and disappear when MacText quits.
- Settings (shortcut, languages, toggles) are stored in `~/Library/Preferences/com.mactext.app.plist`.

## Uninstall

1. Open MacText, click **Quit MacText**.
2. Delete `/Applications/MacText.app`.
3. Optional: delete `~/Library/Preferences/com.mactext.app.plist`, and remove MacText from System Settings → Privacy & Security → Screen & System Audio Recording and from General → Login Items.

## Build from source

```sh
cd MacText
swift test                      # unit and OCR tests
MACTEXT_UI_TESTS=1 swift test   # also tests that open windows on screen and capture it
./build.sh --install            # build, sign, install to /Applications and launch
./create-dmg.sh                 # disk image + SHA-256 checksum in release/
```

Builds go to `~/Library/Caches/MacText-build`, outside the (possibly synced) project folder. `build.sh` signs with a Developer ID identity if there is one (and notarizes when `NOTARY_PROFILE` names a `notarytool` keychain profile), otherwise with Apple Development, otherwise ad hoc. No credentials are stored in this repository.

### Project layout

| Path | Contents |
|---|---|
| `MacText/App` | entry point, app delegate, scan coordinator |
| `MacText/Capture` | hand-over from Apple's screenshot selection |
| `MacText/OCR` | Vision recognition, text formatting modes |
| `MacText/Core` | clipboard, hotkey, settings, permissions, data detection |
| `MacText/UI` | status notice (HUD), result panel, settings, permission popup |
| `MacTextTests` | unit, OCR and live-screen tests (incl. the full scan and clipboard restore) |

## License

MIT — see [LICENSE](LICENSE).
