import AppKit
import ApplicationServices

// Only summary rows from a running desktop session are cached, never the accessibility tree.
struct DesktopReading: Codable {
    let pid: pid_t
    let started: Int
    let timestamp: Double
    let values: [[String]]
    let note: String?

    static func file(_ id: String) -> URL {
        FileManager.default.homeDirectoryForCurrentUser
            .appendingPathComponent("Library/Application Support/axbro/desktop-\(id).json")
    }
    func save(_ id: String) throws {
        let path = Self.file(id)
        try FileManager.default.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        try JSONEncoder().encode(self).write(to: path, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: path.path)
    }
    static func cached(_ id: String, app: NSRunningApplication) -> DesktopReading? {
        guard let data = try? Data(contentsOf: file(id)), data.count < 8192,
              let value = try? JSONDecoder().decode(Self.self, from: data),
              value.pid == app.processIdentifier, value.started == Int(app.launchDate?.timeIntervalSince1970 ?? 0),
              (0..<3600).contains(Date().timeIntervalSince1970 - value.timestamp) else { return nil }
        return value
    }
}

final class DesktopQuota {
    typealias Element = AXUIElement
    let app: NSRunningApplication
    let root: Element
    init(_ app: NSRunningApplication) {
        self.app = app
        root = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(root, 0.5)
    }
    private func get(_ e: Element, _ key: String) -> AnyObject? {
        var value: CFTypeRef?
        AXUIElementCopyAttributeValue(e, key as CFString, &value)
        return value
    }
    private func role(_ e: Element) -> String { get(e,"AXRole") as? String ?? "" }
    private func text(_ e: Element) -> String {
        for key in ["AXTitle","AXDescription","AXValue"] {
            if let s = get(e,key) as? String, !s.isEmpty { return s }
        }
        return ""
    }
    private func children(_ e: Element) -> [Element] { get(e,"AXChildren") as? [Element] ?? [] }
    private func nodes(_ start: Element, max: Int = 650) -> [Element] {
        var result = [Element]()
        func visit(_ e: Element, _ depth: Int) {
            guard depth < 45, result.count < max else { return }
            let r = role(e)
            guard !["AXTextField","AXTextArea","AXLink","AXTable","AXOutline"].contains(r) else { return }
            result.append(e)
            if !["AXStaticText","AXButton","AXImage","AXMenuItem","AXPopUpButton"].contains(r) {
                for c in children(e) { visit(c, depth+1) }
            }
        }
        visit(start,0)
        return result
    }
    private func window() -> [Element] {
        guard let first = (get(root,"AXWindows") as? [Element])?.first else { return [] }
        return nodes(first)
    }
    private func find(_ items: [Element], _ r: String, _ names: [String]) -> Element? {
        items.first { role($0) == r && names.contains(text($0)) }
    }
    @discardableResult private func press(_ e: Element) -> Bool {
        guard !app.isActive, !app.isTerminated else { return false }
        return AXUIElementPerformAction(e, "AXPress" as CFString) == .success
    }
    static func points(_ title: String) -> String? {
        let parts = title.split(whereSeparator: { $0.isWhitespace }).map(String.init)
        guard parts.count >= 3, parts[0] == "积分余额", parts[2] == "刷新",
              parts[1].range(of: #"^(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)(?:\.[0-9]+)?$"#, options: .regularExpression) != nil else { return nil }
        return parts[1]
    }
    private func reading(_ values: [[String]], _ note: String? = nil) -> DesktopReading {
        DesktopReading(pid: app.processIdentifier, started: Int(app.launchDate?.timeIntervalSince1970 ?? 0),
                       timestamp: Date().timeIntervalSince1970, values: values, note: note)
    }
    private func workBuddy(_ items: [Element]) -> DesktopReading? {
        func extract(_ list: [Element]) -> DesktopReading? {
            for menu in list where role(menu) == "AXMenu" {
                for b in children(menu) where role(b) == "AXButton" {
                    if let amount = Self.points(text(b)) { return reading([["积分",amount]]) }
                }
            }
            return nil
        }
        if let value = extract(items) { return value }
        guard let popup = items.first(where: { el in
            guard role(el) == "AXPopUpButton", let parent = get(el,"AXParent") else { return false }
            let kids = children(el)
            return kids.count == 2 && children(kids[0]).contains { role($0) == "AXImage" } &&
                children(kids[1]).contains { role($0) == "AXStaticText" } &&
                find(nodes(parent as! Element,max:40),"AXButton",["消息中心"]) != nil
        }), press(popup) else { return nil }
        for _ in 0..<4 {
            Thread.sleep(forTimeInterval:0.35)
            let list = window()
            if let sample = extract(list) { press(popup); return sample }
        }
        if get(popup,"AXExpanded") as? Bool == true { press(popup) }
        return nil
    }
    private func google(_ items: [Element]) -> DesktopReading? {
        var page = items
        let opened = find(items,"AXButton",["Settings","设置"])
        if let button = opened {
            guard press(button) else { return nil }
            for _ in 0..<6 {
                Thread.sleep(forTimeInterval:0.5)
                page = window()
                if find(page,"AXButton",["Models","模型"]) != nil { break }
            }
        }
        guard let models = find(page,"AXButton",["Models","模型"]),
              let close = find(page,"AXButton",["Close","关闭"]) else { return nil }
        defer { if opened != nil { press(close) } }
        if opened != nil { guard press(models) else { return nil } }
        for _ in 0..<3 {
            Thread.sleep(forTimeInterval:0.55)
            let list = window()
            guard find(list,"AXStaticText",["Models & Usage","模型和用量","模型与用量"]) != nil else { continue }
            var rows = [[String]]()
            var label = ""
            for item in list where role(item) == "AXStaticText" {
                let s = text(item)
                if ["Weekly Limit Remaining","每周剩余额度"].contains(s) { label = "每周"; continue }
                if ["5-Hour Limit Remaining","5 Hour Limit Remaining","5 小时剩余额度"].contains(s) { label = "5 小时"; continue }
                if !label.isEmpty, s.hasSuffix("%"), let n = Double(s.dropLast()), (0...100).contains(n) {
                    rows.append([label,s])
                }
                label = ""
            }
            if !rows.isEmpty { return reading(rows) }
        }
        return nil
    }
    private func claude(_ items: [Element]) -> DesktopReading? {
        var page = items
        let opened = find(items,"AXButton",["账单","Billing"]) == nil
        if opened {
            guard let bar = get(root,"AXMenuBar"), let menu = children(bar as! Element).dropFirst().first,
                  let settings = find(nodes(menu),"AXMenuItem",["设置…","Settings…"]), press(settings) else { return nil }
            for _ in 0..<6 {
                Thread.sleep(forTimeInterval:0.55)
                page = window()
                if find(page,"AXButton",["账单","Billing"]) != nil { break }
            }
        }
        guard let billing = find(page,"AXButton",["账单","Billing"]),
              let billingIndex = page.firstIndex(of:billing),
              find(page,"AXButton",["账户","Account"]) != nil,
              let close = page.dropFirst(billingIndex).prefix(32).first(where: { role($0) == "AXButton" && ["关闭","Close"].contains(text($0)) }) else { return nil }
        defer { if opened { press(close) } }
        if opened { guard press(billing) else { return nil }; Thread.sleep(forTimeInterval:0.7) }
        if find(window(),"AXHeading",["Free 套餐","Free plan"]) != nil {
            return reading([], "Free · 未提供剩余比例")
        }
        return nil
    }
    // Only inspect visible composer buttons. A running process alone is not a task.
    static func task(_ labels: Set<String>, id:String) -> Bool? {
        let stop: Set<String> = ["停止生成","停止响应","停止回复","停止任务","停止运行","中止生成","停止输出","Stop generating","Stop response","Stop generation","Stop streaming","Stop agent","Stop Agent","Cancel generation","Cancel response"]
        if !labels.isDisjoint(with:stop) { return true }
        let ready: Set<String> = ["发送","发送消息","Send","Send message","Send Message","Send prompt","Submit prompt"]
        if !labels.isDisjoint(with:ready) { return false }
        if id == "agy" && labels.contains("Start Voice mode") && labels.contains("Record voice memo") { return false }
        if id == "claude" && labels.contains("使用语音模式") && labels.contains("语音输入") { return false }
        return nil
    }
    func taskState(_ id: String) -> Bool? {
        guard AXIsProcessTrusted(), !app.isTerminated else { return nil }
        AXUIElementSetAttributeValue(root,"AXManualAccessibility" as CFString,kCFBooleanTrue)
        // Electron populates accessibility labels asynchronously.
        Thread.sleep(forTimeInterval:0.25)
        var labels = Set<String>()
        for item in window() where role(item) == "AXButton" {
            let title = text(item)
            let label = title.isEmpty ? (get(item,"AXHelp") as? String ?? "") : title
            if !label.isEmpty && label.count <= 32 { labels.insert(label) }
        }
        return Self.task(labels,id:id)
    }
    func read(_ id: String) -> DesktopReading? {
        guard AXIsProcessTrusted(), !app.isTerminated else { return nil }
        AXUIElementSetAttributeValue(root,"AXManualAccessibility" as CFString,kCFBooleanTrue)
        Thread.sleep(forTimeInterval:0.25)
        let items = window()
        switch id {
        case "deepseek":
            guard find(items,"AXButton",["已连接","Connected"]) != nil else { return nil }
            for b in items where role(b) == "AXButton" {
                let s = text(b)
                if s.range(of: #"^(余额|Balance) [¥￥$][0-9,]+(\.[0-9]+)?$"#,options:.regularExpression) != nil {
                    return reading([["余额",String(s.split(separator:" ").last ?? "")]])
                }
            }
            return nil
        case "workbuddy": return workBuddy(items)
        case "agy": return google(items)
        case "claude": return claude(items)
        default: return nil
        }
    }
}
