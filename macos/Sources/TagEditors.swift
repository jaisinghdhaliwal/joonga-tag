import AppKit
import SwiftUI

struct TagChipFlowLayout: Layout {
    var spacing: CGFloat = 5

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let maxWidth = proposal.width ?? 260
        var x: CGFloat = 0
        var y: CGFloat = 0
        var rowHeight: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > 0 && x + size.width > maxWidth {
                x = 0
                y += rowHeight + spacing
                rowHeight = 0
            }
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
        return CGSize(width: maxWidth, height: y + rowHeight)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var x = bounds.minX
        var y = bounds.minY
        var rowHeight: CGFloat = 0
        for subview in subviews {
            let size = subview.sizeThatFits(.unspecified)
            if x > bounds.minX && x + size.width > bounds.maxX {
                x = bounds.minX
                y += rowHeight + spacing
                rowHeight = 0
            }
            subview.place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(size))
            x += size.width + spacing
            rowHeight = max(rowHeight, size.height)
        }
    }
}

struct KeywordTokenEditor: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    let row: MetadataRow
    let tag: String
    @State private var input = ""

    private var perTargetKeywords: [[String]] {
        library.editingTargets.map { url in
            if let draft = library.drafts[url.path]?[tag] {
                return TagValueSupport.parseKeywords(draft)
            }
            if let raw = library.inspectedDocuments[url.path]?[tag] {
                return TagValueSupport.parseKeywords(TagValueSupport.formatExifValue(raw))
            }
            return []
        }
    }

    private var tokenStates: [(word: String, shared: Bool)] {
        let lists = perTargetKeywords
        guard !lists.isEmpty else { return [] }
        var ordered = [String]()
        var counts = [String: Int]()
        for list in lists {
            var seenInFile = Set<String>()
            for item in list {
                let key = item.lowercased()
                guard seenInFile.insert(key).inserted else { continue }
                if counts[key] == nil { ordered.append(item) }
                counts[key, default: 0] += 1
            }
        }
        return ordered.map { word in
            (word, counts[word.lowercased()] == lists.count)
        }
    }

    private var pendingValues: Set<String?> {
        Set(library.editingTargets.map { library.drafts[$0.path]?[tag] })
    }
    private var pending: Bool { pendingValues.contains { $0 != nil } }

    var body: some View {
        let tokens = tokenStates
        VStack(alignment: .trailing, spacing: 6) {
            if !tokens.isEmpty {
                TagChipFlowLayout(spacing: 5) {
                    ForEach(tokens, id: \.word) { item in
                        HStack(spacing: 4) {
                            if !item.shared {
                                Circle()
                                    .fill(Color.orange)
                                    .frame(width: 5, height: 5)
                                    .help("Present on some selected files")
                            }
                            Text(item.word)
                                .font(.system(size: 10.5))
                                .lineLimit(1)
                            Button {
                                library.stageKeywordDelta(tag, add: [], remove: [item.word])
                            } label: {
                                Image(systemName: "xmark")
                                    .font(.system(size: 8.5, weight: .semibold))
                                    .foregroundStyle(.secondary)
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Remove \(item.word)")
                        }
                        .padding(.horizontal, 7)
                        .padding(.vertical, 3)
                        .background(
                            RoundedRectangle(cornerRadius: 5, style: .continuous)
                                .fill(item.shared ? Color.primary.opacity(0.08) : Color.orange.opacity(0.14))
                        )
                        .overlay(
                            RoundedRectangle(cornerRadius: 5, style: .continuous)
                                .strokeBorder(item.shared ? Color.primary.opacity(0.1) : Color.orange.opacity(0.35))
                        )
                    }
                }
                .frame(maxWidth: .infinity, alignment: .trailing)
            }
            HStack(spacing: 4) {
                TextField("Add keyword…", text: $input)
                    .textFieldStyle(.roundedBorder)
                    .font(.system(size: 11))
                    .onSubmit { commitInput() }
                    .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
                    .help("Press Return to add one or more comma-separated keywords.")
                if !input.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                    Button {
                        commitInput()
                    } label: {
                        Image(systemName: "plus.circle.fill")
                            .foregroundStyle(accent.tint)
                    }
                    .buttonStyle(.plain)
                }
            }
            if pending {
                Text("Unsaved").font(.system(size: 9)).foregroundStyle(.secondary)
            } else if row.mixed && tokens.contains(where: { !$0.shared }) {
                MetadataStatusLabel(title: "Mixed across selection", symbol: "circle.lefthalf.filled")
                    .font(.system(size: 9))
            }
        }
    }

    private func commitInput() {
        let additions = TagValueSupport.parseKeywords(input)
        guard !additions.isEmpty else { return }
        library.stageKeywordDelta(tag, add: additions, remove: [])
        input = ""
    }
}

struct StarRatingEditor: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    let row: MetadataRow
    let tag: String

    private var storedRow: MetadataRow { library.metadata.first { $0.id == tag } ?? row }
    private var current: String {
        library.selectedTargets.count > 1 ? storedRow.exported : library.editOriginal ? storedRow.original : storedRow.exported
    }
    private var pendingValues: Set<String?> { Set(library.editingTargets.map { library.drafts[$0.path]?[tag] }) }
    private var pending: Bool { pendingValues.contains { $0 != nil } }
    private var mixedPending: Bool { pendingValues.count > 1 }
    private var isPercent: Bool { TagValueSupport.tagName(tag) == "ratingpercent" }

    private var activeStars: Int? {
        if mixedPending { return nil }
        let raw = (pendingValues.first ?? nil) ?? (storedRow.mixed || current == "—" ? "" : current)
        guard let numeric = Double(raw.trimmingCharacters(in: .whitespacesAndNewlines)) else { return raw.isEmpty ? 0 : nil }
        if isPercent { return max(0, min(5, Int((numeric / 20.0).rounded()))) }
        return max(0, min(5, Int(numeric.rounded())))
    }

    var body: some View {
        let stars = activeStars
        let mixed = mixedPending || (storedRow.mixed && !pending)
        VStack(alignment: .trailing, spacing: 3) {
            HStack(spacing: 4) {
                ForEach(1...5, id: \.self) { star in
                    let filled = (stars ?? 0) >= star
                    Button {
                        let next = (stars == star) ? "" : (isPercent ? "\(star * 20)" : "\(star)")
                        library.stage(tag, value: next)
                    } label: {
                        Image(systemName: filled ? "star.fill" : "star")
                            .font(.system(size: 13))
                            .foregroundStyle(filled ? (mixed ? Color.orange : accent.tint) : Color.secondary)
                    }
                    .buttonStyle(.plain)
                    .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
                    .accessibilityLabel("Set rating to \(star) stars")
                }
                if (stars ?? 0) > 0 {
                    Button {
                        library.stage(tag, value: "")
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 10.5))
                            .foregroundStyle(.tertiary)
                    }
                    .buttonStyle(.plain)
                    .help("Clear rating")
                }
            }
            if mixedPending {
                MetadataStatusLabel(title: "Pending edits differ", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            } else if pending {
                Text("Unsaved").font(.system(size: 9)).foregroundStyle(.secondary)
            } else if storedRow.mixed {
                MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            }
        }
    }
}

struct ColourLabelEditor: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    let row: MetadataRow
    let tag: String

    private var storedRow: MetadataRow { library.metadata.first { $0.id == tag } ?? row }
    private var current: String {
        library.selectedTargets.count > 1 ? storedRow.exported : library.editOriginal ? storedRow.original : storedRow.exported
    }
    private var pendingValues: Set<String?> { Set(library.editingTargets.map { library.drafts[$0.path]?[tag] }) }
    private var pending: Bool { pendingValues.contains { $0 != nil } }
    private var mixedPending: Bool { pendingValues.count > 1 }
    private var effectiveValue: String {
        if mixedPending { return "" }
        return (pendingValues.first ?? nil) ?? (storedRow.mixed || current == "—" ? "" : current)
    }

    private func swatchColor(_ name: String) -> Color {
        switch name.lowercased() {
        case "red": return .red
        case "yellow": return .yellow
        case "green": return .green
        case "blue": return .blue
        case "purple": return .purple
        default: return .clear
        }
    }

    var body: some View {
        let active = effectiveValue
        let mixed = mixedPending || (storedRow.mixed && !pending)
        let isCustom = !active.isEmpty && !TagValueSupport.standardLabels.contains { $0.caseInsensitiveCompare(active) == .orderedSame }
        VStack(alignment: .trailing, spacing: 4) {
            HStack(spacing: 6) {
                ForEach(TagValueSupport.standardLabels, id: \.self) { label in
                    let isSelected = !mixed && active.caseInsensitiveCompare(label) == .orderedSame
                    Button {
                        library.stage(tag, value: label)
                    } label: {
                        ZStack {
                            if label.isEmpty {
                                Circle()
                                    .strokeBorder(Color.secondary.opacity(0.55), lineWidth: 1.2)
                                    .frame(width: 14, height: 14)
                            } else {
                                Circle()
                                    .fill(swatchColor(label))
                                    .frame(width: 14, height: 14)
                            }
                            if isSelected {
                                Circle()
                                    .strokeBorder(accent.tint, lineWidth: 2)
                                    .frame(width: 19, height: 19)
                            }
                        }
                        .frame(width: 20, height: 20)
                    }
                    .buttonStyle(.plain)
                    .help(label.isEmpty ? "No colour label" : label)
                    .accessibilityLabel(label.isEmpty ? "No label" : "\(label) label")
                    .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
                }
            }
            if isCustom {
                Text("Custom: \(active)")
                    .font(.system(size: 9.5))
                    .foregroundStyle(.secondary)
            }
            if mixedPending {
                MetadataStatusLabel(title: "Pending edits differ", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            } else if pending {
                Text("Unsaved").font(.system(size: 9)).foregroundStyle(.secondary)
            } else if storedRow.mixed {
                MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            }
        }
    }
}

struct MultilineTagEditor: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    let row: MetadataRow
    let tag: String

    private var storedRow: MetadataRow { library.metadata.first { $0.id == tag } ?? row }
    private var current: String {
        library.selectedTargets.count > 1 ? storedRow.exported : library.editOriginal ? storedRow.original : storedRow.exported
    }
    private var pendingValues: Set<String?> { Set(library.editingTargets.map { library.drafts[$0.path]?[tag] }) }
    private var pending: Bool { pendingValues.contains { $0 != nil } }
    private var mixedPending: Bool { pendingValues.count > 1 }

    var body: some View {
        VStack(alignment: .trailing, spacing: 4) {
            TextField(storedRow.mixed || mixedPending ? "Multiple values" : "Enter text…", text: Binding(
                get: { mixedPending ? "" : (pendingValues.first ?? nil) ?? (storedRow.mixed || current == "—" ? "" : current) },
                set: { value in
                    let displayed = mixedPending ? "" : (pendingValues.first ?? nil) ?? (storedRow.mixed || current == "—" ? "" : current)
                    if value != displayed { library.stage(tag, value: value) }
                }
            ), axis: .vertical)
            .lineLimit(2...5)
            .textFieldStyle(.roundedBorder)
            .multilineTextAlignment(.leading)
            .font(.system(size: 11))
            .foregroundStyle(.primary)
            .overlay(RoundedRectangle(cornerRadius: 5).strokeBorder(
                pending ? accent.tint.opacity(0.65) : storedRow.mixed ? Color.orange.opacity(0.45) : .clear))
            .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
            .accessibilityLabel("Edit " + readable(row.name))
            .help("Writes " + tag + " to the selected files when you choose Save Changes.")
            if mixedPending {
                MetadataStatusLabel(title: "Pending edits differ", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            } else if pending {
                Text("Unsaved").font(.system(size: 9)).foregroundStyle(.secondary)
            }
        }
    }
}

struct EnumTagPicker: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    let row: MetadataRow
    let tag: String
    let options: [String]

    private var storedRow: MetadataRow { library.metadata.first { $0.id == tag } ?? row }
    private var current: String {
        library.selectedTargets.count > 1 ? storedRow.exported : library.editOriginal ? storedRow.original : storedRow.exported
    }
    private var pendingValues: Set<String?> { Set(library.editingTargets.map { library.drafts[$0.path]?[tag] }) }
    private var pending: Bool { pendingValues.contains { $0 != nil } }
    private var mixedPending: Bool { pendingValues.count > 1 }

    var body: some View {
        let effective = mixedPending ? "" : (pendingValues.first ?? nil) ?? (storedRow.mixed || current == "—" ? "" : current)
        let choices = ([effective] + options).filter { !$0.isEmpty }.reduce(into: [String]()) { acc, val in
            if !acc.contains(val) { acc.append(val) }
        }
        VStack(alignment: .trailing, spacing: 4) {
            Menu {
                Button("Not set") { library.stage(tag, value: "") }
                Divider()
                ForEach(choices, id: \.self) { option in
                    Button {
                        library.stage(tag, value: option)
                    } label: {
                        if effective == option && !mixedPending && !storedRow.mixed {
                            Label(option, systemImage: "checkmark")
                        } else {
                            Text(option)
                        }
                    }
                }
            } label: {
                HStack(spacing: 4) {
                    Text(mixedPending || (storedRow.mixed && !pending) ? "Multiple values" : effective.isEmpty ? "Not set" : effective)
                        .lineLimit(1)
                        .truncationMode(.tail)
                        .foregroundStyle(effective.isEmpty ? .secondary : .primary)
                    Spacer(minLength: 2)
                    Image(systemName: "chevron.up.chevron.down")
                        .font(.system(size: 9))
                        .foregroundStyle(.secondary)
                }
                .font(.system(size: 11))
                .padding(.horizontal, 8)
                .padding(.vertical, 4)
                .background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 5, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 5, style: .continuous).strokeBorder(
                    pending ? accent.tint.opacity(0.65) : storedRow.mixed ? Color.orange.opacity(0.45) : Color.primary.opacity(0.14)))
            }
            .menuStyle(.borderlessButton)
            .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
            .help("Writes " + tag + " to the selected files when you choose Save Changes.")
            if mixedPending {
                MetadataStatusLabel(title: "Pending edits differ", symbol: "circle.lefthalf.filled").font(.system(size: 9))
            } else if pending {
                Text("Unsaved").font(.system(size: 9)).foregroundStyle(.secondary)
            }
        }
    }
}

struct AddTagSheet: View {
    @ObservedObject var library: Library
    @Environment(\.dismiss) private var dismiss
    @Environment(\.joongaAccent) private var accent
    @State private var query = ""
    @State private var tagInput = ""
    @State private var valueInput = ""

    private var matches: [TagDefinition] { TagCatalog.search(query) }
    private var validTag: Bool {
        let trimmed = tagInput.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.range(of: #"\A[A-Za-z][A-Za-z0-9:#_-]*\z"#, options: .regularExpression) != nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Add Metadata Tag")
                .font(.title3.weight(.semibold))
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search standard tags (e.g. Rating, Lens, Copyright, Headline)…", text: $query)
                    .textFieldStyle(.plain)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill") }
                        .buttonStyle(.plain)
                        .foregroundStyle(.secondary)
                }
            }
            .padding(8)
            .background(.quaternary.opacity(0.45), in: RoundedRectangle(cornerRadius: 7))

            List(matches) { item in
                Button {
                    tagInput = item.tag
                } label: {
                    HStack(alignment: .center, spacing: 10) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(item.label).font(.system(size: 12, weight: .medium)).foregroundStyle(.primary)
                            Text("\(item.tag) · \(item.detail)").font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Text(item.category)
                            .font(.caption2)
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(.quaternary.opacity(0.5), in: Capsule())
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .padding(.vertical, 2)
            }
            .listStyle(.inset)
            .frame(height: 210)
            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Color.primary.opacity(0.08)))

            VStack(alignment: .leading, spacing: 8) {
                Text("Tag & Value").font(.caption).foregroundStyle(.secondary)
                HStack(spacing: 8) {
                    TextField("Tag name, e.g. XMP-dc:Title", text: $tagInput)
                    TextField("Value (optional)", text: $valueInput)
                }
                .textFieldStyle(.roundedBorder)
            }

            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Stage Tag") {
                    let cleanTag = tagInput.trimmingCharacters(in: .whitespacesAndNewlines)
                    library.stage(cleanTag, value: valueInput)
                    library.message = "Staged \(cleanTag) for \(library.editingTargets.count) files."
                    dismiss()
                }
                .buttonStyle(.borderedProminent)
                .tint(accent.tint)
                .keyboardShortcut(.defaultAction)
                .disabled(!validTag || library.editingTargets.isEmpty)
            }
        }
        .padding(20)
        .frame(width: 520)
    }
}
