import AppKit
import ApplicationServices

// Fixed-purpose reader. No host-supplied selectors, scripts, URLs or commands.
@main final class QuotaReader {
    let targets = ["workbuddy":"com.tencent.workbuddy.mac","deepseek":"ai.deepseek.dsh.desktop",
                   "claude":"com.anthropic.claudefordesktop","agy":"com.google.antigravity"]
    var next = [String:Date]()
    var pending = Set<String>()
    var tasks = [String:Bool]()
    var pids = [String:pid_t]()
    var trusted = false
    var idleSince: Date?
    var lastPoll = Date.distantPast
    func tick() {
        let now = Date()
        let host = NSRunningApplication.runningApplications(withBundleIdentifier:"local.dean.CodexMini")
        if host.isEmpty {
            if idleSince == nil { idleSince = now }
            if now.timeIntervalSince(idleSince ?? now)>12 { NSApp.terminate(nil) }
            return
        }
        idleSince=nil
        let allowed = AXIsProcessTrusted()
        if !allowed && !UserDefaults.standard.bool(forKey:"didPrompt") {
            UserDefaults.standard.set(true,forKey:"didPrompt")
            _ = AXIsProcessTrustedWithOptions([kAXTrustedCheckOptionPrompt.takeUnretainedValue() as String:true] as CFDictionary)
        }
        if trusted != allowed { tasks.removeAll(); next.removeAll(); lastPoll = .distantPast }
        trusted = allowed
        let state:[String:Any] = ["pid":Int(getpid()),"time":now.timeIntervalSince1970,"access":allowed,"tasks":tasks]
        let file=DesktopReading.file("reader-state")
        do {
            try FileManager.default.createDirectory(at:file.deletingLastPathComponent(),withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
            try JSONSerialization.data(withJSONObject:state).write(to:file,options:.atomic)
            try FileManager.default.setAttributes([.posixPermissions:0o600],ofItemAtPath:file.path)
        } catch { return }
        guard allowed,now.timeIntervalSince(lastPoll)>=4.8 else {return}
        lastPoll=now
        for (id,bundle) in targets {
            guard let app=NSRunningApplication.runningApplications(withBundleIdentifier:bundle).first else {
                tasks[id]=nil;next[id]=nil;pids[id]=nil;continue
            }
            guard !pending.contains(id) else {continue}
            if pids[id] != app.processIdentifier {next[id]=nil;tasks[id]=nil;pids[id]=app.processIdentifier}
            let open=now>=next[id,default:.distantPast] && !app.isActive
            pending.insert(id)
            DispatchQueue.global(qos:.utility).async {
                let reader=DesktopQuota(app)
                let value=reader.read(id,open:open)
                if let value=value,!app.isTerminated,AXIsProcessTrusted(){try? value.save(id)}
                let task=reader.taskState(id)
                DispatchQueue.main.async {
                    self.pending.remove(id)
                    guard self.trusted,!app.isTerminated else{return}
                    self.tasks[id]=task
                    if open || value != nil {
                        self.next[id]=Date().addingTimeInterval(value==nil ? 20 : (id=="claude" ? 120 : 30))
                    }
                }
            }
        }
    }
    static func main() {
        NSApplication.shared.setActivationPolicy(.accessory)
        let reader=QuotaReader()
        Timer.scheduledTimer(withTimeInterval:1,repeats:true){ _ in reader.tick() }
        reader.tick()
        NSApp.run()
    }
}
