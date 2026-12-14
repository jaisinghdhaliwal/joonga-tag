import Foundation

/// Composite values are calculated by ExifTool. Route familiar editable values
/// to their underlying stored tags; never attempt to write a calculated field.
func editableMetadataTag(_ row: MetadataRow, rows: [MetadataRow]) -> String? {
    if ["File", "ExifTool", "System"].contains(row.group) { return nil }
    guard row.group == "Composite" else { return row.id }
    let aliases = ["LensID": "LensModel", "Aperture": "FNumber", "ShutterSpeed": "ExposureTime"]
    guard let tag = aliases[row.name] else { return nil }
    return rows.first { $0.name == tag && !["Composite", "File", "ExifTool", "System"].contains($0.group) }?.id ?? tag
}

/// Keep a consistent set of common fields available even on stripped exports.
/// Existing group-specific rows take precedence over blank generic fields.
func metadataEditingRows(_ rows: [MetadataRow]) -> [MetadataRow] {
    let common: [(id: String, name: String, group: String)] = [
        ("Make", "Make", "Camera"), ("Model", "Model", "Camera"),
        ("LensMake", "LensMake", "Camera"), ("LensModel", "LensModel", "Camera"), ("LensInfo", "LensInfo", "Camera"),
        ("Software", "Software", "Camera"), ("FNumber", "FNumber", "Capture"), ("ExposureTime", "ExposureTime", "Capture"),
        ("ISO", "ISO", "Capture"), ("FocalLength", "FocalLength", "Capture"),
        ("DateTimeOriginal", "DateTimeOriginal", "Dates"), ("CreateDate", "CreateDate", "Dates"), ("ModifyDate", "ModifyDate", "Dates"),
        ("Artist", "Artist", "Descriptive"), ("Copyright", "Copyright", "Descriptive"),
        ("Title", "Title", "Descriptive"), ("Description", "Description", "Descriptive"), ("Keywords", "Keywords", "Descriptive"),
        ("XMP-xmp:Rating", "Rating", "Descriptive"), ("XMP-xmp:Label", "Label", "Descriptive"),
        ("GPSLatitude", "GPSLatitude", "GPS"), ("GPSLongitude", "GPSLongitude", "GPS"), ("GPSAltitude", "GPSAltitude", "GPS")
    ]
    let names = Set(rows.filter { editableMetadataTag($0, rows: rows) != nil }.map { $0.name.lowercased() })
    let missing = common.filter { !names.contains($0.name.lowercased()) }.map { item in
        MetadataRow(id: item.id, name: item.name, group: item.group, original: "—", exported: "—")
    }
    return (rows + missing).sorted { $0.id < $1.id }
}
