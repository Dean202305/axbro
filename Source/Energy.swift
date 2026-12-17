import Foundation

struct Limits: Codable, Equatable {
    var points = 100.0
    var yuan = 5.0
    var dollars = 1.0
    var valid: Bool { [points,yuan,dollars].allSatisfy { $0.isFinite && $0 >= 0.01 && $0 <= 1e9 } }

    func energy(id: String, value: String) -> Double? {
        guard valid else { return nil }
        let unit: Double
        var raw = value.replacingOccurrences(of:",",with:"")
        if raw.hasSuffix("%") {
            guard let p = Double(raw.dropLast()), (0...100).contains(p) else { return nil }
            return p
        }
        if id == "workbuddy" { unit = points }
        else if id == "deepseek", let currency = raw.first, "¥￥$".contains(currency) {
            raw.removeFirst()
            unit = currency == "$" ? dollars : yuan
        } else { return nil }
        guard let amount = Double(raw), amount.isFinite, amount >= 0 else { return nil }
        return min(100, amount / unit * 10)
    }
}

struct BalanceAlarm {
    private var warned = Set<String>()
    mutating func observe(_ id: String, energy: Double?) -> Bool {
        guard let e = energy else { return false }
        if e > 10 { warned.remove(id); return false }
        return warned.insert(id).inserted
    }
}
