import AppKit
import XCTest
@testable import MacText

/// The hand-over from Apple's screenshot tool (no screen needed).
@MainActor
final class CaptureHandoverTests: XCTestCase {

    func testPrivateFolderIsUserOnlyAndLeftoversAreRemoved() throws {
        let folder = try CaptureSession.makePrivateFolder()
        let attributes = try FileManager.default.attributesOfItem(atPath: folder.path)
        XCTAssertEqual((attributes[.posixPermissions] as? NSNumber)?.intValue, 0o700)
        XCTAssertTrue(folder.path.hasPrefix(FileManager.default.temporaryDirectory.path))
        CaptureSession.removeLeftovers()
        XCTAssertFalse(FileManager.default.fileExists(atPath: folder.path))
    }

    func testImageFromClipboardWhenControlWasHeld() throws {
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        let image = Fixture.lines(["Control gehalten"])
        let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!
        pasteboard.clearContents()
        pasteboard.setData(png, forType: .png)
        let decoded = try XCTUnwrap(CaptureSession.image(from: pasteboard))
        XCTAssertEqual(decoded.width, image.width)
        XCTAssertEqual(decoded.height, image.height)
    }
}

/// Tests that use the real screen (MACTEXT_UI_TESTS=1): Apple's screenshot
/// tool, the full scan pipeline and its speed.
@MainActor
final class LiveCaptureTests: XCTestCase {

    private var helper: Process?

    override func setUp() async throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["MACTEXT_UI_TESTS"] == "1", "set MACTEXT_UI_TESTS=1 to run")
        try XCTSkipUnless(CGPreflightScreenCaptureAccess(), "needs Screen Recording")
        _ = NSApplication.shared
    }

    override func tearDown() async throws {
        helper?.terminate()
        helper = nil
    }

    private func spin(_ seconds: TimeInterval) {
        RunLoop.main.run(until: Date().addingTimeInterval(seconds))
    }

    private func leftovers() -> [String] {
        ((try? FileManager.default.contentsOfDirectory(atPath: FileManager.default.temporaryDirectory.path)) ?? [])
            .filter { $0.hasPrefix(CaptureSession.folderPrefix) }
    }

    private func screenshotUIVisible() -> Bool {
        let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
        return windows.contains { ($0[kCGWindowOwnerName as String] as? String)?.lowercased().contains("screencapture") == true }
    }

    /// Shows "Probe Größe 4711" in a window of another process; returns its
    /// rect in global top-left points (as screencapture -R expects).
    private func showProbe() throws -> CGRect {
        let screen = try XCTUnwrap(NSScreen.main)
        let appKitRect = CGRect(x: screen.frame.minX + 120, y: screen.frame.minY + 300, width: 760, height: 150)
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("mactext-helper-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: dir) }
        let source = """
        import AppKit
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let w = NSWindow(contentRect: NSRect(x: \(appKitRect.minX), y: \(appKitRect.minY), width: \(appKitRect.width), height: \(appKitRect.height)), styleMask: [.borderless], backing: .buffered, defer: false)
        w.backgroundColor = .white
        w.level = .statusBar
        let l = NSTextField(labelWithString: "Probe Größe 4711")
        l.font = .systemFont(ofSize: 56)
        l.textColor = .black
        l.frame = NSRect(x: 30, y: 35, width: \(appKitRect.width - 60), height: 80)
        w.contentView?.addSubview(l)
        w.orderFrontRegardless()
        app.run()
        """
        let file = dir.appendingPathComponent("helper.swift")
        try source.write(to: file, atomically: true, encoding: .utf8)
        let binary = dir.appendingPathComponent("helper")
        let compile = Process()
        compile.executableURL = URL(fileURLWithPath: "/usr/bin/xcrun")
        compile.arguments = ["swiftc", "-O", file.path, "-o", binary.path]
        try compile.run()
        compile.waitUntilExit()
        XCTAssertEqual(compile.terminationStatus, 0)
        let process = Process()
        process.executableURL = binary
        try process.run()
        helper = process
        for _ in 0..<100 {
            let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
            if info.contains(where: { ($0[kCGWindowOwnerPID as String] as? Int32) == process.processIdentifier }) { break }
            spin(0.1)
        }
        spin(0.3)
        let main = NSScreen.screens[0].frame
        return CGRect(x: appKitRect.minX, y: main.maxY - appKitRect.maxY, width: appKitRect.width, height: appKitRect.height)
    }

    // MARK: Apple's selection

    func testHotkeyOpensAppleSelectionAndSecondPressCancels() async throws {
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        let coordinator = ScanCoordinator(pasteboard: pasteboard)
        let start = CFAbsoluteTimeGetCurrent()
        coordinator.hotkeyPressed()
        XCTAssertEqual(coordinator.state, .selecting)
        var appeared: Double?
        for _ in 0..<200 {
            if screenshotUIVisible() { appeared = (CFAbsoluteTimeGetCurrent() - start) * 1000; break }
            try await Task.sleep(nanoseconds: 5_000_000)
        }
        let ms = try XCTUnwrap(appeared, "Apple's selection did not appear")
        print(String(format: "Apple selection visible after %.0f ms", ms))
        XCTAssertLessThan(ms, 150)
        XCTAssertFalse(leftovers().isEmpty, "private capture folder exists while selecting")

        coordinator.hotkeyPressed()                       // second press cancels
        for _ in 0..<200 where coordinator.state != .idle { try await Task.sleep(nanoseconds: 10_000_000) }
        XCTAssertEqual(coordinator.state, .idle)
        try await Task.sleep(nanoseconds: 300_000_000)
        XCTAssertFalse(screenshotUIVisible(), "selection UI must be gone")
        XCTAssertTrue(leftovers().isEmpty, "capture folder must be deleted")
        XCTAssertTrue(coordinator.history.scans.isEmpty)
        XCTAssertNil(pasteboard.string(forType: .string), "cancel must not touch the clipboard")
    }

    // MARK: Full pipeline

    func testScanCopiesTextAndRestoreBringsBackTheClipboard() async throws {
        let rect = try showProbe()
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        // What the user had before: two items, several types.
        let first = NSPasteboardItem()
        first.setString("Vorheriger Inhalt", forType: .string)
        first.setData(Data("{\\\\rtf1 Vorheriger}".utf8), forType: .rtf)
        let second = NSPasteboardItem()
        second.setString("https://example.com/vorher", forType: .URL)
        pasteboard.clearContents()
        pasteboard.writeObjects([first, second])

        let captured = try await CaptureSession().capture(rect)
        let capture = try XCTUnwrap(captured)
        XCTAssertTrue(leftovers().isEmpty, "capture file must be deleted right away")
        let coordinator = ScanCoordinator(pasteboard: pasteboard)
        await coordinator.process(capture.image)

        XCTAssertEqual(coordinator.state, .idle)
        let copied = try XCTUnwrap(pasteboard.string(forType: .string))
        XCTAssertEqual(copied, "Probe Größe 4711")
        XCTAssertEqual(pasteboard.pasteboardItems?.count, 1, "only plain text is copied")
        XCTAssertNil(pasteboard.data(forType: .rtf))
        XCTAssertEqual(coordinator.history.scans.first?.copiedText, "Probe Größe 4711")
        XCTAssertTrue(coordinator.canRestoreClipboard)

        // Every mode of the result panel offers the recognised text.
        let formatted = try XCTUnwrap(coordinator.history.scans.first?.formatted)
        for mode in formatted.availableModes {
            XCTAssertTrue(formatted.text(for: mode).contains("Probe Größe 4711"), "\(mode)")
        }

        XCTAssertTrue(coordinator.restorePreviousClipboard())
        let items = pasteboard.pasteboardItems ?? []
        XCTAssertEqual(items.count, 2)
        XCTAssertEqual(items.first?.string(forType: .string), "Vorheriger Inhalt")
        XCTAssertEqual(items.first?.data(forType: .rtf), Data("{\\\\rtf1 Vorheriger}".utf8))
        XCTAssertEqual(items.last?.string(forType: .URL), "https://example.com/vorher")
        XCTAssertFalse(coordinator.canRestoreClipboard)
    }

    func testTwoScansKeepTheOriginalClipboardForRestore() async throws {
        let rect = try showProbe()
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        pasteboard.clearContents()
        pasteboard.setString("Original", forType: .string)
        let coordinator = ScanCoordinator(pasteboard: pasteboard)
        let captured = try await CaptureSession().capture(rect)
        let image = try XCTUnwrap(captured).image
        await coordinator.process(image)
        await coordinator.process(image)
        XCTAssertEqual(coordinator.history.scans.count, 2)
        XCTAssertTrue(coordinator.restorePreviousClipboard())
        XCTAssertEqual(pasteboard.string(forType: .string), "Original")
    }

    func testNoTextLeavesClipboardUntouched() async throws {
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        pasteboard.clearContents()
        pasteboard.setString("Bleibt", forType: .string)
        let before = pasteboard.changeCount
        let coordinator = ScanCoordinator(pasteboard: pasteboard)
        await coordinator.process(Fixture.image(width: 600, height: 300, []))
        XCTAssertEqual(pasteboard.changeCount, before, "clipboard must not be written")
        XCTAssertEqual(pasteboard.string(forType: .string), "Bleibt")
        XCTAssertTrue(coordinator.history.scans.isEmpty)
        XCTAssertFalse(coordinator.canRestoreClipboard)
    }

    // MARK: Speed

    func testSpeedFromCaptureToClipboard() async throws {
        await TextRecognizer.warmUp()
        let rect = try showProbe()
        let pasteboard = NSPasteboard(name: NSPasteboard.Name("MacTextTests-\(UUID().uuidString)"))
        defer { pasteboard.releaseGlobally() }
        let coordinator = ScanCoordinator(pasteboard: pasteboard)
        let main = NSScreen.screens[0].frame
        let cases: [(String, CGRect, Double)] = [
            ("probe 760×150 pt", rect, 0.6),
            ("900×400 pt", CGRect(x: 0, y: 30, width: 900, height: 400), 0.9),
            ("full screen", CGRect(x: 0, y: 0, width: main.width, height: main.height), 1.3),
        ]
        for (name, r, limit) in cases {
            var best = Double.infinity
            for _ in 0..<2 {
                let start = CFAbsoluteTimeGetCurrent()
                let captured = try await CaptureSession().capture(r)
                let capture = try XCTUnwrap(captured)
                let tCapture = CFAbsoluteTimeGetCurrent() - start
                await coordinator.process(capture.image)
                let total = CFAbsoluteTimeGetCurrent() - start
                best = min(best, total)
                print(String(format: "SPEED %@: total %.0f ms (screenshot tool incl. process start %.0f ms, recognise + copy %.0f ms)",
                             name, total * 1000, tCapture * 1000, (total - tCapture) * 1000))
            }
            XCTAssertLessThan(best, limit, name)
        }
    }
}
