import XCTest
@testable import MacText

final class TextFormatterTests: XCTestCase {

    private func result(_ lines: [OCRLine], structure: OCRStructure? = nil) -> OCRResult {
        OCRResult(lines: lines, structure: structure, codes: [], imageSize: CGSize(width: 2000, height: 2000))
    }

    // MARK: Rows and reading order

    func testRowsGroupSameBaselineAndSortLeftToRight() {
        let rows = TextFormatter.rows([
            Fixture.line("World", x: 300, y: 12),
            Fixture.line("Second", x: 10, y: 50),
            Fixture.line("Hello", x: 10, y: 10),
        ])
        XCTAssertEqual(rows.count, 2)
        XCTAssertEqual(rows[0].segments.map(\.text), ["Hello", "World"])
        XCTAssertEqual(rows[1].segments.map(\.text), ["Second"])
    }

    func testOverlappingLinesInSameColumnAreNotMerged() {
        // Two lines whose boxes overlap vertically but also horizontally.
        let rows = TextFormatter.rows([
            Fixture.line("upper line", x: 10, y: 10, w: 200, h: 20),
            Fixture.line("lower line", x: 12, y: 21, w: 200, h: 20),
        ])
        XCTAssertEqual(rows.count, 2)
    }

    func testPlainJoinsRowsWithNewlines() {
        let formatted = TextFormatter.format(result([
            Fixture.line("First line", x: 10, y: 10),
            Fixture.line("Second line", x: 10, y: 40),
        ]))
        XCTAssertEqual(formatted.plain, "First line\nSecond line")
    }

    func testTwoColumnProseIsReadColumnByColumn() {
        var lines: [OCRLine] = []
        let left = ["Die erste Spalte beginnt hier", "und läuft weiter nach unten", "bis zum Ende der Spalte."]
        let right = ["The second column starts here", "and continues further down", "until the column ends."]
        for i in 0..<3 {
            lines.append(Fixture.line(left[i], x: 20, y: 20 + CGFloat(i) * 30, w: 400))
            lines.append(Fixture.line(right[i], x: 520, y: 20 + CGFloat(i) * 30, w: 400))
        }
        let formatted = TextFormatter.format(result(lines))
        XCTAssertEqual(formatted.plain, (left + right).joined(separator: "\n"))
        XCTAssertNil(formatted.table, "columns of prose are not a table")
    }

    func testTableCellsAreNotTreatedAsProseColumns() {
        let lines = [
            Fixture.line("Name", x: 20, y: 20), Fixture.line("Qty", x: 400, y: 20),
            Fixture.line("Apples", x: 20, y: 50), Fixture.line("3", x: 400, y: 50),
            Fixture.line("Pears", x: 20, y: 80), Fixture.line("12", x: 400, y: 80),
        ]
        XCTAssertNil(TextFormatter.proseGutter(TextFormatter.rows(lines)))
        XCTAssertEqual(TextFormatter.format(result(lines)).plain, "Name Qty\nApples 3\nPears 12")
    }

    // MARK: Keep layout

    func testLayoutKeepsParagraphGapsIndentationAndColumns() {
        let lines = [
            Fixture.line("Title", x: 10, y: 10),
            Fixture.line("Body text", x: 10, y: 60),        // gap > 0.8 × height → blank line
            Fixture.line("indented", x: 50, y: 85),          // 40 px = 2 × unit → one level
            Fixture.line("left", x: 10, y: 110, w: 40), Fixture.line("right", x: 300, y: 110, w: 50),
        ]
        let layout = TextFormatter.format(result(lines)).layout
        XCTAssertEqual(layout, "Title\n\nBody text\n    indented\nleft\tright")
    }

    // MARK: Single paragraph / dehyphenation

    func testParagraphDehyphenation() {
        XCTAssertEqual(TextFormatter.paragraph(["Die Bundes-", "länder sind", "zuständig."]), "Die Bundesländer sind zuständig.")
        XCTAssertEqual(TextFormatter.paragraph(["Die Nord-", "Süd-Achse"]), "Die Nord-Süd-Achse")
        XCTAssertEqual(TextFormatter.paragraph(["Ein-", "und Ausgang"]), "Ein- und Ausgang")
        XCTAssertEqual(TextFormatter.paragraph(["pre-", "and post-processing"]), "pre- and post-processing")
        XCTAssertEqual(TextFormatter.paragraph(["Trenn\u{00AD}", "Wort"]), "TrennWort")
        XCTAssertEqual(TextFormatter.paragraph(["Preis: 10 -", "20 Euro"]), "Preis: 10 - 20 Euro")
        XCTAssertEqual(TextFormatter.paragraph(["one", "", "  two  ", "three"]), "one two three")
        XCTAssertEqual(TextFormatter.paragraph([]), "")
    }

    // MARK: Tables

    func testDetectTableAndExportTSVAndMarkdown() {
        let lines = [
            Fixture.line("Name", x: 20, y: 20), Fixture.line("Qty", x: 300, y: 20), Fixture.line("Price", x: 500, y: 20),
            Fixture.line("Apples", x: 20, y: 50), Fixture.line("3", x: 300, y: 50, w: 10), Fixture.line("1.20", x: 500, y: 50),
            Fixture.line("Pears | big", x: 20, y: 80), Fixture.line("12", x: 300, y: 80, w: 20), Fixture.line("0.90", x: 500, y: 80),
        ]
        let formatted = TextFormatter.format(result(lines))
        XCTAssertEqual(formatted.table, [["Name", "Qty", "Price"], ["Apples", "3", "1.20"], ["Pears | big", "12", "0.90"]])
        XCTAssertTrue(formatted.availableModes.contains(.table))
        XCTAssertEqual(formatted.text(for: .table, tableStyle: .tsv), "Name\tQty\tPrice\nApples\t3\t1.20\nPears | big\t12\t0.90")
        XCTAssertEqual(formatted.text(for: .table, tableStyle: .markdown),
                       "| Name | Qty | Price |\n| --- | --- | --- |\n| Apples | 3 | 1.20 |\n| Pears \\| big | 12 | 0.90 |")
    }

    func testEmptyCellsKeepTheirColumn() {
        let lines = [
            Fixture.line("A", x: 20, y: 20, w: 10), Fixture.line("B", x: 300, y: 20, w: 10), Fixture.line("C", x: 500, y: 20, w: 10),
            Fixture.line("1", x: 20, y: 50, w: 10), Fixture.line("3", x: 500, y: 50, w: 10),
            Fixture.line("4", x: 20, y: 80, w: 10), Fixture.line("5", x: 300, y: 80, w: 10), Fixture.line("6", x: 500, y: 80, w: 10),
        ]
        XCTAssertEqual(TextFormatter.detectTable(TextFormatter.rows(lines)), [["A", "B", "C"], ["1", "", "3"], ["4", "5", "6"]])
    }

    func testProseIsNotATable() {
        let lines = (0..<4).map { Fixture.line("This is an ordinary sentence of running text number \($0).", x: 20, y: 20 + CGFloat($0) * 30, w: 900) }
        let formatted = TextFormatter.format(result(lines))
        XCTAssertNil(formatted.table)
        XCTAssertFalse(formatted.availableModes.contains(.table))
        XCTAssertNil(formatted.markdown)
        XCTAssertFalse(formatted.availableModes.contains(.markdown))
    }

    func testTSVReplacesTabsAndNewlinesInCells() {
        XCTAssertEqual(TextFormatter.tsv([["a\tb", "c\nd"]]), "a b\tc d")
    }

    func testStructureTableIsPreferredAndPadded() {
        let structure = OCRStructure(title: nil, lists: [], tables: [[["H1", "H2"], ["only"]]])
        XCTAssertEqual(TextFormatter.tableFromStructure(structure), [["H1", "H2"], ["only", ""]])
        XCTAssertNil(TextFormatter.tableFromStructure(OCRStructure(title: nil, lists: [], tables: [[["single"]]])))
    }

    // MARK: Markdown

    func testMarkdownListsAndHeadings() {
        let lines = [
            Fixture.line("Shopping", x: 20, y: 10, h: 34),
            Fixture.line("• Milk", x: 20, y: 70),
            Fixture.line("• Bread", x: 20, y: 95),
            Fixture.line("1. First", x: 20, y: 150),
            Fixture.line("2) Second", x: 20, y: 175),
            Fixture.line("A *normal* paragraph.", x: 20, y: 230),
        ]
        let md = TextFormatter.format(result(lines)).markdown
        XCTAssertEqual(md, "## Shopping\n\n- Milk\n- Bread\n\n1. First\n2. Second\n\nA \\*normal\\* paragraph.")
    }

    func testMarkdownTitleFromStructureIsLevelOne() {
        let lines = [Fixture.line("Report", x: 20, y: 10, h: 40), Fixture.line("Body text here.", x: 20, y: 80), Fixture.line("More body.", x: 20, y: 105)]
        let md = TextFormatter.format(result(lines, structure: OCRStructure(title: "Report"))).markdown
        XCTAssertEqual(md, "# Report\n\nBody text here. More body.")
    }

    func testMarkdownFallsBackToTableWhenOnlyATableExists() {
        let lines = [
            Fixture.line("Key", x: 20, y: 20), Fixture.line("Value", x: 300, y: 20),
            Fixture.line("a", x: 20, y: 50, w: 10), Fixture.line("1", x: 300, y: 50, w: 10),
        ]
        XCTAssertEqual(TextFormatter.format(result(lines)).markdown, "| Key | Value |\n| --- | --- |\n| a | 1 |")
    }

    func testEscape() {
        XCTAssertEqual(TextFormatter.escape("# not a heading"), "\\# not a heading")
        XCTAssertEqual(TextFormatter.escape("2024. was good"), "2024\\. was good")
        XCTAssertEqual(TextFormatter.escape("- dash"), "\\- dash")
        XCTAssertEqual(TextFormatter.escape("a_b [c] `d` <e>"), "a\\_b \\[c\\] \\`d\\` \\<e\\>")
        XCTAssertEqual(TextFormatter.escape("Plain"), "Plain")
    }

    func testListItemParsing() {
        XCTAssertEqual(TextFormatter.listItem("– item")?.0, .bullet)
        XCTAssertEqual(TextFormatter.listItem("12. item")?.0, .number(12))
        XCTAssertNil(TextFormatter.listItem("2024 was a year"))
        XCTAssertNil(TextFormatter.listItem("-5 degrees"))
    }

    func testEmptyInput() {
        let formatted = TextFormatter.format(result([]))
        XCTAssertEqual(formatted.plain, "")
        XCTAssertEqual(formatted.layout, "")
        XCTAssertEqual(formatted.paragraph, "")
        XCTAssertNil(formatted.table)
        XCTAssertNil(formatted.markdown)
        XCTAssertEqual(formatted.availableModes, [.plain, .layout, .paragraph])
    }

    func testUnavailableModesFallBackToPlain() {
        let formatted = FormattedText(plain: "p", layout: "l", paragraph: "q", table: nil, markdown: nil)
        XCTAssertEqual(formatted.text(for: .table), "p")
        XCTAssertEqual(formatted.text(for: .markdown), "p")
    }
}
