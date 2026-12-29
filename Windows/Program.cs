using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;

sealed partial class Dashboard : Form
{
    internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"axbro");
    static string Asset(string file)=>Path.Combine(AppContext.BaseDirectory,file);
    readonly WebView2 view=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(23,32,46)};
    readonly NotifyIcon tray=new();
    readonly Timer timer=new(){Interval=5000};
    readonly Label status=new(){Dock=DockStyle.Bottom,Height=34,TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true};
    readonly Dictionary<string,Task<Card>> pending=new();
    readonly Dictionary<string,IntPtr> handles=new();
    readonly Dictionary<string,(Card card,DateTime at)> cache=new();
    readonly Dictionary<string,DateTime> next=new();
    readonly bool test;
    readonly bool live=Environment.GetCommandLineArgs().Contains("--verify-live");
    void Record(string id,Card sample){
        if(!live)return;
        try {File.AppendAllText(Path.Combine(Folder,"verify","samples.tsv"),
            $"{DateTime.UtcNow:O}\t{id}\t{sample.amount}\t{sample.stale}\t{sample.caption}\n");}catch(IOException){}
    }
    bool refreshing,exit,ready;
    string orderPath=>Path.Combine(Folder,"order.json");
    Card[] members=Array.Empty<Card>();

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
    void SetIcon(Card? card)
    {
        using var image=new Bitmap(64,64);
        using(var g=Graphics.FromImage(image)) {
            g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if(card?.percent is double p) {
                g.FillEllipse(Brushes.MidnightBlue,0,0,64,64);
                using var pen=new Pen(Color.FromArgb((int)(255-2*p),(int)(70+1.6*p),100),7);
                g.DrawArc(pen,4,4,55,55,-90,(float)Math.Max(5,p*3.6));
                using var font=new Font("Segoe UI",p>=100?22:29,FontStyle.Bold,GraphicsUnit.Pixel);
                using var align=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
                g.DrawString(p.ToString("0"),font,Brushes.White,new RectangleF(0,0,64,64),align);
            } else {
                using var logo=Image.FromFile(Asset("AxbroLogo.png"));
                g.DrawImage(logo,0,0,64,64);
            }
        }
        var h=image.GetHicon();
        var previous=tray.Icon;
        try { tray.Icon=(Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
        previous?.Dispose();
        tray.Text=card==null?"axbro":$"axbro · {card.name} {card.amount}";
    }

    public Dashboard(bool testing)
    {
        test=testing;
        seen=!testing&&Environment.GetCommandLineArgs().Contains("--linked");
        opt=test?new():Options.Load();
        if(live){opt.Sounds=false;opt.Follow=false;}
        alerts=new Alerts(opt,reset=>{Save();Options.Play(reset?opt.Reset:opt.Low,reset);});
        Text="axbro";
        BackColor=Color.FromArgb(23,32,46);
        ForeColor=Color.White;
        StartPosition=FormStartPosition.Manual;
        FormBorderStyle=FormBorderStyle.FixedToolWindow;
        ShowInTaskbar=false;
        ClientSize=new Size(600,244);
        var area=Screen.PrimaryScreen!.WorkingArea;
        Location=new Point(area.Right-Width-14,area.Bottom-Height-14);
        Controls.Add(view);
        Controls.Add(status);
        Controls.Add(header);
        var menu=new ContextMenuStrip();
        menu.Items.Add("打开看板",null,(_,_)=>Reveal());
        var pin=new ToolStripMenuItem("固定在桌面"){CheckOnClick=true};
        pin.CheckedChanged+=(_,_)=>TopMost=pin.Checked;
        menu.Items.Add(pin);
        menu.Items.Add("刷新",null,async (_,_)=>{next.Clear();await RefreshData();});
        if(!live)Setup(menu,pin);
        menu.Items.Add("退出",null,(_,_)=>{exit=true;Close();});
        tray.ContextMenuStrip=menu;
        tray.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left) Reveal();};
        tray.MouseMove+=(_,_)=>{if(!Visible) Reveal();};
        FormClosing+=(_,e)=>{if(!exit&&!test&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}};
        FormClosed+=(_,_)=>{timer.Dispose();tray.Visible=false;tray.Icon?.Dispose();tray.Dispose();menu.Dispose();};
        VisibleChanged+=async (_,_)=>{if(ready&&!exit) await Render();};
        timer.Tick+=async (_,_)=>await RefreshData();
        Shown+=async (_,_)=>{
            try {
                Directory.CreateDirectory(Folder);
                SetIcon(null);
                tray.Visible=!test&&!live;
                var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Folder,"WebView2"));
                await view.EnsureCoreWebView2Async(env);
                var core=view.CoreWebView2;
                core.Settings.AreDevToolsEnabled=false;
                core.Settings.AreDefaultContextMenusEnabled=false;
                core.NewWindowRequested+=(_,e)=>e.Handled=true;
                string uri=new Uri(Asset("Crew.html")).AbsoluteUri;
                core.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=uri;
                string[] order=Array.Empty<string>();
                if(!test&&File.Exists(orderPath)) {
                    try { order=JsonSerializer.Deserialize<string[]>(File.ReadAllText(orderPath))??order; }
                    catch(JsonException){}
                }
                core.WebMessageReceived+=(_,e)=>{
                    if(test||live||e.Source!=uri) return;
                    try {
                        var ids=JsonSerializer.Deserialize<string[]>(e.WebMessageAsJson);
                        if(ids?.Length==5&&ids.Distinct().Count()==5&&ids.All(Quota.Names.ContainsKey))
                            File.WriteAllText(orderPath,JsonSerializer.Serialize(ids));
                    } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
                };
                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "window.initialCrewOrder="+JsonSerializer.Serialize(order)+";window.webkit={messageHandlers:{saveOrder:{postMessage:x=>window.chrome.webview.postMessage(x)}}};");
                var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                core.NavigationCompleted+=(_,e)=>loaded.TrySetResult(e.IsSuccess);
                core.Navigate(uri);
                if(!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(20))) throw new IOException("Crew.html");
                ready=true;
                if(test) { await Smoke(); Close(); return; }
                if(live)Hide();
                await RefreshData();
                timer.Start();
            } catch(Exception e) {
                Environment.ExitCode=1;
                if(test) File.WriteAllText("test-result.txt",e.ToString());
                else MessageBox.Show("看板启动失败，请确认已安装 Microsoft Edge WebView2 且文件已完整解压。\n"+e.Message,"axbro");
                exit=true; Close();
            }
        };
    }

    void Reveal(){Show();Activate();}
    async Task Render()
    {
        string script="window.updateCrew("+JsonSerializer.Serialize(members)+","+(Visible?"true":"false")+","+
            (SystemInformation.IsMenuAnimationEnabled?"false":"true")+")";
        await view.ExecuteScriptAsync(script);
    }

    async Task<Card> Read(string id,IntPtr handle,string? path,bool navigate)
    {
        try {
            if(id!="codex"){
                Card ui;
                try {ui=Background.Probe(id,handle,navigate);}
                catch {ui=Quota.Missing(id,"后台读取受限");}
                if(ui.stale&&navigate&&id=="agy"){
                    var cli=await Background.Agy();
                    if(cli!=null)return cli with {working=ui.working};
                }
                return ui;
            }
            var card=await Quota.Codex(path);
            try { return card with { working=Quota.ReadUI(id,handle).working }; }
            catch { return card; }
        }
        catch { return Quota.Missing(id,id=="codex"?"检查登录或连接":"暂时无法读取"); }
    }
    internal static Card Cached(Card value,DateTime at,DateTime now,bool? working){
        var age=(now-at).TotalSeconds;
        bool stale=age<0||age>(value.id switch {"claude"=>150,"codex"=>20,"deepseek"=>35,_=>60})
            ||value.resetAt<=new DateTimeOffset(now).ToUnixTimeSeconds();
        if(age>300)return Quota.Missing(value.id);
        return value with {stale=stale,working=working,detail=value.detail+" · "+at.ToLocalTime().ToString("HH:mm:ss")+" 采样"};
    }
    async Task RefreshData()
    {
        if(refreshing||!ready||exit) return;
        refreshing=true;
        try {
            var active=new Dictionary<string,(IntPtr handle,string? path)>();
            foreach(var process in Process.GetProcesses()) using(process) {
                try {
                    var id=Quota.IsCodex(process)?"codex":Quota.Identify(process.ProcessName);
                    if(id==null||active.ContainsKey(id)) continue;
                    var handle=process.MainWindowHandle;
                    if(handle==IntPtr.Zero) continue;
                    active[id]=(handle,id=="codex"?process.MainModule?.FileName:null);
                } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}
            }
            if(active.ContainsKey("codex")){seen=true;misses=0;}else misses++;
            if(Follow.ShouldClose(opt.Follow,seen,misses)){exit=true;Close();return;}
            foreach(var id in handles.Keys.ToArray()){
                if(active.TryGetValue(id,out var pair)&&handles[id]==pair.handle)continue;
                handles.Remove(id);pending.Remove(id);next.Remove(id);cache.Remove(id);
            }
            foreach(var (id,(handle,path)) in active){
                handles[id]=handle;
                if(pending.ContainsKey(id))continue;
                bool navigate=!next.TryGetValue(id,out var due)||DateTime.UtcNow>=due;
                if(navigate)next[id]=DateTime.UtcNow.AddSeconds(id switch {"claude"=>120,"deepseek"=>15,_=>30});
                pending[id]=Task.Run(()=>Read(id,handle,path,navigate));
            }
            await Task.WhenAny(Task.WhenAll(pending.Values),Task.Delay(1800));
            if(exit||IsDisposed)return;
            Card Collect(string id){
                Card result=Quota.Missing(id,"正在读取");
                if(pending[id].IsCompleted){
                    result=pending[id].Result;
                    Record(id,result);
                    pending.Remove(id);
                    if(result.caption is "等待连接" or "等待登录"){cache.Remove(id);return result;}
                    if(!result.stale){
                        cache[id]=(result,DateTime.UtcNow);
                        return result;
                    }
                }
                if(!cache.TryGetValue(id,out var old))return result;
                var cached=Cached(old.card,old.at,DateTime.UtcNow,result.working);
                if(cached.amount=="—"){cache.Remove(id);return result;}
                return cached;
            }
            members=active.Keys.Select(Collect).ToArray();
            members=members.Select(m=>alerts.Sample(m,DateTimeOffset.UtcNow.ToUnixTimeSeconds())).ToArray();
            if(live)foreach(var card in members)Record("view-"+card.id,card);
            var codex=members.FirstOrDefault(m=>m.id=="codex");
            SetIcon(codex??members.FirstOrDefault());
            status.Text=members.Length==0?"打开 Codex、Claude、Antigravity、WorkBuddy 或 DeepSeek Harness":
                !string.IsNullOrWhiteSpace(codex?.detail)?codex.detail:$"上次检查 {DateTime.Now:HH:mm:ss}   ·   右键托盘可固定或退出";
            await Render();
        } catch(Exception) { if(!exit) status.Text="刷新失败，稍后自动重试"; }
        finally {refreshing=false;}
    }

    async Task Smoke()
    {
        static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
        var c=Quota.ParseCodex(JsonNode.Parse("""{"rateLimitsByLimitId":{"codex":{"primary":{"usedPercent":27,"windowDurationMins":300},"secondary":{"usedPercent":10,"windowDurationMins":10080}}},"rateLimitResetCredits":{"availableCount":2}}""")!);
        Check(c.percent==73&&c.detail.Contains("90%")&&c.detail.Contains("2 次"),"codex");
        Check(Quota.ParseCodex(JsonNode.Parse("""{"rateLimits":{"primary":{"usedPercent":11,"resetsAt":1}}}""")!).stale,"expired");
        members=new[]{c,Quota.ParseUI("claude",new[]{"Current session","12% used"}),
            Quota.ParseUI("agy",new[]{"Weekly Limit Remaining","54%"}),
            Quota.ParseUI("workbuddy",new[]{"积分余额","1,200","刷新"}),
            Quota.ParseUI("deepseek",new[]{"余额","¥23.45"})};
        Check(members.Select(x=>x.amount).SequenceEqual(new[]{"73%","88%","54%","1,200","¥23.45"}),"providers");
        Check(Quota.ParseUI("workbuddy",new[]{"签到 100 积分"}).stale,"unrelated");
        SetIcon(c);
        await Render();
        Check(await view.ExecuteScriptAsync("document.querySelectorAll('.tile').length")=="5","render");
        members=new[]{c};
        await Render();
        Check(await view.ExecuteScriptAsync("document.querySelectorAll('.tile').length")=="1","remove");
        await ServiceTests.Run();
        File.WriteAllText("test-result.txt","PASS weather, alerts, lifecycle, UI Automation fixtures, quota fixtures, tray icon and WebView2 rendering 5 -> 1");
    }
    [STAThread] static void Main(string[] args)
    {
        if(args.Contains("--watch")){
            using var watcher=new System.Threading.Mutex(true,"axbro.watch",out var own);
            if(own)Follow.Watch().GetAwaiter().GetResult();
            return;
        }
        bool test=args.Contains("--test");
        using var mutex=new System.Threading.Mutex(true,test?"axbro.test":args.Contains("--verify-live")?"axbro.verify":"axbro.windows",out var first);
        if(!first){Environment.ExitCode=test?1:0;return;}
        ApplicationConfiguration.Initialize();
        Application.Run(new Dashboard(test));
    }
}
