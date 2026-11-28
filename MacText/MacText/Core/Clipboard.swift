import AppKit

/// Copy of a pasteboard's content (all items, all types), kept in memory so
/// "Restore Previous Clipboard" can put it back exactly.
struct ClipboardSnapshot: Sendable {
    let items: [[String: Data]]
    let isEmpty: Bool

    static let empty = ClipboardSnapshot(items: [], isEmpty: true)
}

/// Writes recognised text as plain text and restores earlier content.
enum Clipboard {

    /// Snapshots larger than this are not kept (e.g. huge images); restore is
    /// then unavailable rather than partial.
    static let maximumSnapshotBytes = 64 * 1024 * 1024

    static func snapshot(_ pasteboard: NSPasteboard = .general) -> ClipboardSnapshot? {
        guard let items = pasteboard.pasteboardItems, !items.isEmpty else { return .empty }
        var total = 0
        var copy: [[String: Data]] = []
        for item in items {
            var entry: [String: Data] = [:]
            for type in item.types {
                guard let data = item.data(forType: type) else { continue }
                total += data.count
                if total > maximumSnapshotBytes { return nil }
                entry[type.rawValue] = data
            }
            if !entry.isEmpty { copy.append(entry) }
        }
        return ClipboardSnapshot(items: copy, isEmpty: copy.isEmpty)
    }

    /// Replaces the clipboard with plain text only.
    @discardableResult
    static func write(_ text: String, to pasteboard: NSPasteboard = .general) -> Bool {
        pasteboard.clearContents()
        return pasteboard.setString(text, forType: .string)
    }

    @discardableResult
    static func restore(_ snapshot: ClipboardSnapshot, to pasteboard: NSPasteboard = .general) -> Bool {
        pasteboard.clearContents()
        guard !snapshot.isEmpty else { return true }
        let items: [NSPasteboardItem] = snapshot.items.map { entry in
            let item = NSPasteboardItem()
            for (type, data) in entry { item.setData(data, forType: NSPasteboard.PasteboardType(type)) }
            return item
        }
        return pasteboard.writeObjects(items)
    }
}
