using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Media;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Devices.Geolocation;

sealed class Options
{
    public bool Follow {get;set;}=true;
    public bool Sounds {get;set;}=true;
    public bool Weather {get;set;}
    public string City {get;set;}="";
    public string Low {get;set;}="";
    public string Reset {get;set;}="";
    public double Points {get;set;}=100;
    public double Yuan {get;set;}=5;
    public double Dollars {get;set;}=1;
    public bool Pinned {get;set;}
    public int? X {get;set;}
    public int? Y {get;set;}
    public long LastReset {get;set;}
    public long? LastLow {get;set;}
    static string FileName=>Path.Combine(Dashboard.Folder,"settings.json");
    public static Options Load() {
        try {return JsonSerializer.Deserialize<Options>(File.ReadAllText(FileName))??new();}
        catch {return new();}
    }
    public void Save(){
        Directory.CreateDirectory(Dashboard.Folder);
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));
        File.Move(FileName+".tmp",FileName,true);
    }
    public static string Media=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Media");
    public static void Play(string name,bool reset){
        try {
            if(name.Length>0&&Path.GetFileName(name)==name&&File.Exists(Path.Combine(Media,name))){
                using var player=new SoundPlayer(Path.Combine(Media,name));
                player.Play();return;
            }
        } catch {}
        if(reset)SystemSounds.Asterisk.Play();else SystemSounds.Exclamation.Play();
    }
}

sealed class Alerts(Options opt,Action<bool> play)
{
    long? due;
    readonly HashSet<string> low=new();
    public void Tick(long now){
        if(due is long t&&now>=t){
            due=null;
            if(t!=opt.LastReset){opt.LastReset=t;if(opt.Sounds)play(true);}
        }
    }
    public Card Sample(Card card,long now){
        if(card.stale)return card;
        if(card.id=="codex"){
            Tick(now);
            due=card.resetAt;
            if(card.percent>=5)opt.LastLow=null;
            else if(card.percent<5&&opt.LastLow!=(due??0)){
                opt.LastLow=due??0;if(opt.Sounds)play(false);
            }
            return card;
        }
        double? energy=card.percent;
        bool warn=energy<5;
        if(card.id is "workbuddy" or "deepseek" &&
           double.TryParse(card.amount.TrimStart('$','¥','￥'),NumberStyles.Number,CultureInfo.InvariantCulture,out double n)){
            var limit=card.id=="workbuddy"?opt.Points:card.amount.StartsWith('$')?opt.Dollars:opt.Yuan;
            if(limit>0){energy=Math.Clamp(n/limit*10,0,100);warn=n<=limit;}
        }
        if(!warn)low.Remove(card.id);
        else if(low.Add(card.id)&&opt.Sounds)play(false);
        return card with {energy=energy};
    }
}

static class Weather
{
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(12)};
    public static string Describe(int code,bool day)=>code switch {
        0=>day?"☀ 晴":"☾ 晴",1 or 2=>day?"⛅ 多云":"☾ 多云",3=>"☁ 阴",45 or 48=>"雾",
        56 or 57 or 66 or 67=>"冻雨",>=51 and <=65 or >=80 and <=82=>"☂ 雨",
        >=71 and <=77 or 85 or 86=>"❄ 雪",95 or 96 or 99=>"⚡ 雷雨",_=>"天气未知"
    };
    public static async Task<string> Read(string city){
        double lat,lon;
        if(city.Length==0){
            if(await Geolocator.RequestAccessAsync()!=GeolocationAccessStatus.Allowed)return "定位未授权 · 右键设置城市";
            var pos=await new Geolocator().GetGeopositionAsync(TimeSpan.FromMinutes(30),TimeSpan.FromSeconds(15));
            lat=pos.Coordinate.Point.Position.Latitude;lon=pos.Coordinate.Point.Position.Longitude;
            city="当前位置";
        }else{
            var reply=await Client.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&language=zh&name="+Uri.EscapeDataString(city));
            var place=JsonNode.Parse(reply)?["results"]?[0];
            if(place==null)return "找不到城市";
            lat=(double)place["latitude"]!;lon=(double)place["longitude"]!;
            city=place["name"]!.ToString();
        }
        var url=FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={lat:F2}&longitude={lon:F2}&current=temperature_2m,weather_code,is_day");
        var current=JsonNode.Parse(await Client.GetStringAsync(url))!["current"]!;
        return $"{city}   {Describe((int)current["weather_code"]!,(int)current["is_day"]! == 1)}   {(double)current["temperature_2m"]!:0.#}°C";
    }
}

static class Follow
{
    const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool Running(){
        using var current=Process.GetCurrentProcess();
        int session=current.SessionId;
        foreach(var p in Process.GetProcessesByName("Codex").Concat(Process.GetProcessesByName("ChatGPT")))using(p){
            try { if(p.SessionId==session&&p.MainWindowHandle!=IntPtr.Zero&&Quota.IsCodex(p))return true; }
            catch {}
        }
        return false;
    }
    public static void Configure(bool enabled){
        using var key=Registry.CurrentUser.CreateSubKey(Run);
        if(!enabled){key.DeleteValue("axbro",false);return;}
        key.SetValue("axbro","\""+Application.ExecutablePath+"\" --watch");
        Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--watch"){UseShellExecute=false});
    }
    public static async Task Monitor(Func<bool> enabled,Func<bool> running,Action launch,int interval){
        bool previous=false;
        while(enabled()){
            var active=running();
            if(active&&!previous)launch();
            previous=active;
            await Task.Delay(interval);
        }
    }
    public static Task Watch()=>Monitor(()=>Options.Load().Follow,Running,
        ()=>Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--linked"){UseShellExecute=false}),3000);
    public static bool ShouldClose(bool follow,bool seen,int misses)=>follow&&seen&&misses>=3;
}
