import AppKit
import Carbon.HIToolbox
import XCTest
@testable import MacText

final class GeometryTests: XCTestCase {

    func testDisplayLocalRectOnMainScreen() {
        let screen = CGRect(x: 0, y: 0, width: 1512, height: 982)
        let rect = CGRect(x: 100, y: 700, width: 200, height: 50)   // AppKit, bottom-left origin
        XCTAssertEqual(Geometry.displayLocalRect(rect, screenFrame: screen), CGRect(x: 100, y: 232, width: 200, height: 50))
    }

    func testDisplayLocalRectOnSecondaryScreens() {
        // Screen left of and above the main screen (negative x, y above).
        let left = CGRect(x: -1920, y: 200, width: 1920, height: 1080)
        XCTAssertEqual(Geometry.displayLocalRect(CGRect(x: -1900, y: 1200, width: 100, height: 60), screenFrame: left),
                       CGRect(x: 20, y: 20, width: 100, height: 60))
        // Screen below the main screen (negative y).
        let below = CGRect(x: 0, y: -1440, width: 2560, height: 1440)
        XCTAssertEqual(Geometry.displayLocalRect(CGRect(x: 10, y: -1440, width: 30, height: 40), screenFrame: below),
                       CGRect(x: 10, y: 1400, width: 30, height: 40))
    }

    func testSelectionIsNormalisedAndClamped() {
        let bounds = CGRect(x: 0, y: 0, width: 100, height: 100)
        XCTAssertEqual(Geometry.selection(from: CGPoint(x: 80, y: 90), to: CGPoint(x: 20, y: 10), clampedTo: bounds),
                       CGRect(x: 20, y: 10, width: 60, height: 80))
        XCTAssertEqual(Geometry.selection(from: CGPoint(x: -50, y: 50), to: CGPoint(x: 150, y: 250), clampedTo: bounds),
                       CGRect(x: 0, y: 50, width: 100, height: 50))
        XCTAssertEqual(Geometry.selection(from: CGPoint(x: 5, y: 5), to: CGPoint(x: 5, y: 5), clampedTo: bounds).size, .zero)
    }

    func testPixelSizeUsesBackingScale() {
        XCTAssertTrue(Geometry.pixelSize(CGRect(x: 0, y: 0, width: 100.4, height: 20), scale: 2) == (201, 40))
        XCTAssertTrue(Geometry.pixelSize(CGRect(x: 0, y: 0, width: 1, height: 2), scale: 1) == (1, 2))
    }

    func testTinySelectionsAreRejected() {
        XCTAssertEqual(SelectionOverlay.minimumSide, 3)
    }
}

final class KeyComboTests: XCTestCase {

    func testStandardIsCommandShiftT() {
        let combo = KeyCombo.standard
        XCTAssertEqual(combo.keyCode, UInt32(kVK_ANSI_T))
        XCTAssertEqual(combo.displayString, "⇧⌘T")
        XCTAssertEqual(combo.carbonModifiers, UInt32(cmdKey | shiftKey))
        XCTAssertTrue(combo.isValidGlobalShortcut)
    }

    func testCanonicalOrderAndCarbonFlags() {
        let combo = KeyCombo(keyCode: UInt32(kVK_ANSI_2), modifiers: NSEvent.ModifierFlags([.command, .option, .control, .shift]).rawValue, key: "2")
        XCTAssertEqual(combo.displayString, "⌃⌥⇧⌘2")
        XCTAssertEqual(combo.carbonModifiers, UInt32(cmdKey | optionKey | controlKey | shiftKey))
    }

    func testShiftOnlyIsNotAGlobalShortcut() {
        XCTAssertFalse(KeyCombo(keyCode: 0, modifiers: NSEvent.ModifierFlags.shift.rawValue, key: "A").isValidGlobalShortcut)
        XCTAssertFalse(KeyCombo(keyCode: 0, modifiers: 0, key: "A").isValidGlobalShortcut)
        XCTAssertTrue(KeyCombo(keyCode: 0, modifiers: NSEvent.ModifierFlags.option.rawValue, key: "A").isValidGlobalShortcut)
    }

    func testCodableRoundTripIgnoresDeviceFlags() throws {
        let raw = NSEvent.ModifierFlags([.command, .shift, .capsLock, .numericPad]).rawValue
        let combo = KeyCombo(keyCode: 17, modifiers: raw, key: "T")
        let decoded = try JSONDecoder().decode(KeyCombo.self, from: JSONEncoder().encode(combo))
        XCTAssertEqual(decoded, combo)
        XCTAssertEqual(decoded.flags, [.command, .shift])
        XCTAssertEqual(decoded.displayString, "⇧⌘T")
    }

    func testFromEvent() throws {
        func event(_ code: UInt16, _ chars: String, _ flags: NSEvent.ModifierFlags) -> NSEvent {
            NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil,
                             characters: chars, charactersIgnoringModifiers: chars, isARepeat: false, keyCode: code)!
        }
        XCTAssertEqual(KeyCombo.from(event(UInt16(kVK_ANSI_T), "t", [.command, .shift])), .standard)
        XCTAssertEqual(KeyCombo.from(event(UInt16(kVK_F5), "\u{F708}", [.control]))?.key, "F5")
        XCTAssertEqual(KeyCombo.from(event(UInt16(kVK_Space), " ", [.option]))?.key, "Space")
        XCTAssertNil(KeyCombo.from(event(UInt16(kVK_Shift), "", [.shift])))
    }

    @MainActor
    func testRegisterRejectsInvalidAndKeepsPrevious() throws {
        let manager = HotkeyManager.shared
        let previous = manager.combo
        XCTAssertThrowsError(try manager.register(KeyCombo(keyCode: 0, modifiers: NSEvent.ModifierFlags.shift.rawValue, key: "A")))
        XCTAssertEqual(manager.combo, previous)
    }

    @MainActor
    func testRegisterAndUnregisterUnusualCombo() throws {
        // ⌃⌥⇧⌘F19 is practically never taken.
        let combo = KeyCombo(keyCode: UInt32(kVK_F19), modifiers: NSEvent.ModifierFlags([.control, .option, .shift, .command]).rawValue, key: "F19")
        try HotkeyManager.shared.register(combo)
        XCTAssertEqual(HotkeyManager.shared.combo, combo)
        HotkeyManager.shared.refresh()
        XCTAssertEqual(HotkeyManager.shared.combo, combo)
        HotkeyManager.shared.unregister()
        XCTAssertNil(HotkeyManager.shared.combo)
    }
}

final class ClipboardTests: XCTestCase {

    private var pasteboard: NSPasteboard!

    override func setUp() {
        pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        pasteboard.clearContents()
    }

    override func tearDown() {
        pasteboard.releaseGlobally()
    }

    func testWriteIsPlainTextOnly() {
        XCTAssertTrue(Clipboard.write("Grüße — ß", to: pasteboard))
        XCTAssertEqual(pasteboard.string(forType: .string), "Grüße — ß")
        XCTAssertEqual(pasteboard.pasteboardItems?.count, 1)
        // Only the plain-text type (plus its legacy alias that AppKit adds).
        XCTAssertEqual(pasteboard.types?.filter { $0 != .string && $0.rawValue != "NSStringPboardType" }, [])
        XCTAssertNil(pasteboard.data(forType: .rtf))
    }

    func testSnapshotAndRestoreKeepAllItemsAndTypes() {
        let first = NSPasteboardItem()
        first.setString("hello", forType: .string)
        first.setData(Data("{\\rtf1 hello}".utf8), forType: .rtf)
        let second = NSPasteboardItem()
        second.setString("https://example.com", forType: .URL)
        pasteboard.writeObjects([first, second])

        let snapshot = Clipboard.snapshot(pasteboard)
        XCTAssertNotNil(snapshot)
        XCTAssertFalse(snapshot!.isEmpty)

        Clipboard.write("OCR text", to: pasteboard)
        XCTAssertEqual(pasteboard.string(forType: .string), "OCR text")

        XCTAssertTrue(Clipboard.restore(snapshot!, to: pasteboard))
        let items = pasteboard.pasteboardItems ?? []
        XCTAssertEqual(items.count, 2)
        XCTAssertEqual(items[0].string(forType: .string), "hello")
        XCTAssertEqual(items[0].data(forType: .rtf), Data("{\\rtf1 hello}".utf8))
        XCTAssertEqual(items[1].string(forType: .URL), "https://example.com")
    }

    func testEmptyClipboardRestoresToEmpty() {
        let snapshot = Clipboard.snapshot(pasteboard)!
        XCTAssertTrue(snapshot.isEmpty)
        Clipboard.write("x", to: pasteboard)
        XCTAssertTrue(Clipboard.restore(snapshot, to: pasteboard))
        XCTAssertNil(pasteboard.string(forType: .string))
        XCTAssertTrue(pasteboard.pasteboardItems?.isEmpty ?? true)
    }

    func testOversizedSnapshotIsRefused() {
        let item = NSPasteboardItem()
        item.setData(Data(count: Clipboard.maximumSnapshotBytes + 1), forType: .tiff)
        pasteboard.writeObjects([item])
        XCTAssertNil(Clipboard.snapshot(pasteboard))
    }
}

final class DataDetectionTests: XCTestCase {

    func testFindsLinksEmailsPhonesAndDates() {
        let text = """
        Visit https://www.apple.com/de/ or write to info@example.org.
        Call +41 44 668 18 00 on 24 December 2026.
        """
        let items = DataDetection.items(in: text)
        let kinds = Dictionary(grouping: items, by: \.kind)
        XCTAssertEqual(kinds[.link]?.first?.url?.absoluteString, "https://www.apple.com/de/")
        XCTAssertEqual(kinds[.email]?.first?.text, "info@example.org")
        XCTAssertEqual(kinds[.email]?.first?.url?.scheme, "mailto")
        XCTAssertEqual(kinds[.phone]?.first?.url?.absoluteString, "tel:+41446681800")
        XCTAssertNotNil(kinds[.date]?.first)
        XCTAssertNil(kinds[.date]?.first?.url)
    }

    func testDeduplicatesAndHandlesEmptyText() {
        XCTAssertEqual(DataDetection.items(in: "https://a.example https://a.example").filter { $0.kind == .link }.count, 1)
        XCTAssertTrue(DataDetection.items(in: "").isEmpty)
        XCTAssertTrue(DataDetection.items(in: "Nur gewöhnlicher Text ohne Daten").isEmpty)
    }
}

@MainActor
final class HistoryTests: XCTestCase {

    private func scan(_ text: String) -> Scan {
        let result = OCRResult(lines: [Fixture.line(text, x: 0, y: 0)], structure: nil, codes: [], imageSize: CGSize(width: 10, height: 10))
        return Scan(date: Date(), result: result, formatted: TextFormatter.format(result), copiedText: text)
    }

    func testKeepsNewestFirstAndLimit() {
        let history = ScanHistory(limit: 20)
        for i in 0..<25 { history.add(scan("scan \(i)")) }
        XCTAssertEqual(history.scans.count, 20)
        XCTAssertEqual(history.scans.first?.copiedText, "scan 24")
        XCTAssertEqual(history.scans.last?.copiedText, "scan 5")
        history.clear()
        XCTAssertTrue(history.scans.isEmpty)
    }

    func testDefaultHistorySizeIsTwenty() {
        XCTAssertEqual(AppSettings.shared.historySize, 20)
        XCTAssertEqual(ScanCoordinator.shared.history.limit, 20)
    }

    func testSummary() {
        XCTAssertEqual(ScanCoordinator.summary("Hallo Welt\nZweite Zeile"), "4 words · 2 lines — Hallo Welt")
        XCTAssertEqual(ScanCoordinator.summary("Ein"), "1 word · 1 line — Ein")
    }

    func testSettingsDefaultsAndPersistence() throws {
        let suite = "MacTextTests-\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let settings = AppSettings(defaults: defaults)
        XCTAssertEqual(settings.hotkey, .standard)
        XCTAssertTrue(settings.automaticLanguageDetection)
        XCTAssertEqual(settings.recognitionOptions.languages.prefix(4).sorted(), ["de-DE", "en-US", "fr-FR", "it-IT"].filter(TextRecognizer.supportedLanguages.contains).sorted())
        let combo = KeyCombo(keyCode: 1, modifiers: NSEvent.ModifierFlags([.command, .option]).rawValue, key: "S")
        settings.hotkey = combo
        settings.languages = ["en-US"]
        settings.automaticLanguageDetection = false
        let reloaded = AppSettings(defaults: defaults)
        XCTAssertEqual(reloaded.hotkey, combo)
        XCTAssertEqual(reloaded.languages, ["en-US"])
        XCTAssertFalse(reloaded.automaticLanguageDetection)
    }
}

/// The selection looks like macOS screenshots: no dimming, system crosshair.
@MainActor
final class OverlayLookTests: XCTestCase {

    private func render(_ view: NSView) -> NSBitmapImageRep {
        let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
        view.cacheDisplay(in: view.bounds, to: rep)
        return rep
    }

    private func maxAlpha(_ rep: NSBitmapImageRep, in rect: CGRect) -> CGFloat {
        var result: CGFloat = 0
        let scale = CGFloat(rep.pixelsWide) / rep.size.width
        let step = 7
        for y in stride(from: Int(rect.minY * scale), to: Int(rect.maxY * scale), by: step) {
            for x in stride(from: Int(rect.minX * scale), to: Int(rect.maxX * scale), by: step) {
                // NSBitmapImageRep rows start at the top.
                result = max(result, rep.colorAt(x: x, y: rep.pixelsHigh - 1 - y)?.alphaComponent ?? 0)
            }
        }
        return result
    }

    func testScreenIsNotDimmedBeforeOrAroundTheSelection() throws {
        let screen = try XCTUnwrap(NSScreen.main)
        let view = OverlayView(frame: NSRect(x: 0, y: 0, width: 400, height: 300), screen: screen)
        XCTAssertLessThanOrEqual(maxAlpha(render(view), in: view.bounds), 2.0 / 255.0, "idle overlay must be invisible")

        let window = NSWindow(contentRect: view.frame, styleMask: .borderless, backing: .buffered, defer: true)
        window.contentView = view
        func event(_ type: NSEvent.EventType, _ p: CGPoint) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: p, modifierFlags: [], timestamp: 0, windowNumber: window.windowNumber,
                               context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        }
        view.mouseDown(with: event(.leftMouseDown, CGPoint(x: 100, y: 100)))
        view.mouseDragged(with: event(.leftMouseDragged, CGPoint(x: 200, y: 180)))
        let rep = render(view)
        XCTAssertGreaterThan(maxAlpha(rep, in: CGRect(x: 120, y: 120, width: 60, height: 40)), 0.2, "selection is shown")
        XCTAssertLessThanOrEqual(maxAlpha(rep, in: CGRect(x: 0, y: 0, width: 90, height: 300)), 2.0 / 255.0, "outside stays clear")
        XCTAssertLessThanOrEqual(maxAlpha(rep, in: CGRect(x: 0, y: 200, width: 400, height: 100)), 2.0 / 255.0, "outside stays clear")
        view.mouseUp(with: event(.leftMouseUp, CGPoint(x: 200, y: 180)))
        XCTAssertLessThanOrEqual(maxAlpha(render(view), in: view.bounds), 2.0 / 255.0, "cleared after mouse-up")
    }

    func testSurfaceStillCatchesClicks() {
        // 1/255 is the smallest non-zero alpha: invisible, but not click-through.
        XCTAssertEqual(OverlayView.surfaceAlpha * 255, 1, accuracy: 0.0001)
    }

    func testUsesTheSystemScreenshotCrosshair() {
        XCTAssertTrue(ScreenshotCursor.isSystemCursor, "system screenshot cursor not found")
        XCTAssertEqual(ScreenshotCursor.shared.hotSpot, NSPoint(x: 15, y: 15))
        XCTAssertEqual(ScreenshotCursor.shared.image.size, NSSize(width: 32, height: 32))
    }
}
