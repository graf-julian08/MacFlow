import AppKit
import ScreenCaptureKit
import XCTest
@testable import MacText

/// Speed of the copy path on real screen content (MACTEXT_UI_TESTS=1):
/// capture + text recognition, after the launch warm-up.
@MainActor
final class BenchmarkTests: XCTestCase {

    override func setUp() async throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["MACTEXT_UI_TESTS"] == "1", "set MACTEXT_UI_TESTS=1 to run")
        try XCTSkipUnless(CGPreflightScreenCaptureAccess(), "needs Screen Recording")
        _ = NSApplication.shared
    }

    func testCopyPathIsFast() async throws {
        await TextRecognizer.warmUp()
        let screen = try XCTUnwrap(NSScreen.main)
        let sizes: [(String, CGSize, Double)] = [
            ("line 400×60 pt", CGSize(width: 400, height: 60), 0.35),
            ("paragraph 900×400 pt", CGSize(width: 900, height: 400), 0.7),
            ("full screen", screen.frame.size, 1.2),
        ]
        for (name, size, limit) in sizes {
            let rect = CGRect(x: screen.frame.minX, y: screen.frame.maxY - size.height, width: size.width, height: size.height)
            // As in the app, shareable content is fetched while the user drags.
            let content = ScreenCapturer.prefetchContent()
            _ = try await content.value
            var best = Double.infinity
            for _ in 0..<2 {
                let start = CFAbsoluteTimeGetCurrent()
                let image = try await ScreenCapturer.capture(rect, on: screen, content: content)
                let result = try await TextRecognizer.recognize(image)
                _ = TextFormatter.format(result).plain
                let elapsed = CFAbsoluteTimeGetCurrent() - start
                best = min(best, elapsed)
                print(String(format: "BENCH %@: %.0f ms (%d lines)", name, elapsed * 1000, result.lines.count))
            }
            XCTAssertLessThan(best, limit, name)
        }
    }
}
