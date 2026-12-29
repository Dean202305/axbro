using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Globalization;
using System.Text.RegularExpressions;

static class Background
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    [StructLayout(LayoutKind.Sequential)] struct LastInput {public uint size,time;}
    static uint? InputTime(){
        var info=new LastInput{size=(uint)Marshal.SizeOf<LastInput>()};
        return GetLastInputInfo(ref info)?info.time:null;
    }
    static bool Safe(IntPtr handle,int pid){
        GetWindowThreadProcessId(GetForegroundWindow(),out var current);
        GetWindowThreadProcessId(handle,out var owner);
        return owner==pid&&current!=pid;
    }
    static AutomationElement? Find(AutomationElement root,string[] names){
        var labels=new OrCondition(names.SelectMany(n=>new Condition[]{
            new PropertyCondition(AutomationElement.NameProperty,n,PropertyConditionFlags.IgnoreCase),
            new PropertyCondition(AutomationElement.AutomationIdProperty,n,PropertyConditionFlags.IgnoreCase)}).ToArray());
        var types=new[]{ControlType.Button,ControlType.MenuItem,ControlType.TabItem,ControlType.Hyperlink,ControlType.ComboBox};
        var filter=new OrCondition(types.Select(t=>(Condition)new PropertyCondition(AutomationElement.ControlTypeProperty,t)).ToArray());
        return root.FindFirst(TreeScope.Descendants,new AndCondition(labels,filter,new PropertyCondition(AutomationElement.IsEnabledProperty,true)));
    }
    static bool Press(AutomationElement? item,Func<bool> safe){
        if(item==null||!safe())return false;
        if(item.TryGetCurrentPattern(InvokePattern.Pattern,out var invoke)&&safe()){
            ((InvokePattern)invoke).Invoke();return true;
        }
        if(item.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var select)&&safe()){
            ((SelectionItemPattern)select).Select();return true;
        }
        if(item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out var expand)&&safe()){
            var popup=(ExpandCollapsePattern)expand;
            if(popup.Current.ExpandCollapseState==ExpandCollapseState.Collapsed){popup.Expand();return true;}
        }
        return false;
    }

    // Navigate only from the background. Never send input, activate windows or dismiss an existing dialog.
    public static Card Probe(string id,IntPtr handle,bool navigate,bool fixture=false){
        var root=AutomationElement.FromHandle(handle);
        int pid=root.Current.ProcessId;
        IntPtr prior=IntPtr.Zero;
        uint? stamp=null;
        bool started=false;
        bool FocusedByProbe(){
            if(!started||stamp==null||InputTime()!=stamp)return false;
            GetWindowThreadProcessId(GetForegroundWindow(),out var foreground);
            GetWindowThreadProcessId(handle,out var owner);
            return foreground==pid&&owner==pid;
        }
        void Trace(string state){
            if(id!="deepseek"||fixture||!Environment.GetCommandLineArgs().Contains("--verify-live"))return;
            try {File.AppendAllText(Path.Combine(Dashboard.Folder,"verify","navigation.log"),
                $"{DateTime.UtcNow:O} {state} ownFocus={FocusedByProbe()} eligible={Eligible()} inputChanged={stamp!=InputTime()}\n");}catch(IOException){}
        }
        bool Eligible(){
            if(fixture)return pid==Environment.ProcessId;
            if(!started)return Safe(handle,pid);
            GetWindowThreadProcessId(handle,out var owner);
            return owner==pid&&(Safe(handle,pid)||FocusedByProbe());
        }
        var first=Quota.ReadUI(id,handle);
        if(!first.stale||first.caption=="等待登录"||!navigate||!Eligible())return first;
        string[] open=id switch {
            "claude"=>new[]{"Settings","Settings…","Settings...","设置","设置…"},
            "agy"=>new[]{"Settings","设置","Open Settings","settings-button","settingsButton"},
            "deepseek"=>new[]{"已连接","Connected","账户余额","Account balance","账号菜单","Account menu"},
            _=>new[]{"账户菜单","账号菜单","用户菜单","个人中心","用户中心","个人头像","Account menu","Profile","User menu","Account","account-menu","profile-button","avatar-button"}
        };
        string[] tab=id switch {
            "claude"=>new[]{"Usage","用量","使用量","使用情况"},
            "agy"=>new[]{"Models","模型","Models & Usage","模型与用量"},
            _=>Array.Empty<string>()
        };
        var entry=Find(root,open);
        if(entry==null||tab.Length>0&&Find(root,tab)!=null)return first;
        bool settingsMenu=id=="deepseek"&&entry.Current.Name is ("账号菜单" or "Account menu");
        if(settingsMenu&&Find(root,new[]{"账号与余额","Account & balance","Account and balance"})!=null)return first;
        var before=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button))
            .Cast<AutomationElement>().Where(x=>x.Current.Name is "Close" or "关闭")
            .Select(x=>string.Join(".",x.GetRuntimeId())).ToHashSet();
        prior=GetForegroundWindow();
        stamp=InputTime();
        if(!Press(entry,Eligible)){Trace("entry unavailable");return first;}
        started=!fixture&&prior!=IntPtr.Zero&&prior!=handle;
        Trace("entry opened");
        bool selected=false;
        AutomationElement? close=null;
        try{
            for(int i=0;i<8;i++){
                Thread.Sleep(settingsMenu?90:320);
                if(!Eligible()){Trace("user intervention");break;}
                if(settingsMenu){
                    var settings=root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"设置"))
                        ??root.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"Settings"));
                    if(settings!=null&&settings.Current.ControlType==ControlType.MenuItem&&Press(settings,Eligible)){
                        settingsMenu=false;Trace("settings opened");
                    }
                    continue;
                }
                if(close==null){
                    var candidates=root.FindAll(TreeScope.Descendants,new AndCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                        new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"Close"),new PropertyCondition(AutomationElement.NameProperty,"关闭"))));
                    close=candidates.Cast<AutomationElement>().FirstOrDefault(x=>!before.Contains(string.Join(".",x.GetRuntimeId())));
                }
                if(!selected&&tab.Length>0){
                    var link=Find(root,tab);
                    if(link!=null&&close!=null) selected=Press(link,Eligible);
                }
                var sample=Quota.ReadUI(id,handle);
                if(!sample.stale){Trace("sample");return sample with {working=first.working};}
            }
            return first;
        } finally {
            try {
                if(Eligible()&&close!=null)Press(close,Eligible);
                else if(Eligible()&&entry.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out var e)
                    &&((ExpandCollapsePattern)e).Current.ExpandCollapseState==ExpandCollapseState.Expanded)
                    ((ExpandCollapsePattern)e).Collapse();
            } catch(ElementNotAvailableException){}
            finally {
                if(FocusedByProbe())SetForegroundWindow(prior);
                Trace("done");
            }
        }
    }

    public static Card? AgyResult(string text){
        foreach(var line in text.Split('\n')){
            var parts=line.Trim().Split('\t');
            if(parts.Length!=4||!Regex.IsMatch(parts[1],@"^[\w -]+ Limit Remaining$")||
                !Regex.IsMatch(parts[2],@"^\d{1,3}(\.\d+)?%$")||
                !DateTimeOffset.TryParse(parts[3],out var reset)||reset<=DateTimeOffset.UtcNow)continue;
            var n=double.Parse(parts[2][..^1],CultureInfo.InvariantCulture);
            if(n<=100)return new("agy","Antigravity",parts[2],"CLI · "+parts[0],n,n,detail:"CLI 账户可能与桌面端不同");
        }
        return null;
    }
    public static async Task<Card?> Agy(){
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var exe=new[]{Path.Combine(home,".gemini","antigravity-cli","bin","agy.exe"),Path.Combine(home,".local","bin","agy.exe")}
            .FirstOrDefault(File.Exists);
        if(exe==null)return null;
        using var proc=new Process{StartInfo=new(exe,"usage"){CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true}};
        proc.Start();
        try{
            proc.StandardInput.Close();
            var output=proc.StandardOutput.ReadToEndAsync();
            proc.BeginErrorReadLine();
            await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return proc.ExitCode==0?AgyResult(await output):null;
        } finally {if(!proc.HasExited)proc.Kill(true);}
    }
}
