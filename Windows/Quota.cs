using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

record Card(string id,string name,string amount,string caption,double? percent=null,
    double? energy=null,bool? working=null,bool stale=false,string detail="",long? resetAt=null);

static class Quota
{
    public static readonly Dictionary<string,string> Names = new() {
        ["codex"]="Codex",["claude"]="Claude",["agy"]="Antigravity",
        ["workbuddy"]="WorkBuddy",["deepseek"]="DeepSeek Harness"
    };
    public static Card Missing(string id,string text="等待后台同步") =>
        new(id,Names[id],"—",text,stale:true);

    public static bool IsCodex(Process p){
        if(p.ProcessName.Equals("Codex",StringComparison.OrdinalIgnoreCase))return true;
        if(!p.ProcessName.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase))return false;
        var path=p.MainModule?.FileName;
        return path!=null&&path.Contains(@"\WindowsApps\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)
            &&path.EndsWith(@"\app\ChatGPT.exe",StringComparison.OrdinalIgnoreCase);
    }
    public static string? Identify(string process) => process.ToLowerInvariant() switch {
        "codex"=>"codex","claude"=>"claude","antigravity"=>"agy",
        "workbuddy"=>"workbuddy","deepseek harness" or "deepseekharness" or "dsh"=>"deepseek", _=>null
    };

    static string Duration(int? minutes) => minutes switch {
        10080=>"每周",1440=>"每天",null=>"额度",
        int m when m%60==0=>$"{m/60} 小时", _=>$"{minutes} 分钟"
    };
    public static Card ParseCodex(JsonNode result)
    {
        var map=result["rateLimitsByLimitId"] as JsonObject;
        var b=map?.Count>0 ? map["codex"] : result["rateLimits"];
        long? deadline=null;
        var rows=new List<(string label,double value,string reset)>();
        foreach(var key in new[]{"primary","secondary"}) {
            var w=b?[key];
            if(w?["usedPercent"]?.GetValue<double>() is not double used || used<0 || used>100) continue;
            var reset=w["resetsAt"]?.GetValue<long>();
            if(reset<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()) continue;
            if(rows.Count==0)deadline=reset;
            rows.Add((Duration(w["windowDurationMins"]?.GetValue<int>()),100-used,
                reset is long t ? " · "+DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("MM/dd HH:mm")+" 重置":""));
        }
        if(rows.Count==0) return Missing("codex","暂无额度窗口");
        var first=rows[0];
        string info=string.Join("  |  ",rows.Select(r=>$"{r.label} {r.value:0.#}%{r.reset}"));
        if(result["rateLimitResetCredits"]?["availableCount"] is JsonNode credits) info+=" · 可重置 "+credits+" 次";
        return new("codex","Codex",$"{first.value:0.#}%",first.label+"剩余",first.value,first.value,
            detail:(b?["planType"]?.ToString()??"")+" "+info,resetAt:deadline);
    }

    static string? Locate(string? desktop)
    {
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dirs=new List<string>{Path.Combine(local,"Programs","Codex","resources")};
        if(desktop!=null) dirs.Insert(0,Path.Combine(Path.GetDirectoryName(desktop)!,"resources"));
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH")??"").Split(';')
            .Select(x=>x.Trim('"')).Where(Path.IsPathFullyQualified));
        foreach(string dir in dirs)
            foreach(string suffix in new[]{"codex.exe",
                @"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\codex\codex.exe",
                @"node_modules\@openai\codex\vendor\x86_64-pc-windows-msvc\codex\codex.exe"}) {
                var path=Path.Combine(dir,suffix);
                if(File.Exists(path)&&!string.Equals(desktop,path,StringComparison.OrdinalIgnoreCase)) return path;
            }
        return null;
    }

    public static async Task<Card> Codex(string? desktop)
    {
        var cli=Locate(desktop);
        if(cli==null) return Missing("codex","未找到 Codex CLI");
        using var timeout=new CancellationTokenSource(8000);
        using var p=new Process {StartInfo=new(cli,"app-server --listen stdio://"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8}};
        p.Start();
        try {
            p.ErrorDataReceived+=(_,_)=>{};
            p.BeginErrorReadLine();
            async Task<JsonNode> Call(int id,string request) {
                await p.StandardInput.WriteLineAsync(request);
                while(await p.StandardOutput.ReadLineAsync(timeout.Token) is string line) {
                    var msg=JsonNode.Parse(line);
                    if(msg?["id"]?.ToString()==id.ToString()) return msg["result"]??throw new InvalidDataException();
                }
                throw new EndOfStreamException();
            }
            await Call(1,"""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"axbro","title":"axbro","version":"1.31.0"},"capabilities":{"experimentalApi":true}}}""");
            await p.StandardInput.WriteLineAsync("""{"method":"initialized","params":{}}""");
            return ParseCodex(await Call(2,"""{"id":2,"method":"account/rateLimits/read","params":{}}"""));
        } finally { if(!p.HasExited) p.Kill(true); }
    }

    public static Card ParseUI(string id,string[] items)
    {
        const string num=@"(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?";
        for(int i=0;i<items.Length;i++) {
            string line=string.Join(" ",items.Skip(i).Take(3));
            string pattern=id switch {
                "workbuddy"=>@"^积分余额\s*[:：]?\s*(?<amount>"+num+@")\s*(?:刷新|$)",
                "deepseek"=>@"^(?:充值余额|余额|Balance|Top-up balance)\s*[:：]?\s*(?<amount>[¥￥$]\s*"+num+@")(?=\s|$)",
                _=>@"^(?<label>当前会话|本次会话|Current session|Weekly Limit Remaining|每周剩余额度|5[- ]Hour Limit Remaining|5 小时剩余额度|每周限额|Weekly limits?)\s*[:：]?\s*(?<prefix>已使用|已用|剩余)?\s*(?<amount>\d{1,3}(?:\.\d+)?)\s*%\s*(?<suffix>used|remaining|已用|剩余)?"
            };
            var match=Regex.Match(line,pattern,RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));
            if(!match.Success) continue;
            string amount=match.Groups["amount"].Value.Replace(" ","");
            if(id=="workbuddy"||id=="deepseek")
                return new(id,Names[id],amount,id=="workbuddy"?"积分余额":"账户余额");
            var label=match.Groups["label"].Value;
            var direction=(match.Groups["prefix"].Value+match.Groups["suffix"].Value+label).ToLowerInvariant();
            double value=double.Parse(amount,CultureInfo.InvariantCulture);
            if(value>100) continue;
            if(direction.Contains("已用")||direction.Contains("已使用")||direction.Contains("used")) value=100-value;
            else if(!direction.Contains("剩余")&&!direction.Contains("remaining")) continue;
            return new(id,Names[id],$"{value:0.#}%",label,value,value);
        }
        return Missing(id);
    }

    public static Card ReadUI(string id,IntPtr handle)
    {
        var root=AutomationElement.FromHandle(handle);
        var nodes=root.FindAll(TreeScope.Descendants,new AndCondition(
            new PropertyCondition(AutomationElement.IsPasswordProperty,false),
            new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.MenuItem))));
        var labels=nodes.Cast<AutomationElement>().Take(1800).Select(n=>n.Current.Name.Trim())
            .Where(s=>s.Length is >0 and <100).ToArray();
        var buttons=nodes.Cast<AutomationElement>().Take(1800)
            .Where(n=>n.Current.ControlType==ControlType.Button)
            .Select(n=>n.Current.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool? working=buttons.Overlaps(new[]{"停止生成","停止响应","停止回复","停止任务","停止运行","停止输出",
            "Stop generating","Stop response","Stop generation","Stop streaming","Stop agent","Cancel generation"}) ? true :
            buttons.Overlaps(new[]{"发送","发送消息","Send","Send message","Send prompt","Submit prompt"}) ? false : null;
        if(id=="claude"&&labels.Any(s=>s is "Free plan" or "Free 套餐")&&labels.Any(s=>s is "Billing" or "账单" or "Usage" or "用量"))
            return new(id,Names[id],"Free","未提供比例",working:working);
        if(buttons.Overlaps(new[]{"登录","立即登录","Sign in","Log in","Continue with Google","使用 Google 登录"})&&
            !buttons.Overlaps(new[]{"账号菜单","Account menu","已连接","Connected","Send","发送消息"}))
            return Missing(id,"等待登录");
        if(id=="deepseek"&&buttons.Overlaps(new[]{"账号与余额","Account & balance","Account and balance"})){
            var balance=labels.SkipWhile(s=>s!="充值余额"&&s!="Top-up balance").Take(2).ToArray();
            if(balance.Length==2)return ParseUI(id,balance) with {working=working};
        }
        if(id=="deepseek"&&!buttons.Overlaps(new[]{"Connected","已连接","Account balance","账户余额","账号菜单","Account menu"}))
            return Missing(id,"等待连接") with {working=working};
        return (id=="codex"?Missing(id):ParseUI(id,labels)) with { working=working };
    }
}
