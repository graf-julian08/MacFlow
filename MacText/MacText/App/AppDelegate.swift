import AppKit
import ServiceManagement

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {

    /// Sent by a second copy of MacText (e.g. `open -n`) to the running one.
    static let showSettingsNotification = Notification.Name("com.mactext.app.showSettings")
    private var observers: [NSObjectProtocol] = []

    // MARK: - Lifecycle

    func applicationDidFinishLaunching(_ notification: Notification) {
        if handOverToRunningInstance() { return }

        setupMainMenu()

        let coordinator = ScanCoordinator.shared
        coordinator.onShowResult = { ResultPanelController.shared.show($0) }
        coordinator.onOpenSettings = { SettingsWindow.shared.show() }
        coordinator.onScanUpdated = { ResultPanelController.shared.scanUpdated($0) }
        HotkeyManager.shared.onPressed = { ScanCoordinator.shared.hotkeyPressed() }
        registerHotkey(reportFailure: true)

        AppSettings.shared.applyLoginItem()     // idempotent
        observeSystem()
        warmUpRecognition()

        let defaults = UserDefaults.standard
        if !defaults.bool(forKey: "didFirstLaunch") {
            defaults.set(true, forKey: "didFirstLaunch")
            if Permissions.hasScreenRecording { SettingsWindow.shared.show() } else { PermissionPrompt.shared.show() }
        } else {
            HUDController.shared.info(title: "MacText is ready",
                                      detail: "Press \(AppSettings.shared.hotkey.displayString) and drag over any text.",
                                      symbol: "text.viewfinder")
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        SettingsWindow.shared.show()
        return true
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    func applicationWillTerminate(_ notification: Notification) {
        ScanCoordinator.shared.cancelAll()
        HotkeyManager.shared.unregister()
    }

    /// Single instance: a second copy asks the first to show its settings
    /// and quits.
    private func handOverToRunningInstance() -> Bool {
        guard let id = Bundle.main.bundleIdentifier else { return false }
        let others = NSRunningApplication.runningApplications(withBundleIdentifier: id).filter { $0 != .current }
        guard !others.isEmpty else {
            DistributedNotificationCenter.default().addObserver(self, selector: #selector(showSettingsRequested),
                                                                name: Self.showSettingsNotification, object: nil)
            return false
        }
        DistributedNotificationCenter.default().postNotificationName(Self.showSettingsNotification, object: nil,
                                                                     userInfo: nil, deliverImmediately: true)
        NSApp.terminate(nil)
        return true
    }

    @objc private func showSettingsRequested() {
        SettingsWindow.shared.show()
    }

    // MARK: - Speed

    /// Loads Vision's models in the background so the first scan is as
    /// fast as every later one (cold loading can take many seconds).
    private func warmUpRecognition() {
        let options = AppSettings.shared.recognitionOptions
        Task.detached(priority: .utility) { await TextRecognizer.warmUp(options: options) }
    }

    // MARK: - Hotkey

    private func registerHotkey(reportFailure: Bool) {
        do {
            try HotkeyManager.shared.register(AppSettings.shared.hotkey)
        } catch {
            guard reportFailure else { return }
            HUDController.shared.fail(nil, title: "Shortcut \(AppSettings.shared.hotkey.displayString) is unavailable",
                                      detail: error.localizedDescription,
                                      action: HUDAction(title: "Change") { SettingsWindow.shared.show() })
        }
    }

    // MARK: - Sleep, wake, displays, user switching

    private func observeSystem() {
        let workspace = NSWorkspace.shared.notificationCenter
        let cancel: @Sendable (Notification) -> Void = { _ in MainActor.assumeIsolated { ScanCoordinator.shared.cancelAll() } }
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.screensDidSleepNotification, NSWorkspace.sessionDidResignActiveNotification] {
            observers.append(workspace.addObserver(forName: name, object: nil, queue: .main, using: cancel))
        }
        for name in [NSWorkspace.didWakeNotification, NSWorkspace.sessionDidBecomeActiveNotification] {
            observers.append(workspace.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    if HotkeyManager.shared.combo == nil { self?.registerHotkey(reportFailure: false) } else { HotkeyManager.shared.refresh() }
                    self?.warmUpRecognition()
                }
            })
        }
        // Displays added, removed or rearranged: an open overlay no longer
        // matches the screens, so it is cancelled rather than misplaced.
        observers.append(NotificationCenter.default.addObserver(forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated {
                if ScanCoordinator.shared.state == .selecting { ScanCoordinator.shared.cancelAll() }
            }
        })
    }

    // MARK: - Main menu

    /// Background apps show no menu bar, but key equivalents still route
    /// through the main menu: without it ⌘C/⌘V/⌘A/⌘Z would not work in the
    /// result editor and ⌘W/⌘M not in panels.
    private func setupMainMenu() {
        let main = NSMenu()
        func submenu(_ title: String, _ items: [NSMenuItem]) {
            let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            let menu = NSMenu(title: title)
            items.forEach { menu.addItem($0) }
            item.submenu = menu
            main.addItem(item)
        }
        func item(_ title: String, _ action: Selector, _ key: String, _ mods: NSEvent.ModifierFlags = .command) -> NSMenuItem {
            let i = NSMenuItem(title: title, action: action, keyEquivalent: key)
            i.keyEquivalentModifierMask = mods
            return i
        }
        let settings = item("Settings…", #selector(showSettingsRequested), ",")
        settings.target = self
        let find = item("Find…", #selector(NSTextView.performFindPanelAction(_:)), "f")
        find.tag = Int(NSFindPanelAction.showFindPanel.rawValue)
        submenu("MacText", [settings, .separator(), item("Hide MacText", #selector(NSApplication.hide(_:)), "h"),
                            item("Quit MacText", #selector(NSApplication.terminate(_:)), "q")])
        submenu("Edit", [item("Undo", Selector(("undo:")), "z"), item("Redo", Selector(("redo:")), "z", [.command, .shift]), .separator(),
                         item("Cut", #selector(NSText.cut(_:)), "x"), item("Copy", #selector(NSText.copy(_:)), "c"),
                         item("Paste", #selector(NSText.paste(_:)), "v"), item("Select All", #selector(NSText.selectAll(_:)), "a"),
                         .separator(), find])
        submenu("Window", [item("Close", #selector(NSWindow.performClose(_:)), "w"), item("Minimize", #selector(NSWindow.performMiniaturize(_:)), "m"),
                           item("Zoom", #selector(NSWindow.performZoom(_:)), "")])
        NSApp.mainMenu = main
    }
}
