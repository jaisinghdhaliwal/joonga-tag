import AppKit
import SwiftUI

struct MacAccent {
    // System Settings removes this global key for Multicolour.
    // Graphite (-1) and explicit Blue are both overrides.
    let usesBrandColor: Bool

    init(preference: Int? = (CFPreferencesCopyAppValue("AppleAccentColor" as CFString,
                                                 kCFPreferencesAnyApplication) as? NSNumber)?.intValue) {
        usesBrandColor = preference == nil || preference == -2
    }

    var tint: Color { Color(nsColor: usesBrandColor ? Self.coral : .controlAccentColor) }
    private static let coral = NSColor(named: "JoongaAccent")
        ?? NSColor(srgbRed: 249 / 255, green: 66 / 255, blue: 58 / 255, alpha: 1)
    private static let ink = NSColor(srgbRed: 19 / 255, green: 30 / 255, blue: 41 / 255, alpha: 1)

    func selectionFill(active: Bool) -> Color {
        Color(nsColor: selectionBackground(active: active))
    }

    func selectionText(active: Bool) -> Color {
        Color(nsColor: selectionForeground(active: active))
    }

    func selectionBackground(active: Bool) -> NSColor {
        if !active { return .unemphasizedSelectedContentBackgroundColor }
        return usesBrandColor ? Self.coral : .selectedContentBackgroundColor
    }

    func selectionForeground(active: Bool) -> NSColor {
        if !active { return .unemphasizedSelectedTextColor }
        return usesBrandColor ? Self.ink : .alternateSelectedControlTextColor
    }
}

private struct JoongaAccentKey: EnvironmentKey {
    static let defaultValue = MacAccent()
}

extension EnvironmentValues {
    var joongaAccent: MacAccent {
        get { self[JoongaAccentKey.self] }
        set { self[JoongaAccentKey.self] = newValue }
    }
}

// Keep the tint current when Appearance settings change or the user returns to the app.
struct MacAccentModifier: ViewModifier {
    @State private var accent = MacAccent()

    func body(content: Content) -> some View {
        content
            .environment(\.joongaAccent, accent)
            .accentColor(accent.tint)
            .onReceive(NotificationCenter.default.publisher(for: NSColor.systemColorsDidChangeNotification)) { _ in
                accent = MacAccent()
            }
            .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
                accent = MacAccent()
            }
    }
}

struct MetadataStatusLabel: View {
    let title: String
    let symbol: String
    var color: Color = .orange

    var body: some View {
        Label {
            Text(title).foregroundStyle(.secondary)
        } icon: {
            Image(systemName: symbol).foregroundStyle(color)
        }
    }
}

struct AccentSegments<Value: Hashable>: View {
    let label: String
    let options: [(Value, String)]
    @Binding var selection: Value
    var inToolbar = false
    @Environment(\.joongaAccent) private var accent
    @Environment(\.isEnabled) private var enabled

    var body: some View {
        HStack(spacing: 2) {
            ForEach(options, id: \.0) { value, title in
                let selected = selection == value
                Button { selection = value } label: {
                    Text(title)
                        .font(.system(size: 12, weight: inToolbar ? .medium : (selected ? .semibold : .regular)))
                        .foregroundStyle(selected ? accent.selectionText(active: true) : Color.primary)
                        .lineLimit(1)
                        .padding(.horizontal, inToolbar ? 11 : 9)
                        .padding(.vertical, 5)
                        .background {
                            if selected {
                                if inToolbar {
                                    Capsule().fill(accent.selectionFill(active: true))
                                } else {
                                    RoundedRectangle(cornerRadius: 5).fill(accent.selectionFill(active: true))
                                }
                            }
                        }
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(selected ? [.isSelected] : [])
            }
        }
        .padding(inToolbar ? 4 : 2)
        .background {
            if !inToolbar {
                RoundedRectangle(cornerRadius: 7).fill(.quaternary.opacity(0.5))
            } else if #unavailable(macOS 26) {
                Capsule().fill(.regularMaterial)
            }
        }
        .opacity(enabled ? 1 : 0.5)
        .accessibilityElement(children: .contain)
        .accessibilityLabel(label)
    }
}
