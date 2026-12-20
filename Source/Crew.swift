import AppKit
import SwiftUI
import WebKit

struct LimitEditor: View {
    @ObservedObject var model: Telemetry
    let back: () -> Void
    @State private var fields = [String]()
    private var limits: Limits? {
        let v = fields.compactMap { Double($0.trimmingCharacters(in:.whitespaces)) }
        guard v.count == 3 else { return nil }
        let settings = Limits(points:v[0], yuan:v[1], dollars:v[2])
        return settings.valid ? settings : nil
    }
    var body: some View {
        VStack(alignment:.leading,spacing:13) {
            HStack {
                Button("返回",action:back)
                Spacer()
                Text("最低提醒额度").fontWeight(.semibold)
                Spacer()
                Button("保存") { if let v = limits { model.limits = v; back() } }.disabled(limits == nil)
            }
            ForEach(fields.indices,id:\.self) { i in
                HStack {
                    Text(["WorkBuddy 积分","DeepSeek 人民币 ¥","DeepSeek 美元 $"][i])
                    Spacer()
                    TextField("最低值",text:$fields[i]).multilineTextAlignment(.trailing).frame(width:88)
                }
            }
            Text("余额达到提醒值的 10 倍时满体力。降到提醒值时体力为 10%，低于一半时角色求救。每次降至提醒值只提醒一次。")
                .fixedSize(horizontal:false,vertical:true)
            if limits == nil { Text("请输入 0.01 至 10 亿之间的数字").foregroundColor(.orange) }
            Toggle("声音提醒",isOn:$model.soundEnabled).toggleStyle(.switch)
        }.padding(12).frame(width:270).font(.system(size:11))
         .onAppear { fields = [model.limits.points,model.limits.yuan,model.limits.dollars].map { String($0) } }
    }
}

struct CrewMember: Encodable {
    let id: String
    let name: String
    let amount: String
    let caption: String
    let percent: Double?
    let energy: Double?
    let working: Bool?
    let stale: Bool
    let detail: String
}

extension Telemetry {
    var crew: [CrewMember] {
        var result = [CrewMember]()
        if codexRunning {
            let usage = snapshot.usage
            let w = usage?.mainWindow
            let fresh = snapshot.usageState == "live"
            let other = usage?.otherWindow.map { " · \($0.label) \($0.percent)" } ?? ""
            result.append(CrewMember(id:"codex", name:"Codex", amount:w?.percent ?? "—",
                caption:(w?.label.replacingOccurrences(of:"用量",with:"") ?? "额度待同步")+other,
                percent:w?.remaining, energy:fresh ? w?.remaining : nil, working:snapshot.tasks.count.map { $0>0 },
                stale:!fresh, detail:snapshot.tasks.title+" · "+(usage?.planTitle ?? "连接中")))
        }
        for tool in aiEnvironment.active where tool.id != "codex" {
            let id = tool.id
            let sample = aiEnvironment.sample(id)
            let row = sample?.rows.first
            let stamp = sample?.capturedAt
            let cli = sample?.status == "Antigravity CLI"
            let stale = (aiEnvironment.needsAccess && !cli) || stamp == nil || now.timeIntervalSince1970 - (stamp ?? 0) > (id == "deepseek" ? 45 : id == "claude" ? 165 : 90)
            let e = row.flatMap { limits.energy(id:id,value:$0.remaining) }
            let free = sample?.status?.hasPrefix("Free") == true
            let amount = row?.remaining ?? (free ? "Free" : "—")
            let caption = row.map { r in id == "workbuddy" ? "积分余额" : id == "deepseek" ? "账户余额" : (cli ? "CLI · " : "")+r.label+"剩余" } ?? (free ? "未提供比例" : aiEnvironment.setup[id] ?? "暂无额度")
            let time = stamp.map { Date(timeIntervalSince1970:$0).formatted(.dateTime.hour().minute()) }
            let details = sample?.rows.map { $0.label+" "+$0.remaining }.joined(separator:" · ") ?? ""
            result.append(CrewMember(id:id,name:tool.provider.name,amount:amount,caption:caption,
                percent:amount.hasSuffix("%") ? e : nil,energy:stale ? nil : e,
                working:aiEnvironment.needsAccess ? nil : aiEnvironment.tasks[id],stale:stale,
                detail:[details,time.map { "采样 "+$0 } ?? "",stale ? "等待新数据" : ""].filter { !$0.isEmpty }.joined(separator:" · ")))
        }
        return result
    }
    var crewWidth: CGFloat {
        let count = aiEnvironment.active.filter { $0.id != "codex" }.count + (codexRunning ? 1 : 0)
        return min(max(300,CGFloat(count)*123+20), (NSScreen.main?.visibleFrame.width ?? 1024)-20)
    }
}

struct CrewStrip: NSViewRepresentable {
    let members: [CrewMember]
    let visible: Bool
    @Environment(\.accessibilityReduceMotion) var reduced
    final class CardView: WKWebView {
        override var mouseDownCanMoveWindow: Bool { false }
    }
    final class Bridge: NSObject, WKNavigationDelegate, WKScriptMessageHandler {
        static let key = "axbroCrewOrder"
        static let ids = ["codex","claude","agy","workbuddy","deepseek"]
        func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
            guard message.frameInfo.isMainFrame, message.name == "saveOrder",
                  let order = message.body as? [String], order.count == Self.ids.count,
                  Set(order) == Set(Self.ids) else { return }
            UserDefaults.standard.set(order, forKey: Self.key)
        }

        var ready = false
        var script = ""
        func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
            ready = true
            if !script.isEmpty { webView.evaluateJavaScript(script) }
        }
    }
    func makeCoordinator() -> Bridge { Bridge() }
    func makeNSView(context: Context) -> WKWebView {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        let controller = config.userContentController
        controller.add(context.coordinator, name: "saveOrder")
        let order = UserDefaults.standard.stringArray(forKey: Bridge.key) ?? Bridge.ids
        if let data = try? JSONEncoder().encode(order), let json = String(data:data, encoding:.utf8) {
            controller.addUserScript(WKUserScript(source: "window.initialCrewOrder = \(json);",
                injectionTime: .atDocumentStart, forMainFrameOnly: true))
        }
        let view = CardView(frame:.zero,configuration:config)
        view.setValue(false,forKey:"drawsBackground")
        view.navigationDelegate = context.coordinator
        if let url = Bundle.main.url(forResource:"Crew",withExtension:"html"), let html = try? String(contentsOf:url) {
            view.loadHTMLString(html,baseURL:nil)
        }
        return view
    }
    func updateNSView(_ view: WKWebView,context:Context) {
        guard let data = try? JSONEncoder().encode(members), let json = String(data:data,encoding:.utf8) else { return }
        let script = "window.updateCrew(\(json),\(visible),\(reduced));void 0"
        let bridge = context.coordinator
        guard script != bridge.script else { return }
        bridge.script = script
        if bridge.ready { view.evaluateJavaScript(script) }
    }
}
