import CoreGraphics
import Foundation

/// The output modes offered in the result panel.
enum TextMode: String, CaseIterable, Identifiable, Sendable {
    case plain, layout, paragraph, table, markdown
    var id: String { rawValue }
    var title: String {
        switch self {
        case .plain: return "Plain Text"
        case .layout: return "Keep Layout"
        case .paragraph: return "Single Paragraph"
        case .table: return "Table"
        case .markdown: return "Markdown"
        }
    }
}

enum TableStyle: String, CaseIterable, Identifiable, Sendable {
    case tsv, markdown
    var id: String { rawValue }
    var title: String { self == .tsv ? "TSV" : "Markdown" }
}

/// Texts for every mode that can be produced reliably from a result.
/// Modes whose structure was not detected are absent — never faked.
struct FormattedText: Sendable, Equatable {
    var plain: String
    var layout: String
    var paragraph: String
    var table: [[String]]?
    var markdown: String?

    var availableModes: [TextMode] {
        var modes: [TextMode] = [.plain, .layout, .paragraph]
        if table != nil { modes.append(.table) }
        if markdown != nil { modes.append(.markdown) }
        return modes
    }

    func text(for mode: TextMode, tableStyle: TableStyle = .tsv) -> String {
        switch mode {
        case .plain: return plain
        case .layout: return layout
        case .paragraph: return paragraph
        case .table:
            guard let table else { return plain }
            return tableStyle == .tsv ? TextFormatter.tsv(table) : TextFormatter.markdownTable(table)
        case .markdown: return markdown ?? plain
        }
    }
}

/// Turns recognised lines into text. OCR provides text and positions only —
/// no fonts, weights or styles — so every mode is about layout and
/// structure, derived from geometry.
enum TextFormatter {

    // MARK: - Rows

    struct Row: Equatable {
        var segments: [OCRLine]
        var box: CGRect { segments.reduce(segments[0].box) { $0.union($1.box) } }
        var height: CGFloat { segments.map(\.box.height).sorted()[segments.count / 2] }
    }

    /// Groups lines that share a baseline band into rows, top to bottom,
    /// each sorted left to right.
    static func rows(_ lines: [OCRLine]) -> [Row] {
        let usable = lines.filter { !$0.text.trimmingCharacters(in: .whitespaces).isEmpty && $0.box.height > 0 }
            .sorted { $0.box.midY < $1.box.midY }
        var rows: [Row] = []
        for line in usable {
            if let index = rows.lastIndex(where: { belongsToRow(line, $0) }) {
                rows[index].segments.append(line)
            } else {
                rows.append(Row(segments: [line]))
            }
        }
        for i in rows.indices { rows[i].segments.sort { $0.box.minX < $1.box.minX } }
        return rows.sorted { $0.box.minY < $1.box.minY }
    }

    private static func belongsToRow(_ line: OCRLine, _ row: Row) -> Bool {
        let r = row.box
        let overlap = min(line.box.maxY, r.maxY) - max(line.box.minY, r.minY)
        guard overlap > 0.5 * min(line.box.height, row.height) else { return false }
        // Never merge a line into a row where it would overlap a segment
        // horizontally (that would be a second line in the same column).
        return !row.segments.contains { $0.box.minX < line.box.maxX && line.box.minX < $0.box.maxX }
    }

    static func medianHeight(_ rows: [Row]) -> CGFloat {
        let heights = rows.map(\.height).sorted()
        return heights.isEmpty ? 1 : max(1, heights[heights.count / 2])
    }

    // MARK: - Columns of prose

    /// Detects a two-column page (a vertical gutter crossing most rows with
    /// long text on both sides) and returns rows in reading order: the left
    /// column top to bottom, then the right one.
    static func readingOrder(_ rows: [Row]) -> [Row] {
        guard rows.count >= 3, let gutter = proseGutter(rows) else { return rows }
        var left: [Row] = [], right: [Row] = []
        for row in rows {
            let l = row.segments.filter { $0.box.midX < gutter }
            let r = row.segments.filter { $0.box.midX >= gutter }
            if !l.isEmpty { left.append(Row(segments: l)) }
            if !r.isEmpty { right.append(Row(segments: r)) }
        }
        return left + right
    }

    static func proseGutter(_ rows: [Row]) -> CGFloat? {
        let split = rows.filter { $0.segments.count == 2 }
        guard split.count >= 3, Double(split.count) >= 0.6 * Double(rows.count) else { return nil }
        // Both sides must read like prose, not like table cells.
        let avgLeft = split.map { Double($0.segments[0].text.count) }.reduce(0, +) / Double(split.count)
        let avgRight = split.map { Double($0.segments[1].text.count) }.reduce(0, +) / Double(split.count)
        guard avgLeft >= 18, avgRight >= 18 else { return nil }
        let leftEdge = split.map { $0.segments[0].box.maxX }.max()!
        let rightEdge = split.map { $0.segments[1].box.minX }.min()!
        guard rightEdge > leftEdge else { return nil }
        // No single-segment row may cross the gutter.
        let gutter = (leftEdge + rightEdge) / 2
        let crossing = rows.filter { $0.segments.count == 1 && $0.segments[0].box.minX < gutter && $0.segments[0].box.maxX > gutter }
        return crossing.isEmpty ? gutter : nil
    }

    // MARK: - Modes

    static func format(_ result: OCRResult) -> FormattedText {
        let visual = rows(result.lines)
        let ordered = readingOrder(visual)
        let plain = ordered.map { rowText($0, separator: " ") }.joined(separator: "\n")
        // Columns of running text are prose, never a table — even when
        // Vision's document analysis reports them as one.
        let table = proseGutter(visual) == nil ? (tableFromStructure(result.structure) ?? detectTable(visual)) : nil
        return FormattedText(
            plain: plain,
            layout: layout(ordered),
            paragraph: paragraph(ordered.map { rowText($0, separator: " ") }),
            table: table,
            markdown: markdown(ordered, structure: result.structure, table: table)
        )
    }

    static func rowText(_ row: Row, separator: String) -> String {
        row.segments.map { $0.text.trimmingCharacters(in: .whitespaces) }.joined(separator: separator)
    }

    /// Line breaks as in the image, blank lines between paragraphs, leading
    /// indentation and wide horizontal gaps kept as tabs.
    static func layout(_ rows: [Row]) -> String {
        guard !rows.isEmpty else { return "" }
        let unit = medianHeight(rows)
        let left = rows.map(\.box.minX).min() ?? 0
        var out: [String] = []
        for (i, row) in rows.enumerated() {
            if i > 0 {
                let gap = row.box.minY - rows[i - 1].box.maxY
                if gap > 0.8 * unit || row.box.minY < rows[i - 1].box.minY { out.append("") }
            }
            let level = min(4, max(0, Int(((row.box.minX - left) / (2 * unit)).rounded())))
            var text = String(repeating: "    ", count: level)
            for (j, seg) in row.segments.enumerated() {
                if j > 0 {
                    let gap = seg.box.minX - row.segments[j - 1].box.maxX
                    text += gap > 2 * unit ? "\t" : " "
                }
                text += seg.text.trimmingCharacters(in: .whitespaces)
            }
            out.append(text)
        }
        return out.joined(separator: "\n")
    }

    /// Joins lines into one paragraph, resolving hyphenation at line ends.
    static func paragraph(_ lines: [String]) -> String {
        var result = ""
        for raw in lines {
            let line = raw.trimmingCharacters(in: .whitespaces)
            guard !line.isEmpty else { continue }
            if result.isEmpty { result = line; continue }
            result = join(result, line)
        }
        return result.replacingOccurrences(of: "  +", with: " ", options: .regularExpression)
    }

    static let hyphens: Set<Character> = ["-", "\u{2010}", "\u{00AD}"]
    static let conjunctions: Set<String> = ["und", "oder", "bzw.", "sowie", "and", "or", "et", "ou", "e", "o"]

    /// Joins two consecutive lines:
    /// "Bundes-" + "länder" → "Bundesländer" (word broken across lines),
    /// "Nord-" + "Süd" → "Nord-Süd" (real hyphen, next word capitalised),
    /// "Ein-" + "und Ausgang" → "Ein- und Ausgang" (suspended hyphen).
    static func join(_ a: String, _ b: String) -> String {
        guard let last = a.last, hyphens.contains(last) else { return a + " " + b }
        let stem = a.dropLast()
        guard let before = stem.last, before.isLetter else { return a + " " + b }
        let nextWord = b.split(separator: " ").first.map(String.init) ?? ""
        if conjunctions.contains(nextWord.lowercased()) {
            return String(stem) + "- " + b
        }
        guard let first = b.first else { return a }
        if first.isLowercase {
            return String(stem) + b
        }
        // Keep a genuine hyphen ("Nord-Süd", "E-Mail"); drop soft hyphens.
        return (last == "\u{00AD}" ? String(stem) : String(stem) + "-") + b
    }

    // MARK: - Tables

    static func tableFromStructure(_ structure: OCRStructure?) -> [[String]]? {
        guard let tables = structure?.tables else { return nil }
        let usable = tables.filter { $0.count >= 2 && ($0.map(\.count).max() ?? 0) >= 2 }
        guard let best = usable.max(by: { $0.count * ($0.first?.count ?? 0) < $1.count * ($1.first?.count ?? 0) }) else { return nil }
        let width = best.map(\.count).max() ?? 0
        return best.map { $0 + Array(repeating: "", count: width - $0.count) }
    }

    /// Detects aligned columns. Requires at least two columns and two rows,
    /// most rows filled in two or more cells, and short cell texts (prose
    /// in two columns is not a table).
    static func detectTable(_ rows: [Row]) -> [[String]]? {
        let multi = rows.filter { $0.segments.count >= 2 }
        guard multi.count >= 2, Double(multi.count) >= 0.6 * Double(rows.count) else { return nil }
        let unit = medianHeight(rows)
        let tolerance = max(4, 1.2 * unit)
        // Column anchors: clusters of segment left edges.
        var anchors: [(x: CGFloat, count: Int)] = []
        for x in rows.flatMap({ $0.segments.map(\.box.minX) }).sorted() {
            if let last = anchors.last, x - last.x <= tolerance {
                let n = CGFloat(last.count)
                anchors[anchors.count - 1] = ((last.x * n + x) / (n + 1), last.count + 1)
            } else {
                anchors.append((x, 1))
            }
        }
        let minimumSupport = max(2, Int((Double(rows.count) * 0.4).rounded(.up)))
        let columns = anchors.filter { $0.count >= minimumSupport }.map(\.x)
        guard columns.count >= 2 else { return nil }
        var table: [[String]] = []
        for row in rows {
            var cells = Array(repeating: "", count: columns.count)
            for seg in row.segments {
                let index = columns.lastIndex(where: { $0 <= seg.box.minX + tolerance }) ?? 0
                let text = seg.text.trimmingCharacters(in: .whitespaces)
                cells[index] = cells[index].isEmpty ? text : cells[index] + " " + text
            }
            table.append(cells)
        }
        let filled = table.filter { $0.filter { !$0.isEmpty }.count >= 2 }.count
        guard Double(filled) >= 0.6 * Double(table.count) else { return nil }
        let cellTexts = table.flatMap { $0 }.filter { !$0.isEmpty }
        let averageLength = Double(cellTexts.map(\.count).reduce(0, +)) / Double(max(1, cellTexts.count))
        guard averageLength <= 40 else { return nil }
        return table
    }

    static func tsv(_ table: [[String]]) -> String {
        table.map { row in
            row.map { $0.replacingOccurrences(of: "\t", with: " ").replacingOccurrences(of: "\n", with: " ") }
                .joined(separator: "\t")
        }.joined(separator: "\n")
    }

    static func markdownTable(_ table: [[String]]) -> String {
        guard let header = table.first else { return "" }
        func cell(_ s: String) -> String {
            s.replacingOccurrences(of: "|", with: "\\|").replacingOccurrences(of: "\n", with: " ")
        }
        var lines = ["| " + header.map(cell).joined(separator: " | ") + " |",
                     "|" + header.map { _ in " --- " }.joined(separator: "|") + "|"]
        for row in table.dropFirst() { lines.append("| " + row.map(cell).joined(separator: " | ") + " |") }
        return lines.joined(separator: "\n")
    }

    // MARK: - Markdown

    static let bulletPattern = try! NSRegularExpression(pattern: #"^\s*([•·▪◦●○■□‣➢►\-–—*])\s+(.+)$"#)
    static let numberPattern = try! NSRegularExpression(pattern: #"^\s*(\d{1,3})[.)]\s+(.+)$"#)

    enum ListMarker: Equatable { case bullet, number(Int) }

    static func listItem(_ text: String) -> (ListMarker, String)? {
        let ns = text as NSString
        let range = NSRange(location: 0, length: ns.length)
        if let m = bulletPattern.firstMatch(in: text, range: range) {
            return (.bullet, ns.substring(with: m.range(at: 2)))
        }
        if let m = numberPattern.firstMatch(in: text, range: range), let n = Int(ns.substring(with: m.range(at: 1))) {
            return (.number(n), ns.substring(with: m.range(at: 2)))
        }
        return nil
    }

    /// Markdown from layout: lists (bullet and numbered markers) and
    /// headings (rows clearly taller than body text). Returned only when
    /// such structure was actually found.
    static func markdown(_ rows: [Row], structure: OCRStructure?, table: [[String]]?) -> String? {
        guard !rows.isEmpty else { return nil }
        let body = medianHeight(rows)
        var blocks: [String] = []
        var paragraphLines: [String] = []
        var foundStructure = false
        var previous: Row?

        func flushParagraph() {
            if !paragraphLines.isEmpty {
                blocks.append(escape(paragraph(paragraphLines)))
                paragraphLines = []
            }
        }

        for row in rows {
            let text = rowText(row, separator: " ")
            let gap = previous.map { row.box.minY - $0.box.maxY } ?? 0
            if gap > 0.8 * body { flushParagraph() }
            if let (marker, content) = listItem(text) {
                flushParagraph()
                let line: String
                switch marker {
                case .bullet: line = "- " + escape(content)
                case .number(let n): line = "\(n). " + escape(content)
                }
                if let last = blocks.last, last.hasPrefix("- ") || last.range(of: #"^\d+\. "#, options: .regularExpression) != nil,
                   gap <= 0.8 * body {
                    blocks[blocks.count - 1] += "\n" + line
                } else {
                    blocks.append(line)
                }
                foundStructure = true
            } else if row.height >= 1.45 * body, text.count <= 80, !text.hasSuffix("."), rows.count > 1 {
                flushParagraph()
                let level = (structure?.title.map { $0.trimmingCharacters(in: .whitespaces) == text } ?? false) ? "# " : "## "
                blocks.append(level + escape(text))
                foundStructure = true
            } else {
                paragraphLines.append(text)
            }
            previous = row
        }
        flushParagraph()
        if let table, !foundStructure {
            // A table on its own is structure Markdown can express.
            return markdownTable(table)
        }
        if let structure, !structure.lists.isEmpty { foundStructure = true }
        return foundStructure ? blocks.joined(separator: "\n\n") : nil
    }

    /// Escapes characters that would otherwise start Markdown syntax.
    static func escape(_ text: String) -> String {
        var out = ""
        for (i, ch) in text.enumerated() {
            if "\\`*_[]<>".contains(ch) { out.append("\\") }
            else if i == 0 && "#>+|".contains(ch) { out.append("\\") }
            out.append(ch)
        }
        if let range = out.range(of: #"^\d+\. "#, options: .regularExpression) {
            let digits = out[range].dropLast(2)
            out.replaceSubrange(range, with: "\(digits)\\. ")
        }
        if out.hasPrefix("- ") || out.hasPrefix("-\t") { out = "\\" + out }
        return out
    }
}
