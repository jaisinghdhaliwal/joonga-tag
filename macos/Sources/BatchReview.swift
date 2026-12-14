import AppKit
import SwiftUI

struct BatchReviewRow: Identifiable {
    let url: URL
    let details: [String]
    var canStage = false
    var id: URL { url }
}

private struct BatchReviewView: View {
    let rows: [BatchReviewRow]
    let detail: String
    let confirmTitle: String
    let finish: (Set<URL>) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var query = ""
    @State private var filter = "All Files"
    @State private var included: Set<URL>
    @State private var selected: URL?

    init(rows: [BatchReviewRow], detail: String, confirmTitle: String = "Stage Changes", finish: @escaping (Set<URL>) -> Void) {
        self.rows = rows
        self.detail = detail
        self.confirmTitle = confirmTitle
        self.finish = finish
        let eligible = rows.filter(\.canStage).map(\.url)
        _included = State(initialValue: Set(eligible))
        _selected = State(initialValue: eligible.first ?? rows.first?.url)
    }

    private var visible: [BatchReviewRow] {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        return rows.filter { row in
            (filter == "All Files" || row.canStage == (filter == "Ready")) &&
                (term.isEmpty || row.url.path.localizedCaseInsensitiveContains(term) ||
                    row.details.contains { $0.localizedCaseInsensitiveContains(term) })
        }
    }

    var body: some View {
        let results = visible
        let visibleReady = Set(results.filter(\.canStage).map(\.url))
        let allVisibleIncluded = visibleReady.isSubset(of: included)
        let ready = rows.filter(\.canStage).count
        VStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 10) {
                Text(detail).foregroundStyle(.secondary)
                HStack(spacing: 12) {
                    HStack(spacing: 6) {
                        Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                        TextField("Filter files or values", text: $query)
                            .textFieldStyle(.plain)
                    }
                    .padding(7)
                    .background(.quaternary.opacity(0.45), in: RoundedRectangle(cornerRadius: 6))
                    if ready > 0 {
                        AccentSegments(label: "Filter by status", options: [
                            ("All Files", "All Files"), ("Ready", "Ready"), ("Skipped", "Skipped")
                        ], selection: $filter).fixedSize()
                    }
                }
            }.padding(16)
            if ready > 0 {
                HStack {
                    Text("\(results.count) of \(rows.count) files shown")
                        .font(.caption).foregroundStyle(.secondary)
                    Spacer()
                    Button(allVisibleIncluded && !visibleReady.isEmpty ? "Exclude Shown" : "Include Shown") {
                        if allVisibleIncluded { included.subtract(visibleReady) }
                        else { included.formUnion(visibleReady) }
                    }
                    .controlSize(.small).disabled(visibleReady.isEmpty)
                }.padding(.horizontal, 16).padding(.bottom, 10)
            }
            Divider()
            HSplitView {
                List(results, selection: $selected) { row in
                    HStack(spacing: 8) {
                        if ready > 0 {
                            Toggle("Include \(row.url.lastPathComponent)", isOn: Binding(
                                get: { included.contains(row.url) },
                                set: { if $0 { included.insert(row.url) } else { included.remove(row.url) } }
                            ))
                            .labelsHidden()
                            .disabled(!row.canStage)
                        }
                        VStack(alignment: .leading, spacing: 3) {
                            Text(row.url.lastPathComponent).lineLimit(1).truncationMode(.middle)
                            Text(row.url.deletingLastPathComponent().lastPathComponent)
                                .font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer(minLength: 4)
                        if ready > 0, !row.canStage {
                            Image(systemName: "minus.circle").foregroundStyle(.secondary)
                                .accessibilityLabel("Skipped")
                        }
                    }
                    .padding(.vertical, 3)
                    .tag(row.url)
                    .help(row.url.path)
                }
                .listStyle(.inset)
                .frame(minWidth: 205, idealWidth: 255, maxWidth: 315)
                ScrollView {
                    if let row = results.first(where: { $0.url == selected }) {
                        VStack(alignment: .leading, spacing: 8) {
                            Text(row.url.lastPathComponent).font(.headline)
                            Text(row.url.path).font(.caption).foregroundStyle(.secondary)
                            Divider()
                            ForEach(row.details.indices, id: \.self) { index in
                                Text(row.details[index]).monospacedDigit().frame(maxWidth: .infinity, alignment: .leading)
                            }
                        }
                        .textSelection(.enabled)
                        .padding(16)
                    } else {
                        Text(results.isEmpty ? "No matches for this filter." : "Select a file to see its details.")
                            .foregroundStyle(.secondary).padding(16)
                    }
                }
                .frame(minWidth: 320)
                .layoutPriority(1)
            }
            Divider()
            HStack {
                Text(ready > 0 ? "\(included.count) to stage · \(rows.count - ready) skipped" : "\(rows.count) files")
                    .font(.caption).foregroundStyle(.secondary).monospacedDigit()
                Spacer()
                if ready > 0 {
                    Button("Cancel") { finish([]) }.keyboardShortcut(.cancelAction)
                    Button(confirmTitle) { finish(included) }
                        .buttonStyle(.borderedProminent).tint(accent.tint)
                        .keyboardShortcut(.defaultAction).disabled(included.isEmpty)
                } else {
                    Button("Done") { finish([]) }.keyboardShortcut(.defaultAction)
                }
            }.padding(16)
        }
        .frame(minWidth: 600, minHeight: 380)
        .onChange(of: query) { _ in chooseVisible() }
        .onChange(of: filter) { _ in chooseVisible() }
    }

    private func chooseVisible() {
        let results = visible
        if !results.contains(where: { $0.url == selected }) { selected = results.first?.url }
    }
}

private final class BatchReviewWindowDelegate: NSObject, NSWindowDelegate {
    func windowWillClose(_ notification: Notification) { NSApp.stopModal() }
}

extension Library {
    func reviewBatch(_ title: String, rows: [BatchReviewRow],
                     detail: String = "Review proposed changes. Save Changes writes the staged edits.",
                     confirmTitle: String = "Stage Changes") -> Set<URL> {
        let window = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 760, height: 480),
                             styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        window.title = title
        window.minSize = NSSize(width: 600, height: 380)
        window.isReleasedWhenClosed = false
        let delegate = BatchReviewWindowDelegate()
        window.delegate = delegate
        var result = Set<URL>()
        window.contentView = NSHostingView(rootView: BatchReviewView(rows: rows, detail: detail, confirmTitle: confirmTitle) {
            result = $0
            NSApp.stopModal()
        }.modifier(MacAccentModifier()))
        window.center()
        _ = withExtendedLifetime(delegate) { NSApp.runModal(for: window) }
        window.delegate = nil
        window.orderOut(nil)
        return result
    }
}
