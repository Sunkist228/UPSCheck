using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UpsCheck;

partial class Tests
{
    class MeterRig : IBenchPort
    {
        public int Station {get{return 1;}}
        public string Source {get{return "Имитация внешнего ваттметра";}}
        public readonly List<BenchRequest> Events=new List<BenchRequest>();
        public void ReadMeter(Sample s) {s.MeterWatts=90;s.MeterOutput=230;}
        public void Request(BenchRequest action) {Events.Add(action);}
    }
    static Sample StepSample(int i,bool ac)
    {
        return new Sample {AC=ac,Discharging=!ac,Output=230,Input=ac?230:0,RatedPower=360,Load=25,At=i,
            Charge=ac?100:75,Battery=ac?13.6:12.3,Low=false,Overload=false};
    }
    static Run BeginTrial(bool low=true,int reference=960,IBenchPort port=null)
    {
        var t=new LoadTrial {Watts=90,Station=1,UntilLow=low,ReferenceSeconds=low?reference:0,MinimumSeconds=low?0:60,Confirmed=true};
        return new Run {Device=new Device {Model="Test 650"},Mode=Mode.Bench,Started=DateTime.Now,Bench=t,
            Stand=new BenchSession(t,port??new ManualBench(1))};
    }
    static Run Discharge(bool low,int seconds,int reference=960,bool meter=false)
    {
        var rig=new MeterRig();
        var r=BeginTrial(low,reference,rig);
        for(int i=0;i<6;i+=2) r.Add(StepSample(i,true));
        Check(r.Bench.Phase==BenchPhase.Ready,"bench stable baseline");
        for (int i=0;i<=seconds;i+=2)
        {
            var s=StepSample(6+i,false);
            if (meter) rig.ReadMeter(s);
            if (low && i==seconds) s.Low=true;
            r.Add(s);
        }
        Check(r.Bench.Phase==BenchPhase.Restore,"return to mains prompt");
        r.Add(StepSample(8+seconds,false));
        r.Add(StepSample(10+seconds,true));
        r.Stand.Close("finished");
        Check(rig.Events.SequenceEqual(new[]{BenchRequest.Monitor,BenchRequest.SimulateOutage,BenchRequest.RestoreSupply,BenchRequest.EndSession}),"one port lifecycle");
        return r;
    }
    static void BenchTests()
    {
        var plan=new LoadTrial();
        Check(plan.SetPower("148,5 + 148.25") && plan.EnteredPower=="148,5 + 148,25 = 296,75 Вт","two independent AC meters");
        Check(plan.SetPower("300") && !plan.SplitLoad && plan.Watts==300,"single combined meter");
        foreach(var badPower in new[]{"","-1","1+","0+1","1e3","1+-1","1+2+3","NaN","1+0.1234","1+1000000","0,01"})
            Check(!plan.SetPower(badPower),"invalid branch power "+badPower);
        var tooMuch=BeginTrial();
        Check(tooMuch.Bench.SetPower("150+150"),"enter 300 watts");
        var limited=StepSample(0,true);
        limited.RatedPower=250;
        tooMuch.Add(limited);
        Check(tooMuch.End!=End.Running && !tooMuch.Bench.Valid,"combined load exceeds UPS rating");
        int seconds;
        Check(LoadTrial.TimeInput("9:30",out seconds) && seconds==570,"time parser");
        foreach(var value in new[]{"0","70:00","00:60","-1",":30","1:3","1:05:02","60:01"})
            Check(!LoadTrial.TimeInput(value,out seconds),"duration bounds");
        var r=Discharge(true,540);
        Check(r.End==End.Complete && r.Bench.Seconds==540 && r.Bench.Ratio==56.25,"time at low not restore");
        Check(r.Bench.EstimateWh==13.5 && !r.Bench.MeasuredWh.HasValue,"manual estimate only");
        Check(Verdict.Analyze(r).Head=="Проверить АКБ" && Verdict.Analyze(r).Level==Level.Warning,"time ratio warning");
        Check(new LabelCard(r).Finding.Contains("56,3") && Report.Text(r).Contains("13,5 Вт·ч по введённым"),"bench label and report");
        Check(Report.Csv(r).TrimEnd().Split('\n').Select(x=>x.Split(';').Length).Distinct().Count()==1,"bench csv");
        var temp="artifacts/bench-"+Guid.NewGuid().ToString("N");
        var a=new Archive(temp);a.Save(r);
        var copy=new Archive(temp).Items.Single().Run;
        Check(copy.Bench.Ratio==r.Bench.Ratio && copy.Stand==null,"restore offline report only");
        using(var file=File.Create("artifacts/bench-trial.pdf")) new ReportBook(new[]{copy},null).Pdf(file);
        r=Discharge(false,60);
        Check(r.Bench.PassedTime && !r.Bench.Ratio.HasValue && Verdict.Analyze(r).Level==Level.Calm,"timed proof");
        r=Discharge(true,60,75,true);
        Check(r.Bench.Ratio==80 && Math.Abs(r.Bench.MeasuredWh.Value-1.5)<.0001 && !r.Bench.EstimateWh.HasValue,"true power integration");
        r=Discharge(true,60,0);
        Check(!r.Bench.Ratio.HasValue && r.Bench.Valid,"no invented baseline");
        foreach(Action<Sample> bad in new Action<Sample>[] {s=>s.AC=true,s=>s.Output=0,s=>s.Low=null,s=>s.Lost=true,
            s=>s.Load=35,s=>s.Power=120,s=>s.Overload=true,s=>s.Shutdown=true,s=>s.At=58,s=>s.Output=null,s=>s.Fault=true,
            s=>s.At=6,s=>s.Hot=true,s=>s.ViaBatteryDriver=true,s=>s.MeterWatts=90})
        {
            r=BeginTrial();
            for(int i=0;i<=6;i+=2) r.Add(StepSample(i,i<6));
            var sample=StepSample(8,false);bad(sample);r.Add(sample);
            Check(r.End!=End.Running && !r.Bench.Valid && r.Bench.Ratio==null && Verdict.Analyze(r).Level!=Level.Calm,"abort unsafe segment");
        }
        foreach(Action<Sample> bad in new Action<Sample>[] {s=>s.Charge=77,s=>s.Input=0,s=>s.Output=0,s=>s.Low=true,s=>s.Power=80,s=>s.RatedPower=40})
        {
            r=BeginTrial();
            var sample=StepSample(0,true);bad(sample);r.Add(sample);
            Check(r.End!=End.Running,"block unsafe baseline");
        }
        r=BeginTrial(false);
        for(int i=0;i<=16;i+=2)
        {
            var s=StepSample(i,i<6 || i==16);
            if (i==14) s.Low=true;
            r.Add(s);
        }
        Check(r.Bench.Valid && !r.Bench.PassedTime && Verdict.Analyze(r).Level==Level.Warning,"early low warning");
        var lot=Lot.Create("Партия",Mode.Auto);
        r=BeginTrial();
        Check(lot.Include(r) && r.LotNumber==1,"bench recorded in active lot");
        r.Stand.Close("Остановлено");r.Stand.Close("Остановлено");
        Check(!r.Bench.Valid && r.Bench.Phase==BenchPhase.Interrupted,"stop idempotent");
    }
    sealed class ControlledInput : ISource
    {
        internal static readonly System.Threading.ManualResetEventSlim Allow=new System.Threading.ManualResetEventSlim();
        public Device Info {get{return new DemoSource().Info;}}
        public Sample Poll() {Allow.Wait(15000);return StepSample(0,true);}
        public void Dispose() {}
    }
    static void BenchUI()
    {
        string directory="artifacts/rack-"+Guid.NewGuid().ToString("N");
        var a=new Archive(directory);
        var board=new Dashboard(a,false,true);
        board.Get<CheckBox>("AutoStart").IsChecked=false;
        for(int i=0;i<4;i++) board.Add(new ControlledInput(),"u"+i);
        var w=new Window {Resources=board.Window.Resources,FontFamily=board.Window.FontFamily,FontSize=14};
        var view=new Dashboard.BenchView(board,w);
        var root=new Grid {Background=Chart.Color("F3F6FB")};
        root.Children.Add(view.Body);w.Content=root;
        foreach(var c in view.Cells)
        {
            Check(!c.ActionButton.IsEnabled,"explicit readiness");
            c.WattBox.Text=c.Number==1?"148+149":"150";c.TagBox.Text="ИБП-00"+c.Number;c.Confirm.IsChecked=true;
            view.Refresh();c.ActionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Check(view.Cells.All(c=>c.Active),"four independent stations");
        var items=board.Get<ComboBox>("Selector").Items.Cast<Slot>().ToList();
        Check(items[0].Run.Bench.Watts==297 && items.Skip(1).All(s=>s.Run.Bench.Watts==150),"split readings only on first station");
        Check(items.Select(s=>s.Run.Bench.Station).Distinct().Count()==4 && items.All(s=>!s.Run.TestRequested),"unique stations only");
        for (int i=0;i<4;i++)
        {
            for(int j=0;j<=4+2*i;j+=2)
            {
                var s=StepSample(j,j<6);s.Load=i==0?83:42;
                if (i==3 && j==10) s.Low=true;
                items[i].Run.Add(s);
            }
        }
        view.Refresh();
        Check(view.Cells[3].Alert && !view.Cells[1].Alert,"urgent place isolated");
        Snapshot(root,"Rack",1090,814);
        foreach(var c in view.Cells) c.ActionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ControlledInput.Allow.Set();
        var saved=new Archive(directory);
        var split=saved.Items.Single(x=>x.Run.Bench.Station==1).Run;
        Check(Report.Text(split).Contains("148 + 149 = 297 Вт") && Report.Csv(split).TrimEnd().EndsWith(";148;149"),"dual meter archive and exports");
        Check(a.Items.Count==4 && a.Items.All(x=>x.Run.End==End.Stopped),"stopped records");
    }
}
