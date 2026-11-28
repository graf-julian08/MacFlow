import AppKit
import Combine
import ServiceManagement
import SwiftUI

/// User preferences (UserDefaults). Nothing about scans is stored here.
@MainActor
final class AppSettings: ObservableObject {

    static let shared = AppSettings()
    private let defaults: UserDefaults

    private enum Key {
        static let launchAtLogin = "launchAtLogin"
        static let hotkey = "hotkey"
        static let languages = "languages"
        static let automaticLanguageDetection = "automaticLanguageDetection"
        static let playSounds = "playSounds"
    }

    @Published var launchAtLogin: Bool {
        didSet { defaults.set(launchAtLogin, forKey: Key.launchAtLogin); applyLoginItem() }
    }
    @Published var hotkey: KeyCombo {
        didSet { defaults.set(try? JSONEncoder().encode(hotkey), forKey: Key.hotkey) }
    }
    @Published var languages: [String] {
        didSet { defaults.set(languages, forKey: Key.languages) }
    }
    @Published var automaticLanguageDetection: Bool {
        didSet { defaults.set(automaticLanguageDetection, forKey: Key.automaticLanguageDetection) }
    }
    @Published var playSounds: Bool {
        didSet { defaults.set(playSounds, forKey: Key.playSounds) }
    }

    /// Scans kept in memory for the history menu.
    let historySize = 20

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        launchAtLogin = defaults.object(forKey: Key.launchAtLogin) as? Bool ?? true
        hotkey = defaults.data(forKey: Key.hotkey).flatMap { try? JSONDecoder().decode(KeyCombo.self, from: $0) } ?? .standard
        let stored = (defaults.array(forKey: Key.languages) as? [String])?.filter { TextRecognizer.supportedLanguages.contains($0) }
        languages = (stored?.isEmpty == false ? stored : nil) ?? TextRecognizer.Options.standard.languages
        automaticLanguageDetection = defaults.object(forKey: Key.automaticLanguageDetection) as? Bool ?? true
        playSounds = defaults.object(forKey: Key.playSounds) as? Bool ?? true
    }

    var recognitionOptions: TextRecognizer.Options {
        TextRecognizer.Options(languages: languages.isEmpty ? TextRecognizer.Options.standard.languages : languages,
                               automaticLanguageDetection: automaticLanguageDetection)
    }

    /// Accent used by the status card and panels — MacFlow's default (blue).
    var accentColor: Color { Color(nsColor: .systemBlue) }

    // MARK: - Login item (SMAppService, like MacFlow)

    var loginItemStatus: SMAppService.Status { SMAppService.mainApp.status }

    func applyLoginItem() {
        let service = SMAppService.mainApp
        do {
            if launchAtLogin {
                // Only when not registered yet: a login item the user turned
                // off in System Settings (.requiresApproval) stays off.
                if service.status == .notRegistered || service.status == .notFound { try service.register() }
            } else if service.status == .enabled || service.status == .requiresApproval {
                try service.unregister()
            }
        } catch {
            NSLog("MacText: login item update failed: \(error.localizedDescription)")
        }
        objectWillChange.send()
    }
}
