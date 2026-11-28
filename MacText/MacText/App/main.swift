import AppKit

// MacText runs in the background: no Dock icon, no menu bar icon, no window
// at launch. Opening the app again shows its settings.
MainActor.assumeIsolated {
    let app = NSApplication.shared
    let delegate = AppDelegate()
    app.delegate = delegate
    app.setActivationPolicy(.accessory)
    withExtendedLifetime(delegate) {
        app.run()
    }
}
