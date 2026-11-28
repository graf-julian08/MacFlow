import Foundation

/// A link, e-mail address, phone number or date found in recognised text.
struct DetectedItem: Identifiable, Hashable, Sendable {
    enum Kind: String, Sendable { case link, email, phone, date }
    var id: String { kind.rawValue + ":" + text }
    let kind: Kind
    /// The text as it appears in the scan.
    let text: String
    /// What "Open" opens (nil: copy only).
    let url: URL?

    var symbol: String {
        switch kind {
        case .link: return "link"
        case .email: return "envelope"
        case .phone: return "phone"
        case .date: return "calendar"
        }
    }

    var openTitle: String {
        switch kind {
        case .link: return "Open"
        case .email: return "Write"
        case .phone: return "Call"
        case .date: return ""
        }
    }
}

enum DataDetection {

    private static let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue
        | NSTextCheckingResult.CheckingType.phoneNumber.rawValue
        | NSTextCheckingResult.CheckingType.date.rawValue)

    /// Unique items in reading order. Dates are copy-only: a recognised
    /// date has no reliable time zone or event to open.
    static func items(in text: String, limit: Int = 30) -> [DetectedItem] {
        guard let detector, !text.isEmpty else { return [] }
        let ns = text as NSString
        var seen = Set<String>()
        var items: [DetectedItem] = []
        detector.enumerateMatches(in: text, range: NSRange(location: 0, length: ns.length)) { match, _, stop in
            guard let match else { return }
            let raw = ns.substring(with: match.range).trimmingCharacters(in: .whitespacesAndNewlines)
            guard !raw.isEmpty else { return }
            var item: DetectedItem?
            switch match.resultType {
            case .link:
                guard let url = match.url else { break }
                if url.scheme?.lowercased() == "mailto" {
                    item = DetectedItem(kind: .email, text: raw.replacingOccurrences(of: "mailto:", with: "", options: [.caseInsensitive, .anchored]), url: url)
                } else if ["http", "https"].contains(url.scheme?.lowercased() ?? "") {
                    item = DetectedItem(kind: .link, text: raw, url: url)
                }
            case .phoneNumber:
                guard let number = match.phoneNumber else { break }
                let dial = number.filter { $0.isNumber || $0 == "+" }
                guard dial.filter(\.isNumber).count >= 6 else { break }
                item = DetectedItem(kind: .phone, text: number, url: URL(string: "tel:" + dial))
            case .date:
                item = DetectedItem(kind: .date, text: raw, url: nil)
            default:
                break
            }
            if let item, seen.insert(item.id).inserted {
                items.append(item)
                if items.count >= limit { stop.pointee = true }
            }
        }
        return items
    }
}
