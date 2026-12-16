import SwiftUI

struct FavouriteToolbar: View {
    @ObservedObject var library: Library
    let save: () -> Void
    @State private var showing = false
    @Environment(\.controlActiveState) private var activeState

    var body: some View {
        HStack(spacing: 3) {
            Button(action: save) {
                Image(systemName: "star")
                    .font(.system(size: 13.5, weight: .medium))
                    .opacity(activeState == .inactive ? 0.45 : 1)
                    .frame(minWidth: 18, minHeight: 28)
                    .contentShape(Rectangle())
            }
            .help("Save current location")
            .accessibilityLabel("Save current location")
            .disabled(library.busy)
            Button { showing.toggle() } label: {
                Image(systemName: "chevron.down")
                    .font(.system(size: 10, weight: .semibold))
                    .opacity(activeState == .inactive ? 0.45 : 1)
                    .frame(minWidth: 12, minHeight: 28)
                    .contentShape(Rectangle())
            }
            .help("Show favourites")
            .accessibilityLabel("Show favourites")
            .popover(isPresented: $showing, arrowEdge: .bottom) {
                    VStack(alignment: .leading, spacing: 6) {
                        Button("Save Current Location…") { showing = false; save() }
                            .buttonStyle(FavouriteHighlight())
                            .disabled(library.busy || (library.lastMapPoint == nil && library.selectedMapLocation == nil))
                        Divider()
                        if library.favouriteLocations.isEmpty {
                            Text("No saved favourites").foregroundStyle(.secondary).padding(6)
                        } else {
                            ScrollView {
                                VStack(spacing: 2) {
                                    ForEach(library.favouriteLocations) { favourite in
                                        HStack(spacing: 4) {
                                            Button {
                                                library.focusMapPoint(favourite.point)
                                                showing = false
                                            } label: {
                                                VStack(alignment: .leading, spacing: 1) {
                                                    Text(favourite.name)
                                                    if !favourite.addressSummary.isEmpty {
                                                        Text(favourite.addressSummary)
                                                            .font(.system(size: 10))
                                                            .foregroundStyle(.secondary)
                                                            .lineLimit(1)
                                                    }
                                                }
                                            }.buttonStyle(FavouriteHighlight())
                                            Button {
                                                showing = false
                                                library.editingFavourite = favourite
                                            } label: { Image(systemName: "pencil") }
                                            .help("Edit address details")
                                            .accessibilityLabel("Edit \(favourite.name)")
                                            Button {
                                                library.stageLocation(favourite.point, targets: library.selectedTargets, addressOverride: favourite.resolvedAddress)
                                                library.focusMapPoint(favourite.point)
                                                showing = false
                                            } label: { Image(systemName: "mappin") }
                                            .help("Apply to selection")
                                            .accessibilityLabel("Apply \(favourite.name) to selection")
                                            .disabled(library.busy || library.exif == nil || library.selectedTargets.isEmpty)
                                            Button {
                                                library.removeFavouriteLocation(id: favourite.id)
                                            } label: { Image(systemName: "trash") }
                                            .help("Remove favourite")
                                            .accessibilityLabel("Remove \(favourite.name)")
                                        }
                                    }
                                }
                            }.frame(height: CGFloat(min(7, library.favouriteLocations.count)) * 38)
                        }
                    }.frame(width: 290).padding(10)
                }
        }
        .buttonStyle(.borderless)
        .padding(.leading, 8)
        .padding(.trailing, 10)
    }
}

private struct FavouriteHighlight: ButtonStyle {
    @Environment(\.joongaAccent) private var accent
    @Environment(\.isEnabled) private var enabled
    @State private var hovered = false

    func makeBody(configuration: Configuration) -> some View {
        let highlighted = enabled && (hovered || configuration.isPressed)
        configuration.label
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(6)
            .foregroundStyle(highlighted ? accent.selectionText(active: true) : enabled ? Color.primary : .secondary)
            .background(highlighted ? accent.selectionFill(active: true) : .clear, in: RoundedRectangle(cornerRadius: 5))
            .contentShape(Rectangle())
            .onHover { hovered = $0 }
    }
}
