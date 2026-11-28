import AppKit
import XCTest
@testable import MacText

/// End-to-end recognition on generated images (Vision, on-device).
final class OCRTests: XCTestCase {

    private func recognize(_ image: CGImage, options: TextRecognizer.Options = .standard) async throws -> (OCRResult, FormattedText) {
        let result = try await TextRecognizer.recognize(image, options: options)
        return (result, TextFormatter.format(result))
    }

    private func assertContains(_ text: String, _ words: [String], file: StaticString = #filePath, line: UInt = #line) {
        for word in words {
            XCTAssertTrue(text.contains(word), "“\(word)” missing in: \(text)", file: file, line: line)
        }
    }

    func testSupportedLanguagesIncludeRequiredOnes() {
        let supported = TextRecognizer.supportedLanguages
        for code in ["de-DE", "en-US", "fr-FR", "it-IT"] { XCTAssertTrue(supported.contains(code), code) }
    }

    func testGermanUmlautsAndSharpS() async throws {
        let image = Fixture.lines(["Größere Straßen führen über Brücken.", "Äpfel, Öl und Übungen sind süß.", "Die Maße der Fußgängerzone"])
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Größere", "Straßen", "führen", "über", "Brücken", "Äpfel", "Öl", "Übungen", "süß", "Maße", "Fußgängerzone"])
        XCTAssertEqual(text.plain.components(separatedBy: "\n").count, 3)
    }

    func testEnglish() async throws {
        let image = Fixture.lines(["The quick brown fox jumps over the lazy dog.", "Pack my box with five dozen liquor jugs."])
        let (_, text) = try await recognize(image)
        XCTAssertEqual(text.plain, "The quick brown fox jumps over the lazy dog.\nPack my box with five dozen liquor jugs.")
    }

    func testMixedLanguages() async throws {
        let image = Fixture.lines(["Guten Morgen, wie geht es dir?", "Good morning, how are you today?", "Bonjour, ça va très bien.", "Buongiorno, città e perché."])
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Guten Morgen", "geht", "Good morning", "today", "Bonjour", "ça", "très", "città", "perché"])
    }

    func testTwoColumnsAreReadInOrder() async throws {
        let left = ["Die linke Spalte enthält Text", "der zuerst gelesen werden soll", "bevor es rechts weitergeht."]
        let right = ["The right column holds more text", "that must come after the left", "column has been read fully."]
        var texts: [Fixture.Text] = []
        for i in 0..<3 {
            texts.append(.init(string: left[i], x: 40, y: 40 + CGFloat(i) * 48, size: 30))
            texts.append(.init(string: right[i], x: 900, y: 40 + CGFloat(i) * 48, size: 30))
        }
        let (_, text) = try await recognize(Fixture.image(width: 1800, height: 240, texts))
        let plain = text.plain
        let lastLeft = try XCTUnwrap(plain.range(of: "weitergeht"))
        let firstRight = try XCTUnwrap(plain.range(of: "right column"))
        XCTAssertLessThan(lastLeft.lowerBound, firstRight.lowerBound, plain)
        XCTAssertNil(text.table, "prose columns must not become a table")
    }

    func testListsBecomeMarkdown() async throws {
        let image = Fixture.lines(["• Milch kaufen", "• Brot holen", "• Post abgeben"], size: 34)
        let (_, text) = try await recognize(image)
        let markdown = try XCTUnwrap(text.markdown, text.plain)
        XCTAssertTrue(markdown.contains("- Milch kaufen"), markdown)
        XCTAssertTrue(markdown.contains("- Brot holen"), markdown)
        XCTAssertTrue(markdown.contains("- Post abgeben"), markdown)
    }

    func testTableIsDetected() async throws {
        let rows = [["Artikel", "Menge", "Preis"], ["Äpfel", "12", "3.40"], ["Birnen", "7", "2.10"], ["Kirschen", "250", "5.95"]]
        var texts: [Fixture.Text] = []
        for (r, row) in rows.enumerated() {
            for (c, cell) in row.enumerated() {
                texts.append(.init(string: cell, x: 40 + CGFloat(c) * 380, y: 40 + CGFloat(r) * 52, size: 32))
            }
        }
        let (_, text) = try await recognize(Fixture.image(width: 1300, height: 290, texts))
        let table = try XCTUnwrap(text.table, text.plain)
        XCTAssertEqual(table.count, 4, "\(table)")
        XCTAssertEqual(table.first?.count, 3, "\(table)")
        XCTAssertEqual(table[1][0], "Äpfel")
        XCTAssertEqual(table[3][2], "5.95")
        XCTAssertTrue(text.text(for: .table, tableStyle: .tsv).hasPrefix("Artikel\tMenge\tPreis"))
    }

    func testCopyPathDoesNotWaitForDocumentAnalysis() async throws {
        let image = Fixture.lines(["Nur Text, sofort kopiert."])
        let result = try await TextRecognizer.recognize(image)
        XCTAssertNil(result.structure, "document analysis must not run before copying")
        XCTAssertTrue(result.hasText)
    }

    func testDocumentStructureAfterwards() async throws {
        guard #available(macOS 26.0, *) else { throw XCTSkip("document analysis needs macOS 26") }
        let rows = [["Artikel", "Menge", "Preis"], ["Äpfel", "12", "3.40"], ["Birnen", "7", "2.10"], ["Kirschen", "250", "5.95"]]
        var texts: [Fixture.Text] = []
        for (r, row) in rows.enumerated() {
            for (c, cell) in row.enumerated() {
                texts.append(.init(string: cell, x: 40 + CGFloat(c) * 380, y: 40 + CGFloat(r) * 52, size: 32))
            }
        }
        let image = Fixture.image(width: 1300, height: 290, texts)
        var result = try await TextRecognizer.recognize(image)
        let structure = await TextRecognizer.structure(image)
        result.structure = structure
        let table = try XCTUnwrap(TextFormatter.format(result).table)
        XCTAssertEqual(table.first, ["Artikel", "Menge", "Preis"])
        XCTAssertEqual(table.count, 4)
    }

    func testWarmUpCompletes() async {
        await TextRecognizer.warmUp()
        let start = CFAbsoluteTimeGetCurrent()
        _ = try? await TextRecognizer.recognize(Fixture.lines(["Nach dem Aufwärmen schnell"]))
        XCTAssertLessThan(CFAbsoluteTimeGetCurrent() - start, 1.5)
    }

    func testSmallText() async throws {
        // 12 px text, as in a small UI label on a non-Retina screen.
        let image = Fixture.lines(["Small print: terms and conditions apply."], size: 12, x: 6, top: 6, width: 300)
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Small print", "terms", "conditions apply"])
    }

    func testLargeText() async throws {
        let image = Fixture.lines(["Riesig GROSS"], size: 220, width: 1800)
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Riesig", "GROSS"])
    }

    func testLightOnDark() async throws {
        let image = Fixture.lines(["Weiße Schrift auf dunklem Grund", "Dark mode works as well"],
                                  background: NSColor(white: 0.12, alpha: 1), foreground: NSColor(white: 0.92, alpha: 1))
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Weiße Schrift", "dunklem Grund", "Dark mode works"])
    }

    func testBlankImageHasNoText() async throws {
        let image = Fixture.image(width: 400, height: 200, [])
        let (result, text) = try await recognize(image)
        XCTAssertFalse(result.hasText)
        XCTAssertTrue(result.codes.isEmpty)
        XCTAssertEqual(text.plain, "")
    }

    func testTinyImageDoesNotCrash() async throws {
        let image = Fixture.image(width: 2, height: 1, [])
        let (result, _) = try await recognize(image)
        XCTAssertFalse(result.hasText)
        XCTAssertEqual(result.imageSize, CGSize(width: 2, height: 1))
    }

    func testHugeImage() async throws {
        // A full 6K-class Retina capture.
        let image = Fixture.image(width: 6016, height: 3384, [.init(string: "Ganz unten rechts", x: 4800, y: 3250, size: 48)])
        let (_, text) = try await recognize(image)
        assertContains(text.plain, ["Ganz unten rechts"])
    }

    func testQRCode() async throws {
        let (result, _) = try await recognize(Fixture.qrCode("https://example.com/mactext?q=ä"))
        XCTAssertEqual(result.codes.map(\.payload), ["https://example.com/mactext?q=ä"])
        XCTAssertEqual(result.codes.first?.symbology, "QR Code")
    }

    func testCancellationStopsRecognition() async throws {
        let image = Fixture.lines((0..<40).map { "Zeile \($0): Lorem ipsum dolor sit amet, consectetur adipiscing elit." }, size: 28)
        let task = Task { try await TextRecognizer.recognize(image) }
        task.cancel()
        do {
            _ = try await task.value
            XCTFail("expected cancellation")
        } catch is CancellationError {
            // expected
        } catch {
            // Vision may report its own cancellation error; any error is fine,
            // a result is not.
        }
    }

    func testBoxesAreInImagePixelsWithTopLeftOrigin() async throws {
        let image = Fixture.image(width: 1000, height: 400, [.init(string: "TOP", x: 50, y: 30, size: 60), .init(string: "BOTTOM", x: 600, y: 300, size: 60)])
        let (result, _) = try await recognize(image)
        let top = try XCTUnwrap(result.lines.first { $0.text.contains("TOP") })
        let bottom = try XCTUnwrap(result.lines.first { $0.text.contains("BOTTOM") })
        XCTAssertLessThan(top.box.minY, 120)
        XCTAssertGreaterThan(bottom.box.minY, 250)
        XCTAssertLessThan(top.box.minX, 120)
        XCTAssertGreaterThan(bottom.box.minX, 550)
    }
}
