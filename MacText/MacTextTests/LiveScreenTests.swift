import AppKit
import ScreenCaptureKit
import XCTest
@testable import MacText

/// Tests that put windows on the real screen. They run only with
/// MACTEXT_UI_TESTS=1 (and need Screen Recording for the capture test),
/// so a plain `swift test` never flashes windows.
@MainActor
final class LiveScreenTests: XCTestCase {

    override func setUp() async throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["MACTEXT_UI_TESTS"] == "1", "set MACTEXT_UI_TESTS=1 to run")
        _ = NSApplication.shared
        NSApp.setActivationPolicy(.accessory)
    }

    private func spin(_ seconds: TimeInterval) {
        RunLoop.main.run(until: Date().addingTimeInterval(seconds))
    }

    private func mouse(_ type: NSEvent.EventType, at point: CGPoint, in window: NSWindow) -> NSEvent {
        NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                           windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
    }

    private func overlayWindows() -> [OverlayWindow] {
        NSApp.windows.compactMap { $0 as? OverlayWindow }.filter(\.isVisible)
    }

    // MARK: Overlay

    func testOverlayAppearsFastOnEveryScreenAndDragSelects() throws {
        let overlay = SelectionOverlay()
        var finished: [SelectionOverlay.Selection?] = []
        overlay.onFinish = { finished.append($0) }

        let start = CFAbsoluteTimeGetCurrent()
        overlay.begin()
        let elapsed = (CFAbsoluteTimeGetCurrent() - start) * 1000
        print("overlay.begin: \(String(format: "%.1f", elapsed)) ms for \(NSScreen.screens.count) screen(s)")
        XCTAssertLessThan(elapsed, 100)

        let windows = overlayWindows()
        XCTAssertEqual(windows.count, NSScreen.screens.count)
        for w in windows {
            XCTAssertEqual(w.level, .screenSaver)
            XCTAssertTrue(w.collectionBehavior.contains(.canJoinAllSpaces))
            XCTAssertTrue(w.collectionBehavior.contains(.fullScreenAuxiliary))
            XCTAssertTrue(NSScreen.screens.contains { $0.frame == w.frame })
        }

        // Synthesised drag on the first screen: (100,100) → (400,250) in window coordinates.
        let window = try XCTUnwrap(windows.first)
        let view = try XCTUnwrap(window.overlayView)
        view.mouseDown(with: mouse(.leftMouseDown, at: CGPoint(x: 400, y: 250), in: window))
        view.mouseDragged(with: mouse(.leftMouseDragged, at: CGPoint(x: 250, y: 180), in: window))
        view.mouseUp(with: mouse(.leftMouseUp, at: CGPoint(x: 100, y: 100), in: window))
        XCTAssertEqual(finished.count, 1)
        let selection = try XCTUnwrap(finished.first ?? nil)
        XCTAssertEqual(selection.rect, CGRect(x: window.frame.minX + 100, y: window.frame.minY + 100, width: 300, height: 150))
        XCTAssertEqual(selection.screen.frame, window.frame)
        XCTAssertFalse(overlay.isActive)
        XCTAssertTrue(overlayWindows().isEmpty, "overlay must be gone before capturing")
    }

    func testEscRightClickAndTinySelectionsCancel() throws {
        let overlay = SelectionOverlay()
        var results: [Bool] = []
        overlay.onFinish = { results.append($0 != nil) }

        overlay.begin()
        var window = try XCTUnwrap(overlayWindows().first)
        let esc = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: window.windowNumber,
                                   context: nil, characters: "\u{1b}", charactersIgnoringModifiers: "\u{1b}", isARepeat: false, keyCode: 53)!
        window.overlayView?.keyDown(with: esc)

        overlay.begin()
        window = try XCTUnwrap(overlayWindows().first)
        window.overlayView?.rightMouseDown(with: mouse(.rightMouseDown, at: CGPoint(x: 10, y: 10), in: window))

        overlay.begin()
        window = try XCTUnwrap(overlayWindows().first)
        window.overlayView?.mouseDown(with: mouse(.leftMouseDown, at: CGPoint(x: 50, y: 50), in: window))
        window.overlayView?.mouseUp(with: mouse(.leftMouseUp, at: CGPoint(x: 52, y: 51), in: window))   // 2 × 1 pt

        overlay.begin()
        overlay.begin()                                    // repeated trigger is ignored
        XCTAssertEqual(overlayWindows().count, NSScreen.screens.count)
        overlay.cancel()

        XCTAssertEqual(results, [false, false, false, false])
        XCTAssertTrue(overlayWindows().isEmpty)
    }

    // MARK: Capture

    /// Another process shows known text; this process covers it with an
    /// overlay window. The capture must show the text and not the overlay.
    func testCaptureShowsOtherAppsButNeverOwnWindows() async throws {
        try XCTSkipUnless(CGPreflightScreenCaptureAccess(), "needs Screen Recording")
        let screen = try XCTUnwrap(NSScreen.main)
        let rect = CGRect(x: screen.frame.minX + 120, y: screen.frame.minY + 300, width: 760, height: 150)

        let helper = try launchHelper(text: "Probe Größe 4711", rect: rect)
        defer { helper.terminate() }
        // Wait until the helper's window is on screen.
        var visible = false
        for _ in 0..<100 {
            let info = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] ?? []
            if info.contains(where: { ($0[kCGWindowOwnerPID as String] as? Int32) == helper.processIdentifier }) { visible = true; break }
            spin(0.1)
        }
        XCTAssertTrue(visible, "helper window did not appear")
        spin(0.3)

        // Our own window on top, with text that must never be captured.
        let cover = OverlayWindow(screen: screen)
        let label = NSTextField(labelWithString: "OVERLAY SECRET")
        label.font = .systemFont(ofSize: 60, weight: .bold)
        label.textColor = .systemRed
        label.frame = NSRect(x: rect.minX - screen.frame.minX + 20, y: rect.minY - screen.frame.minY + 30, width: 700, height: 80)
        let content = NSView(frame: NSRect(origin: .zero, size: screen.frame.size))
        content.wantsLayer = true
        content.layer?.backgroundColor = NSColor.black.withAlphaComponent(0.5).cgColor
        content.addSubview(label)
        cover.contentView = content
        cover.orderFrontRegardless()
        spin(0.3)
        defer { cover.orderOut(nil) }

        let image: CGImage
        do {
            image = try await ScreenCapturer.capture(rect, on: screen, content: ScreenCapturer.prefetchContent())
        } catch {
            XCTFail("capture threw: \(type(of: error)) \(error)")
            throw error
        }
        XCTAssertEqual(image.width, Int(rect.width * screen.backingScaleFactor))
        XCTAssertEqual(image.height, Int(rect.height * screen.backingScaleFactor))
        let result: OCRResult
        do {
            result = try await TextRecognizer.recognize(image)
        } catch {
            XCTFail("recognize threw: \(type(of: error)) \(error)")
            throw error
        }
        let text = TextFormatter.format(result).plain
        print("captured text: \(text)")
        XCTAssertTrue(text.contains("Probe Größe 4711"), text)
        XCTAssertFalse(text.uppercased().contains("OVERLAY"), "own window leaked into the capture: \(text)")
        XCTAssertFalse(text.uppercased().contains("SECRET"), "own window leaked into the capture: \(text)")
    }

    /// Compiles and starts a tiny app that shows `text` in a window at `rect`.
    private func launchHelper(text: String, rect: CGRect) throws -> Process {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("mactext-helper-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        addTeardownBlock { try? FileManager.default.removeItem(at: dir) }
        let source = """
        import AppKit
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let w = NSWindow(contentRect: NSRect(x: \(rect.minX), y: \(rect.minY), width: \(rect.width), height: \(rect.height)), styleMask: [.borderless], backing: .buffered, defer: false)
        w.backgroundColor = .white
        w.level = .statusBar
        let l = NSTextField(labelWithString: CommandLine.arguments[1])
        l.font = .systemFont(ofSize: 56, weight: .regular)
        l.textColor = .black
        l.frame = NSRect(x: 30, y: 35, width: \(rect.width - 60), height: 80)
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
        let helper = Process()
        helper.executableURL = binary
        helper.arguments = [text]
        try helper.run()
        return helper
    }
}
