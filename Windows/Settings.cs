using System;
using System.Linq;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.VisualBasic;

sealed partial class Dashboard
{
    readonly Options opt;
    readonly Alerts alerts;
    readonly Timer clock=new(){Interval=1000};
    readonly Label header=new(){Dock=DockStyle.Top,Height=32,TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true};
    string weather="";
    DateTime nextWeather;
    bool fetching,seen;
    int misses;

    async Task UpdateWeather(){
        if(test||!opt.Weather||fetching||DateTime.UtcNow<nextWeather)return;
        fetching=true;
        var city=opt.City;
        nextWeather=DateTime.UtcNow.AddMinutes(15);
        weather="天气更新中";
        try {weather=await Weather.Read(city);}
        catch {weather="天气暂不可用 · 可手动设置城市";nextWeather=DateTime.UtcNow.AddMinutes(2);}
        finally {fetching=false;if(city!=opt.City)nextWeather=default;}
    }
    void Save(){
        if(test)return;
        try {opt.Save();}catch {status.Text="设置保存失败，请检查文件权限";}
    }
    void Setup(ContextMenuStrip menu,ToolStripMenuItem pin){
        if(test)return;
        if(opt.X is int x&&opt.Y is int y&&Screen.AllScreens.Any(s=>s.WorkingArea.Contains(new Rectangle(x,y,Width,Height))))
            Location=new Point(x,y);
        Move+=(_,_)=>{if(Visible){opt.X=Left;opt.Y=Top;}};
        ResizeEnd+=(_,_)=>Save();
        pin.Checked=opt.Pinned;
        pin.CheckedChanged+=(_,_)=>{opt.Pinned=pin.Checked;Save();};
        ToolStripMenuItem Toggle(string name,bool value,Action<bool> action){
            var item=new ToolStripMenuItem(name){Checked=value,CheckOnClick=true};
            item.CheckedChanged+=(_,_)=>{action(item.Checked);Save();};menu.Items.Add(item);return item;
        }
        Toggle("声音提醒",opt.Sounds,b=>opt.Sounds=b);
        void Sounds(bool reset){
            var parent=new ToolStripMenuItem(reset?"重置提示音":"低用量提示音");
            menu.Items.Add(parent);
            var names=Directory.Exists(Options.Media)?Directory.GetFiles(Options.Media,"*.wav").Select(f=>Path.GetFileName(f)):Array.Empty<string>();
            foreach(var name in names.Prepend("")){
                var item=new ToolStripMenuItem(name==""?"系统默认":Path.GetFileNameWithoutExtension(name)){
                    Checked=(reset?opt.Reset:opt.Low)==name};
                item.Click+=(_,_)=>{
                    if(reset)opt.Reset=name;else opt.Low=name;
                    foreach(ToolStripMenuItem other in parent.DropDownItems)other.Checked=other==item;
                    Options.Play(name,reset);Save();
                };
                parent.DropDownItems.Add(item);
            }
            parent.DropDown.Closing+=(_,e)=>{if(e.CloseReason==ToolStripDropDownCloseReason.ItemClicked)e.Cancel=true;};
        }
        Sounds(false);Sounds(true);
        var limits=new ToolStripMenuItem("最低提醒额度");
        menu.Items.Add(limits);
        void Limit(string name,Func<double> get,Action<double> set){
            var item=new ToolStripMenuItem(name+" · "+get());
            item.Click+=(_,_)=>{
                var input=Interaction.InputBox("请输入正数",name,get().ToString());
                if(double.TryParse(input,out var n)&&double.IsFinite(n)&&n>0){
                    set(n);item.Text=name+" · "+n;Save();
                }
            };
            limits.DropDownItems.Add(item);
        }
        Limit("积分",()=>opt.Points,v=>opt.Points=v);
        Limit("人民币",()=>opt.Yuan,v=>opt.Yuan=v);
        Limit("美元",()=>opt.Dollars,v=>opt.Dollars=v);
        menu.Items.Add(new ToolStripSeparator());
        var show=Toggle("天气 · Open-Meteo",opt.Weather,b=>{
            opt.Weather=b;nextWeather=default;
            if(b){Reveal();_ = UpdateWeather();}
        });
        menu.Items.Add("使用系统定位",null,(_,_)=>{
            opt.City="";nextWeather=default;show.Checked=true;Save();Reveal();_ = UpdateWeather();
        });
        menu.Items.Add("设置天气城市",null,(_,_)=>{
            var city=Interaction.InputBox("输入城市名，例如北京","天气城市",opt.City).Trim();
            if(city.Length is >0 and <65){opt.City=city;nextWeather=default;show.Checked=true;Save();_ = UpdateWeather();}
        });
        menu.Items.Add("更新天气",null,(_,_)=>{nextWeather=default;show.Checked=true;_ = UpdateWeather();});
        menu.Items.Add(new ToolStripSeparator());
        void Configure(bool enabled){
            opt.Follow=enabled;Save();
            try {Follow.Configure(enabled);}
            catch {MessageBox.Show("无法设置随 Codex 启停，请检查登录启动项权限。","axbro");}
        }
        Toggle("随 Codex 启动和关闭",opt.Follow,Configure);
        if(opt.Follow)Configure(true);
        clock.Tick+=(_,_)=>{
            if(exit)return;
            alerts.Tick(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            header.Text=DateTime.Now.ToString("HH:mm:ss   MM月dd日 ddd")+(opt.Weather?"     "+weather:"");
            _ = UpdateWeather();
        };
        FormClosed+=(_,_)=>{clock.Dispose();Save();};
        clock.Start();
    }
}
