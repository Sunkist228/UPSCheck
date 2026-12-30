using System;
using System.Collections.Generic;
using System.Linq;
using UpsCheck;

partial class Tests
{
    static Run Transfer()
    {
        var r=new Run {Device=new Device(),Mode=Mode.Battery};
        for(int i=0;i<=64;i+=2)
        {
            var s=Supply(i,i==0 || i==64);
            s.Load=30; s.Power=120; s.RatedPower=400; s.Output=230;
            s.Battery=s.Mains ? 13.6 : 12.4;
            r.Add(s);
        }
        return r;
    }
    static Run Preparing()
    {
        var r=new Run {Device=new Device(),Mode=Mode.SelfTest};
        foreach(var sample in Example().Data.Take(3)) r.Add(sample);
        return r;
    }
    static void DiagnosticTests()
    {
        var r=new Run {Mode=Mode.Detailed};
        for(int i=0;i<300;i+=2) r.Add(Supply(i,true));
        Check(r.End==End.Running && !r.TestRequested,"detailed mode passive");
        r.Add(Supply(300,true));
        Check(r.End==End.Complete && r.Last.At==300,"five minute mode");
        var raw=new Frame();
        Put(raw,0x8566,2400); Put(raw,0x8567,4800); Put(raw,0x8583,8000);
        var mode=Put(raw,0x852c,0);
        Put(raw,0x8453,170,0x1a,0xf0d121,7); Put(raw,0x8454,290,0x1a,0xf0d121,7);
        Put(raw,0x8431,125,0x1c,0x100001,14);
        var v=Telemetry.Decode(raw);
        Check(v.CapacityRatio==60 && v.Charge==50 && v.CapacityUnit=="мА·ч","capacity independent of charge");
        Check(v.TransferLow==170 && v.TransferHigh==290 && v.OutAmps==1.25,"thresholds and amps");
        raw.Values[mode]=1;
        Check(Telemetry.Decode(raw).CapacityUnit=="мВт·ч","energy unit");
        raw.Values[mode]=2;
        Check(!Telemetry.Decode(raw).CapacityRatio.HasValue,"percent capacity mode rejected");
        raw.Values.Remove(mode);
        Check(!Telemetry.Decode(raw).CapacityRatio.HasValue,"unknown capacity mode rejected");
        Check(new Sample{DesignCapacity=100,FullCapacity=100,CapacityUnit="мА·ч"}.CapacityRatio==null,"no percentage based wear");
        Check(new Sample{DesignCapacity=1000,FullCapacity=2000,CapacityUnit="мВт·ч"}.CapacityRatio==null,"invalid ratio");
        var parsed=Nut.Decode(new Dictionary<string,string>{{"ups.power.nominal","650"},{"ups.power","180"},
            {"output.voltage.nominal","230"},{"input.transfer.low","170"},{"output.frequency.nominal","50"},{"output.current","0.8"}});
        Check(parsed.Apparent==180 && parsed.RatedVA==650 && parsed.RatedOutput==230 && parsed.TransferLow==170 &&
            parsed.RatedOutHz==50 && parsed.OutAmps==0.8,"extra NUT channels");
        foreach(Action<Sample> issue in new Action<Sample>[]{
            x=>{x.Output=253.5;x.RatedOutput=230;},x=>{x.RatedOutHz=50;x.OutHertz=46;},
            x=>{x.TransferLow=190;x.TransferHigh=260;x.Input=180;},x=>x.Power=700,
            x=>{x.RatedVA=650;x.Apparent=660;},x=>{x.DesignCapacity=2000;x.FullCapacity=1500;x.CapacityUnit="мА·ч";},
            x=>{x.Full=true;x.Charge=80;},x=>x.Apparent=100,x=>x.Battery=0,x=>x.Input=0})
        {
            r=Example();
            issue(r.Data[0]); issue(r.Data[1]);
            Check(Verdict.Analyze(r).Evidence.Warnings.Count==0,"avoid spurious outlier");
            issue(r.Data[2]);
            Check(Verdict.Analyze(r).Level==Level.Warning && Verdict.Analyze(r).Evidence.Warnings.Count>0,"persistent abnormality");
            r.Data[1].Lost=true;
            Check(Verdict.Analyze(r).Evidence.Warnings.Count==0,"lost samples interrupt repeated thresholds");
        }
        r=Example();
        r.Data[2].Input=599; r.Data[2].Lost=true;
        Check(!Report.Text(r).Contains("599") && Verdict.Analyze(r).Evidence.Clean==15,"unreliable readings excluded from ranges");
        Check(!Evidence.OutputDeviation(new Sample{RatedOutput=230,Output=253}),"deviation boundary");
        Check(!Evidence.OutputDeviation(new Sample{Output=110}),"no nominal guessed");
        Check(Evidence.Median(new double?[]{10,null,2,4,50})==7,"median");
        Check(Evidence.Median(new double?[]{null})==null,"no median");
        r=Example();
        r.Data[14].Charge=90; r.Data[15].Charge=90;
        Check(Verdict.Analyze(r).Level==Level.Warning,"sustained charge drop");
        r=Example();
        for (int i=0;i<5;i++) r.Data[i].Charge=null;
        Check(Verdict.Analyze(r).Level==Level.Warning,"partial sensor coverage");
        r=Transfer();
        var b=Verdict.Analyze(r).Battery;
        Check(b.Controlled && b.Returned && b.Seconds==60 && b.Transfers==1,"continuous transfer");
        Check(Math.Abs(b.WattHours.Value-2)<1e-8 && b.BeforeBattery==13.6 && b.MinBattery==12.4,"Wh and sag");
        Check(Report.Text(r).Contains("2 Вт·ч"),"text report energy");
        Check(Report.Csv(r).TrimEnd().Split('\n').Select(x=>x.Split(';').Length).Distinct().Count()==1,"CSV columns");
        r.Data[10].Power=null;
        Check(new Observation(r.Data).WattHours==null,"no interpolated watts");
        r.Data[10].Output=null;
        Check(!new Observation(r.Data).Controlled,"missing output");
        foreach (Action<Sample> interrupt in new Action<Sample>[] {x=>x.Error="IO",x=>x.Lost=true,x=>x.Missing=true,
            x=>x.Charging=true,x=>x.AC=true,x=>x.ViaBatteryDriver=true,x=>x.Discharging=null})
        {
            r=Transfer();
            interrupt(r.Data[10]);
            b=new Observation(r.Data);
            Check(b.Seconds<60 && !b.Controlled,"invalid, missing or different source breaks interval");
        }
        r=Transfer(); r.Data[10].AC=null;
        Check(!new Observation(r.Data).Returned,"no proof of mains absence");
        r=Transfer(); r.Data[4].Load=14;
        Check(!new Observation(r.Data).Controlled,"low or changing load");
        r=Transfer(); r.Data[4].Power=0;
        Check(!new Observation(r.Data).Controlled,"zero power under claimed load");
        r=Transfer();
        r.Data.RemoveAt(r.Data.Count-1);
        Check(!new Observation(r.Data).Controlled,"return required");
        r.Data.Add(Supply(90,true));r.Data.Add(Supply(92,false));r.Data.Add(Supply(94,false));r.Data.Add(Supply(96,true));
        Check(new Observation(r.Data).Returned && !new Observation(r.Data).Controlled,"return belongs to a different segment");
        TestReadiness();
    }

    static void TestReadiness()
    {
        var r=Preparing();
        Check(QuickTest.Ready(r),"three fresh measurements");
        var field=new Field {Type=2,Usage=0x58,Group=0x1c,Cap=new Capability{
            Id=133,First=0x58,Page=0x84,Bits=8,Count=1,Min=0,Max=6}};
        var single=new[]{field.Cap};
        var none=new Capability[0];
        Check(Hid.SeparateTest(field,single,none),"standalone quick test");
        Check(!Hid.SeparateTest(field,single,new[]{new Capability{Id=133,Page=0xff01}}),"vendor button in same report");
        Check(!Hid.SeparateTest(field,new[]{field.Cap,new Capability{Id=133,Page=0xff01}},none),"vendor field in same report");
        field.Cap.Count=2;
        Check(!Hid.SeparateTest(field,single,none),"report with multiple values");
        field.Cap.Count=1; field.Cap.Range=1;
        Check(!Hid.SeparateTest(field,single,none),"ambiguous usage");
        field.Cap.Range=0; field.Type=0;
        Check(!Hid.SeparateTest(field,single,none),"read-only input report");
        foreach(Action<Sample> issue in new Action<Sample>[]{
            x=>x.Charge=89,x=>x.Load=76,x=>x.AC=false,x=>x.Discharging=true,x=>x.Fault=true,x=>x.Bypass=true,
            x=>x.Input=null,x=>x.Output=null,x=>x.Low=null,x=>x.Overload=null,x=>x.Load=null,x=>x.Replace=true,
            x=>x.OtherAlarm=true,x=>x.ViaBatteryDriver=true,x=>x.Shutdown=true,x=>x.Test=5,x=>x.Test=3,x=>x.Test=null,
            x=>x.Hot=true,x=>x.Overload=true,x=>x.Low=true,x=>x.Missing=true,x=>x.Lost=true,x=>x.Error="IO",
            x=>x.Input=190,x=>x.Load=10,x=>x.At=9})
        {
            r=Preparing(); issue(r.Data[1]);
            Check(!QuickTest.Ready(r),"preflight rejects unstable or unsafe readings");
        }
        r=Preparing(); r.Demo=true; Check(!QuickTest.Ready(r),"demo disabled");
        r=Preparing(); r.End=End.Stopped; Check(!QuickTest.Ready(r),"stop before execution");
        r=Preparing(); r.Mode=Mode.Auto; Check(!QuickTest.Ready(r),"auto mode passive");
        r=Preparing(); r.TestRequested=true; Check(!QuickTest.Ready(r),"never repeat command");
        r.TestSent=true;
        var s=Example().Data[3]; s.At=121;
        r.Add(s);
        Check(r.End==End.Timeout && Verdict.Analyze(r).Level!=Level.Calm && !Verdict.Analyze(r).Evidence.FreshPass,"cached test result not fresh");
        foreach(int state in new[]{1,2,3,4})
        {
            r=Preparing(); r.TestSent=r.TestRequested=true;
            var samples=Example().Data;
            samples[3].Test=5;
            samples[4].Test=state;
            r.Add(samples[3]);
            Check(r.End==End.Running,"test in progress");
            r.Add(samples[4]);
            var v=Verdict.Analyze(r);
            Check(r.End==End.Complete && v.Evidence.FreshPass==(state==1),"test result observed");
            Check(v.Level==(state==1 ? Level.Calm : state==3 ? Level.Alarm : Level.Warning),"interpret self test");
        }
        foreach(Action<Sample> bad in new Action<Sample>[] {x=>x.Test=null,x=>x.Lost=true,x=>x.At=23,x=>x.ViaBatteryDriver=true})
        {
            r=Example();
            r.Data[4].Test=5;
            bad(r.Data[5]);
            Check(!Verdict.Analyze(r).Evidence.FreshPass,"test sequence interrupted");
        }
    }
}
