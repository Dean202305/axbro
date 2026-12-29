using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

static class ServiceTests
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);}
    public static async Task Run(){
        Check(Weather.Describe(0,false)!=Weather.Describe(0,true)&&Weather.Describe(95,false).Contains("雷"),"weather");
        Check(Follow.ShouldClose(true,true,3)&&!Follow.ShouldClose(true,false,4)&&!Follow.ShouldClose(false,true,3),"lifecycle");
        var states=new Queue<bool>(new[]{false,true,true,false,true,true});
        int launches=0;
        await Follow.Monitor(()=>states.Count>0,()=>states.Dequeue(),()=>launches++,5);
        Check(launches==2,"watcher launch edges");
        var calls=new List<bool>();
        var opt=new Options();
        var alarms=new Alerts(opt,calls.Add);
        var c=new Card("codex","Codex","4%","",4,4,resetAt:300);
        alarms.Sample(c with {stale=true},10);
        alarms.Sample(c with {percent=5},12);
        Check(calls.Count==0,"boundary");
        alarms.Sample(c,15);alarms.Sample(c,20);alarms.Tick(299);alarms.Tick(300);alarms.Tick(302);
        Check(calls.SequenceEqual(new[]{false,true}),"low/reset once");
        var wb=new Card("workbuddy","WorkBuddy","99","");
        Check(alarms.Sample(wb,310).energy==9.9,"points");
        alarms.Sample(wb,320);Check(calls.Count==3,"threshold repeat");
        var now=DateTime.UtcNow;
        var old=Dashboard.Cached(wb,now.AddSeconds(-61),now,null);
        Check(old.stale&&old.amount=="99"&&Dashboard.Cached(wb,now.AddMinutes(-6),now,null).amount=="—","expire");
        alarms.Sample(wb with {amount="102"},330);
        alarms.Sample(old,340);
        Check(calls.Count==3,"no stale alarms");
        opt.Sounds=false;
        alarms.Sample(wb,350);
        Check(calls.Count==3,"silent");
        Check(Background.AgyResult("Pro\tWeekly Limit Remaining\t42%\t2099-01-01T00:00:00Z")?.percent==42,"agy");
        foreach(var id in new[]{"workbuddy","deepseek","claude","agy"})await Fixture(id);
    }
    static async Task Fixture(string id){
        using var form=new Form{Text="axbro test "+id,Width=400,Height=220};
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill};
        form.Controls.Add(panel);
        Button Add(string name){
            var b=new Button{Text=name,AccessibleName=name,AutoSize=true};
            panel.Controls.Add(b);return b;
        }
        var opener=Add(id switch {"workbuddy"=>"Account menu","deepseek"=>"Connected",_=>"Settings"});
        int opens=0,closes=0;
        opener.Click+=(_,_)=>{
            opens++;
            void Value()=>Add(id switch{
                "workbuddy"=>"积分余额 "+(100+opens)+" 刷新","deepseek"=>"Balance $"+(100+opens),
                "claude"=>"Current session "+opens+"% used",_=>"Weekly Limit Remaining "+opens+"%"});
            var close=Add("Close");
            close.Click+=(_,_)=>{closes++;foreach(var b in panel.Controls.Cast<Control>().Where(b=>b!=opener).ToArray())b.Dispose();};
            if(id is "claude" or "agy")Add(id=="claude"?"Usage":"Models").Click+=(_,_)=>Value();
            else Value();
        };
        form.Show();
        var h=form.Handle;
        for(int n=1;n<=2;n++){
            var sample=await Task.Run(()=>Background.Probe(id,h,true,true)).WaitAsync(TimeSpan.FromSeconds(8));
            await Task.Delay(150);
            var expected=id switch{"workbuddy"=>(100+n).ToString(),"deepseek"=>"$"+(100+n),"claude"=>(100-n)+"%",_=>n+"%"};
            Check(sample.amount==expected&&opens==n&&closes==n,$"UIA {id} {sample.amount} {opens} {closes}");
        }
    }
}
