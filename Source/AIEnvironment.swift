import AppKit
import Combine
import Foundation

struct AIProvider: Identifiable {
    let id: String
    let name: String
    let bundles: [String]
    let cli: String?
    let symbol: String
    let guide: String
    let link: String?
    let linkLabel: String

    static let catalog = [
        AIProvider(id: "codex", name: "Codex", bundles: ["com.openai.codex"], cli: "codex", symbol: "terminal", guide: "读取已登录 Codex 的实际额度窗口。", link: "https://chatgpt.com/codex/settings/usage", linkLabel: "账户用量"),
        AIProvider(id: "claude", name: "Claude", bundles: ["com.anthropic.claudefordesktop"], cli: "claude", symbol: "asterisk.circle", guide: "读取桌面端套餐与用量。", link: "https://claude.ai/settings/usage", linkLabel: "账户用量"),
        AIProvider(id: "agy", name: "Antigravity", bundles: ["com.google.antigravity"], cli: "agy", symbol: "triangle", guide: "在应用设置 → Models 查看模型额度。", link: "https://antigravity.google/docs/cli/commands/usage/", linkLabel: "查询说明"),
        AIProvider(id: "workbuddy", name: "WorkBuddy", bundles: ["com.tencent.workbuddy.mac"], cli: nil, symbol: "briefcase", guide: "读取本机账户菜单中的积分余额。", link: "https://wb.tencentbuddy.com/docs/workbuddy/Usage", linkLabel: "查看指南"),
        AIProvider(id: "deepseek", name: "DeepSeek Harness", bundles: ["ai.deepseek.dsh.desktop"], cli: "dsh", symbol: "point.3.connected.trianglepath.dotted", guide: "额度取决于实际模型供应商。仅 DeepSeek 官方 API 账户在开放平台查看余额。", link: "https://platform.deepseek.com/usage", linkLabel: "DeepSeek API 用量"),
        AIProvider(id: "cursor", name: "Cursor", bundles: ["com.todesktop.230313mzl4w4u92"], cli: "cursor-agent", symbol: "cursorarrow", guide: "请在自己的 Cursor 账户查看用量。", link: "https://cursor.com/dashboard", linkLabel: "账户用量"),
        AIProvider(id: "gemini", name: "Gemini CLI", bundles: [], cli: "gemini", symbol: "sparkle", guide: "在已登录的交互界面用 /stats model 查看。", link: "https://github.com/google-gemini/gemini-cli/blob/main/docs/reference/commands.md", linkLabel: "查询说明"),
        AIProvider(id: "copilot", name: "GitHub Copilot", bundles: [], cli: "copilot", symbol: "chevron.left.forwardslash.chevron.right", guide: "请从 IDE 的 Copilot 状态入口或 GitHub 账户查看。", link: "https://docs.github.com/en/copilot", linkLabel: "查看指南"),
        AIProvider(id: "opencode", name: "OpenCode", bundles: ["ai.opencode.desktop"], cli: "opencode", symbol: "chevron.left.forwardslash.chevron.right", guide: "请查看所选供应商的额度或账单。", link: nil, linkLabel: ""),
        AIProvider(id: "ollama", name: "Ollama", bundles: ["com.electron.ollama"], cli: "ollama", symbol: "cpu", guide: "本地模型没有订阅额度；云模型额度请查账户。", link: "https://ollama.com/settings", linkLabel: "账户设置")
    ]
}

struct DetectedAI: Identifiable {
    let provider: AIProvider
    let app: URL?
    let cli: URL?
    let running: Bool
    var id: String { provider.id }
    var presence: String {
        if running { return cli == nil ? "运行中" : "运行中 · CLI" }
        if app != nil { return cli == nil ? "已安装" : "已安装 · CLI" }
        return "CLI 已安装"
    }
}

struct ProviderQuota: Decodable {
    struct Row: Decodable {
        let label: String
        let remaining: String
        let resetEpoch: Double?
        let resetText: String?
    }
    let rows: [Row]
    let capturedAt: Double?
    let status: String?
}

final class AIEnvironment: ObservableObject {
    @Published private(set) var tools: [DetectedAI] = []
    @Published private(set) var checkedAt: Date?
    @Published private(set) var setup = [String:String]()
    @Published private var desktop = [String:DesktopReading]()
    @Published private(set) var tasks = [String:Bool]()
    var onBalance: ((String,String) -> Void)?
    private var lastLaunch = Date.distantPast
    @Published private(set) var needsAccess = true
    @Published private(set) var readerOnline = false
    private struct Heartbeat: Decodable {
        let pid: Int32
        let access: Bool
        let time: Double
        let tasks: [String:Bool]
    }
    private var testing: Bool {
        CommandLine.arguments.contains("--render-preview") || CommandLine.arguments.contains("--smoke-test")
    }
    private func checkReader() {
        guard !testing, active.contains(where:{$0.id != "codex"}) else {return}
        let url=home.appendingPathComponent("Applications/axbro 额度助手.app")
        let running=NSRunningApplication.runningApplications(withBundleIdentifier:"local.dean.axbro.QuotaReader")
            .first { $0.bundleURL?.standardizedFileURL.path == url.standardizedFileURL.path }
        if running == nil && Date().timeIntervalSince(lastLaunch)>20 && FileManager.default.fileExists(atPath:url.path) {
            lastLaunch=Date()
            let config=NSWorkspace.OpenConfiguration()
            config.activates=false
            NSWorkspace.shared.openApplication(at:url,configuration:config){_,_ in}
        }
        var heartbeat:Heartbeat?
        if let reader=running,let data=try? Data(contentsOf:DesktopReading.file("reader-state")),data.count<4096,
           let info=try? JSONDecoder().decode(Heartbeat.self,from:data),info.pid==reader.processIdentifier,
           (0..<12).contains(Date().timeIntervalSince1970-info.time) { heartbeat=info }
        if readerOnline != (heartbeat != nil) {readerOnline = heartbeat != nil}
        let access=heartbeat?.access == true
        if needsAccess == access {needsAccess = !access}
        UserDefaults.standard.set(access,forKey:"desktopQuotaAccess")
        let statuses=access ? (heartbeat?.tasks ?? [:]) : [:]
        if tasks != statuses {tasks=statuses}
    }
    private var nextCheck = [String:Date]()
    private var busy = Set<String>()
    private let queue = DispatchQueue(label: "axbro.desktop.usage", qos: .utility)
    private let home = FileManager.default.homeDirectoryForCurrentUser
    var active: [DetectedAI] { tools.filter(\.running) }
    private var lastRunning = Set<String>()
    private let cliQueue = DispatchQueue(label:"axbro.agy.usage",qos:.utility)
    private static func agyReading(_ app:NSRunningApplication, exe:URL) -> DesktopReading? {
        guard let adapter=Bundle.main.url(forResource:"ai_quota",withExtension:"py") else { return nil }
        let process=Process(), pipe=Pipe()
        process.executableURL=URL(fileURLWithPath:"/usr/bin/python3")
        process.arguments=["-B",adapter.path,"agy",exe.path]
        process.standardOutput=pipe
        process.standardError=FileHandle.nullDevice
        guard (try? process.run()) != nil else { return nil }
        let data=pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus==0, let quota=try? JSONDecoder().decode(ProviderQuota.self,from:data),
              !quota.rows.isEmpty else { return nil }
        let values=quota.rows.map { row -> [String] in
            let label=row.label.contains("Weekly") ? "每周" : row.label.contains("Hour") ? "5 小时" : row.label
            return [label,row.remaining]
        }
        return DesktopReading(pid:app.processIdentifier,started:Int(app.launchDate?.timeIntervalSince1970 ?? 0),
            timestamp:Date().timeIntervalSince1970,values:values,note:"Antigravity CLI")
    }
    private func automatic(_ tool: DetectedAI, force: Bool = false) {
        let id = tool.id
        guard ["workbuddy","agy","claude","deepseek"].contains(id), tool.running,
              let bundle = tool.provider.bundles.first,
              let app = NSRunningApplication.runningApplications(withBundleIdentifier:bundle).first else { return }
        if let previous = desktop[id], previous.pid != app.processIdentifier {
            desktop[id] = nil
            nextCheck[id] = nil
        }
        if testing { return }
        if let fresh = DesktopReading.cached(id,app:app), fresh.timestamp > (desktop[id]?.timestamp ?? 0) {
            desktop[id]=fresh
            if !needsAccess,Date().timeIntervalSince1970-fresh.timestamp<35,
               let pair=fresh.values.first,pair.count==2 { onBalance?(id,pair[1]) }
        }
        if id=="agy",let cached=DesktopReading.cached("agy-cli",app:app),cached.timestamp>(desktop[id]?.timestamp ?? 0) {desktop[id]=cached}
        let exe=home.appendingPathComponent("Library/Application Support/axbro/bin/agy")
        if id != "agy" || !FileManager.default.isExecutableFile(atPath:exe.path) {
            let state=needsAccess ? (readerOnline ? "待授权额度助手" : "额度助手连接中") : "等待客户端返回额度"
            if setup[id] != state {setup[id]=state}
            return
        }
        if !needsAccess,let sample=desktop[id],sample.note != "Antigravity CLI",Date().timeIntervalSince1970-sample.timestamp<60 {return}
        guard !busy.contains(id),force || Date() >= nextCheck[id,default:.distantPast] else {return}
        busy.insert(id)
        if desktop[id]==nil {setup[id]="正在同步…"}
        cliQueue.async { [weak self] in
            let value=Self.agyReading(app,exe:exe)
            DispatchQueue.main.async {
                guard let self=self else {return}
                self.busy.remove(id)
                guard !app.isTerminated else {return}
                if let value=value {
                    self.desktop[id]=value
                    try? value.save("agy-cli")
                }
                self.setup[id]=value?.note ?? "等待客户端返回额度"
                self.nextCheck[id]=Date().addingTimeInterval(value==nil ? 20 : 30)
            }
        }
    }

    func sample(_ id: String) -> ProviderQuota? {
        guard let value = desktop[id], Date().timeIntervalSince1970 - value.timestamp < 3600 else { return nil }
        let rows = value.values.compactMap { pair -> ProviderQuota.Row? in
            guard pair.count == 2 else { return nil }
            return .init(label:pair[0], remaining:pair[1], resetEpoch:nil, resetText:nil)
        }
        return ProviderQuota(rows: rows, capturedAt:value.timestamp, status:value.note)
    }

    func checkRunning() {
        let ids = Set(NSWorkspace.shared.runningApplications.filter { !$0.isTerminated }.compactMap(\.bundleIdentifier))
        if ids != lastRunning { scan() }
    }

    func refreshSamples(force: Bool = false) {
        checkReader()
        for tool in active { automatic(tool, force: force) }
    }

    func scan() {
        let workspace = NSWorkspace.shared
        let running = workspace.runningApplications.filter { !$0.isTerminated }
        lastRunning = Set(running.compactMap(\.bundleIdentifier))
        let locations = (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init) +
            ["/opt/homebrew/bin", "/usr/local/bin", home.appendingPathComponent(".local/bin").path,
             home.appendingPathComponent(".bun/bin").path, home.appendingPathComponent(".gemini/antigravity-cli/bin").path]
        tools = AIProvider.catalog.compactMap { provider in
            let active = running.first { app in provider.bundles.contains(app.bundleIdentifier ?? "") }
            let app = active?.bundleURL ?? provider.bundles.lazy.compactMap { workspace.urlForApplication(withBundleIdentifier: $0) }.first
            var candidates = provider.cli.map { cli in locations.filter { $0.hasPrefix("/") }.map { URL(fileURLWithPath: $0).appendingPathComponent(cli) } } ?? []
            if provider.id == "codex", let app = app {
                candidates += [app.appendingPathComponent("Contents/Resources/codex-cli/bin/codex"),
                               app.appendingPathComponent("Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex")]
            }
            let cli = candidates.first { FileManager.default.isExecutableFile(atPath: $0.path) &&
                (try? $0.resolvingSymlinksInPath().resourceValues(forKeys: [.isRegularFileKey]).isRegularFile) == true }
            guard active != nil || app != nil || cli != nil else { return nil }
            return DetectedAI(provider: provider, app: app, cli: cli, running: active != nil)
        }
        checkedAt = Date()
        let runningIDs = Set(active.map(\.id))
        tasks = tasks.filter { runningIDs.contains($0.key) }
        checkReader()
        desktop = desktop.filter { runningIDs.contains($0.key) }
        nextCheck = nextCheck.filter { runningIDs.contains($0.key) }
        for tool in active { automatic(tool) }
    }
}
