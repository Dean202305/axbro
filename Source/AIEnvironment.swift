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
        AIProvider(id: "claude", name: "Claude", bundles: ["com.anthropic.claudefordesktop"], cli: "claude", symbol: "asterisk.circle", guide: "订阅可在设置 → 用量查看。Claude Code 可接入状态栏数据。", link: "https://claude.ai/settings/usage", linkLabel: "账户用量"),
        AIProvider(id: "agy", name: "Antigravity", bundles: ["com.google.antigravity"], cli: "agy", symbol: "triangle", guide: "在应用设置 → Models 查看模型额度。", link: "https://antigravity.google/docs/cli/commands/usage/", linkLabel: "查询说明"),
        AIProvider(id: "workbuddy", name: "WorkBuddy", bundles: ["com.tencent.workbuddy.mac"], cli: nil, symbol: "briefcase", guide: "登录官网后，在个人中心 → 套餐与用量查看积分。", link: "https://wb.tencentbuddy.com/docs/workbuddy/Usage", linkLabel: "查看指南"),
        AIProvider(id: "deepseek", name: "DeepSeek Harness", bundles: ["ai.deepseek.dsh.desktop"], cli: "dsh", symbol: "point.3.connected.trianglepath.dotted", guide: "额度取决于实际模型供应商。仅 DeepSeek 官方 API 账户在开放平台查看余额。", link: "https://platform.deepseek.com/usage", linkLabel: "DeepSeek API 用量"),
        AIProvider(id: "roundtable", name: "圆桌会谈", bundles: ["local.fourfold.app"], cli: nil, symbol: "person.3", guide: "多供应商客户端，请到实际使用的供应商查看额度。", link: nil, linkLabel: ""),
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
    @Published private(set) var claudeQuota: ProviderQuota?
    @Published private(set) var agyQuota: ProviderQuota?

    private let home = FileManager.default.homeDirectoryForCurrentUser
    static var python: String? {
        ["/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/Library/Developer/CommandLineTools/usr/bin/python3",
         "/Applications/Xcode.app/Contents/Developer/usr/bin/python3"].first(where: FileManager.default.isExecutableFile(atPath:))
    }

    var active: [DetectedAI] { tools.filter(\.running) }
    private var lastRunning = Set<String>()
    @Published private(set) var setup = [String: String]()
    @Published private(set) var deepseekQuota: ProviderQuota?
    private var nextCheck = [String: Date]()
    private var busy = Set<String>()

    private func automatic(_ tool: DetectedAI, force: Bool = false) {
        let id = tool.id
        guard ["claude", "agy", "deepseek"].contains(id),
              !CommandLine.arguments.contains("--render-preview"),
              !CommandLine.arguments.contains("--smoke-test"),
              !busy.contains(id), force || Date() >= nextCheck[id, default: .distantPast] else { return }
        guard let python = Self.python, let script = Bundle.main.url(forResource: "ai_quota", withExtension: "py") else {
            setup[id] = "缺少 Python 或额度组件"
            return
        }
        busy.insert(id)
        if setup[id] == nil { setup[id] = "正在自动接入…" }
        DispatchQueue.global(qos: .utility).async { [weak self] in
            let process = Process()
            process.executableURL = URL(fileURLWithPath: python)
            process.arguments = ["-I", script.path, "auto", id]
            process.standardInput = FileHandle.nullDevice
            process.standardError = FileHandle.nullDevice
            let output = Pipe()
            process.standardOutput = output
            var quota: ProviderQuota?
            do {
                try process.run()
                let data = output.fileHandleForReading.readDataToEndOfFile()
                process.waitUntilExit()
                if process.terminationStatus == 0 { quota = try? JSONDecoder().decode(ProviderQuota.self, from: data) }
            } catch {}
            let result = quota ?? ProviderQuota(rows: [], capturedAt: nil, status: "自动接入失败，稍后重试")
            DispatchQueue.main.async {
                guard let self = self else { return }
                self.busy.remove(id)
                self.nextCheck[id] = Date().addingTimeInterval(id == "claude" ? 600 : 60)
                self.setup[id] = result.status ?? "已接入"
                if id == "agy" { self.agyQuota = result }
                if id == "deepseek" { self.deepseekQuota = result }
            }
        }
    }

    func sample(_ id: String) -> ProviderQuota? {
        switch id {
        case "claude": return claudeQuota
        case "agy": return agyQuota
        case "deepseek": return deepseekQuota
        default: return nil
        }
    }

    func checkRunning() {
        let ids = Set(NSWorkspace.shared.runningApplications.filter { !$0.isTerminated }.compactMap(\.bundleIdentifier))
        if ids != lastRunning { scan() }
    }

    func refreshSamples(force: Bool = false) {
        if active.contains(where: { $0.id == "claude" }) { reloadClaude() }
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
        for tool in tools where tool.running || nextCheck[tool.id] == nil { automatic(tool) }
        reloadClaude()
    }

    func reloadClaude() {
        let url = home.appendingPathComponent("Library/Application Support/axbro/claude-quota.json")
        guard let size = try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= 16_384,
              let data = try? Data(contentsOf: url) else { claudeQuota = nil; return }
        claudeQuota = try? JSONDecoder().decode(ProviderQuota.self, from: data)
    }
}
