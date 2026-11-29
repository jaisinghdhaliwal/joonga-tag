import Foundation
import CoreFoundation

enum InterchangeFormats {
    static func xmpOperations(_ tags: [String: Any]) -> [String] {
        tags.keys.sorted().flatMap { tag -> [String] in
            guard tag.range(of: #"\AXMP-[A-Za-z0-9-]+:[A-Za-z][A-Za-z0-9-]*\z"#, options: .regularExpression) != nil,
                  !tag.hasPrefix("XMP-x:"), !tag.hasPrefix("XMP-xmpNote:"), let value = tags[tag] else { return [] }
            let items = value as? [Any] ?? [value]
            let encoded = items.compactMap { serialize($0, nested: false) }
            guard encoded.count == items.count, !encoded.isEmpty else { return [] }
            return encoded.map { "-\(tag)=\($0)" }
        }
    }

    private static func serialize(_ value: Any, nested: Bool) -> String? {
        if let object = value as? [String: Any] {
            let fields = object.keys.sorted().compactMap { key -> String? in
                guard key.range(of: #"\A[A-Za-z][A-Za-z0-9_:#-]*\z"#, options: .regularExpression) != nil,
                      let item = object[key], let encoded = serialize(item, nested: true) else { return nil }
                return "\(key)=\(encoded)"
            }
            return fields.count == object.count ? "{" + fields.joined(separator: ",") + "}" : nil
        }
        if let list = value as? [Any] {
            let items = list.compactMap { serialize($0, nested: true) }
            return items.count == list.count ? "[" + items.joined(separator: ",") + "]" : nil
        }
        let text: String
        if let string = value as? String { text = string }
        else if let number = value as? NSNumber {
            text = CFGetTypeID(number) == CFBooleanGetTypeID() ? (number.boolValue ? "True" : "False") : number.stringValue
        } else { return nil }
        guard !text.isEmpty || nested, text.rangeOfCharacter(from: .newlines) == nil, !text.contains("\0") else { return nil }
        if !nested { return text }
        return text.enumerated().map { index, character in
            (("|,}]".contains(character) || (index == 0 && "{[ \t".contains(character))) ? "|" : "") + String(character)
        }.joined()
    }

    static func csvRows(_ input: String) throws -> [[String]] {
        enum State { case start, plain, quoted, closed }
        var rows = [[String]](), fields = [String](), cell = ""
        var state = State.start
        for character in input.drop(while: { $0 == "\u{feff}" }) {
            if state == .quoted {
                if character == "\"" { state = .closed } else { cell.append(character) }
            } else if state == .closed && character == "\"" {
                cell.append(character)
                state = .quoted
            } else if character == "," || character == "\n" || character == "\r\n" || character == "\r" {
                fields.append(cell)
                cell = ""
                state = .start
                if character != "," { rows.append(fields); fields = [] }
            } else if state == .start && character == "\"" {
                state = .quoted
            } else if character == "\"" || state == .closed {
                throw CocoaError(.fileReadCorruptFile)
            } else {
                cell.append(character)
                state = .plain
            }
        }
        guard state != .quoted else { throw CocoaError(.fileReadCorruptFile) }
        if state != .start || !fields.isEmpty { rows.append(fields + [cell]) }
        return rows
    }

    static func csvTag(_ tag: String) -> Bool {
        tag.range(of: #"\A(?:IFD[01]|ExifIFD|GPS|IPTC|QuickTime|Keys|ItemList|UserData|XMP-(?!x:|xmpNote:)[A-Za-z0-9-]+):[A-Za-z][A-Za-z0-9-]*\z"#,
                  options: .regularExpression) != nil
    }

    static func unprotectCSV(_ value: String) -> String {
        let remaining = value.dropFirst()
        if value.first == "'", remaining.hasPrefix("'") || remaining.trimmingCharacters(in: .whitespaces).first.map({ "=+-@".contains($0) }) == true {
            return String(remaining)
        }
        return value
    }
}
