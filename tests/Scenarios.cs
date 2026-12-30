using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Text;
using UpsCheck;

partial class Tests
{
    class Fake : ISource
    {
        public Sample Reading;
        public Device Info {get {return new Device();}}
        public Sample Poll() {return Reading;}
        public void Dispose() {}
    }

    static void NutServer()
    {
        var fixture=new TcpListener(IPAddress.Loopback,0);
        fixture.Start();
        int port=((IPEndPoint)fixture.LocalEndpoint).Port;
        try
        {
            var serving=Task.Run(()=>{
                for(int i=0;i<3;i++)
                using(var conn=fixture.AcceptTcpClient())
                using(var stream=conn.GetStream())
                {
                    conn.ReceiveTimeout=2000;
                    string request=new StreamReader(stream).ReadLine();
                    if(request!=(i==0?"LIST UPS":"LIST VAR ups1")) throw new Exception("NUT request");
                    byte[] answer=Encoding.ASCII.GetBytes(i==0 ? "BEGIN LIST UPS\nUPS ups1 \"rack\"\nEND LIST UPS\n" :
                        i==1 ? "BEGIN LIST VAR ups1\nVAR ups1 ups.status \"OL CHRG\"\nVAR ups1 battery.charge \"93\"\nEND LIST VAR ups1\n" :
                        "ERR DATA-STALE\n");
                    stream.Write(answer,0,answer.Length);
                }
            });
            Check(Nut.List("UPS",port)[0].StartsWith("UPS ups1"),"NUT list");
            var sample=Nut.Decode(Nut.Parse("ups1",Nut.List("VAR ups1",port)));
            Check(sample.Charge==93 && sample.Mains && sample.Charging==true,"NUT transport");
            bool failed=false;
            try {Nut.List("VAR ups1",port);} catch(IOException) {failed=true;}
            Check(failed,"NUT stale data");
            serving.Wait();
        }
        finally {fixture.Stop();}
    }
    static Field Put(Frame frame,int code,uint value,int group=0x24,uint unit=0,uint exp=0,int max=255)
    {
        var f=new Field {Cap=new Capability {Page=(ushort)(code>>8),Unit=unit,Exponent=exp,Max=max},Group=group,Usage=code&255};
        frame.Values[f]=value;
        return f;
    }
    static void Protocols()
    {
        var raw=new Frame();
        Put(raw,0x8566,89);
        Put(raw,0x852c,2);
        Put(raw,0x8430,137,0x24,0xf0d121,6);
        Put(raw,0x8430,221,0x1a,0xf0d121,7);
        Put(raw,0x8430,223,0x1c,0xf0d121,7);
        Put(raw,0x8444,360,0x1c,0xd121,7);
        Put(raw,0x8432,499,0x1a,0xf001,15);
        Put(raw,0x85d0,1);
        Put(raw,0x8544,1);
        Put(raw,0x8465,0);
        Put(raw,0x8568,65535);
        var s=Telemetry.Decode(raw);
        Check(s.Input==221 && s.Output==223 && Math.Abs(s.Battery.Value-13.7)<.0001,"voltage scale");
        Check(s.RatedPower==360 && Math.Abs(s.Hertz.Value-49.9)<.0001,"exponent");
        Check(s.Charge==89 && s.Charging==true && s.AC==true,"charge percent");
        Check(s.Overload==false && s.Replace==null,"missing is unknown");
        Check(s.Runtime==null,"runtime sentinel");
        raw=new Frame();
        Put(raw,0x8566,60);
        Check(Telemetry.Decode(raw).Charge==null,"ambiguous units");
        Put(raw,0x8567,240);
        Check(Telemetry.Decode(raw).Charge==25,"absolute capacity");
        Put(raw,0x852c,3);
        Check(Telemetry.Decode(raw).Charge==null,"boolean capacity");
        Put(raw,0x8564,95);
        Check(Telemetry.Decode(raw).Charge==95,"relative known");
        raw=new Frame();
        Put(raw,0x8465,1);
        Put(raw,0x8465,0,0x1c);
        Check(Telemetry.Decode(raw).Overload==true,"alarms across collections");
        s=WindowsBattery.Decode(5,20,40,12900);
        Check(s.AC==true && s.Charge==50 && s.Battery==12.9 && s.Charging==true,"Windows status");
        s=WindowsBattery.Decode(10,0xffffffff,0xffffffff,0xffffffff);
        Check(s.Low==true && s.OnBattery && s.Charge==null && s.Battery==null,"Windows missing");
        Check(Endpoint.Base(@"\\?\hid#abc#{123}")==Endpoint.Base(@"\\?\HID#ABC#{999}"),"same instance");
        Check(Endpoint.UsbId("hid#Vid_0764&Pid_0501#xxx")=="0764:0501","VID PID");
        string q="(226.0 195.0 226.0 014 49.0 27.5 30.0 00001000";
        s=Megatec.Parse(q);
        Check(s.Input==226 && s.Load==14 && s.Battery==27.5 && s.Hertz==49 && s.Temp==30 && s.Charge==null && s.Mains,"Q1 normal");
        s=Megatec.Parse(q.Replace("00001000","11011110"));
        Check(s.OnBattery && s.Low==true && s.Fault==true && s.Shutdown==true && s.Test==5,"Q1 warnings");
        foreach (var bad in new[]{"","bad",q.Substring(1),q.Replace("00001000","0000"),q.Replace("226.0","NaN"),q.Replace("014","888")})
        {
            bool refused=false;
            try {Megatec.Parse(bad);} catch (InvalidDataException) {refused=true;}
            Check(refused,"Q1 malformed");
        }
        var caps=new ushort[]{1,0xff00,9,9};
        Check(Hid.Cypress.Matches(0x0665,0x5161,caps) && !Hid.Cypress.Matches(0x0764,0x0501,caps),"bridge VID restriction");
        caps[1]=0x84;
        Check(!Hid.Cypress.Matches(0x0665,0x5161,caps),"no Q1 on power page");
        var builder=new StringBuilder();
        var bytes=Encoding.ASCII.GetBytes(q+"\r");
        for (int i=0;i<bytes.Length;i+=8)
        {
            byte[] part=new byte[9];
            Buffer.BlockCopy(bytes,i,part,1,Math.Min(8,bytes.Length-i));
            bool done=Hid.Cypress.Append(builder,part,9);
            Check(done==(i+8>=bytes.Length),"Q1 termination");
        }
        Check(Megatec.Parse(builder.ToString()).Load==14,"Q1 reassembly");
        var vars=Nut.Parse("box",new[]{"VAR box ups.status \"OB LB RB OVER\"","VAR box battery.charge \"14.5\"",
            "VAR box battery.voltage \"12.6\"","VAR box ups.test.result \"Done and passed\"","VAR other ups.status \"OL\""});
        s=Nut.Decode(vars);
        Check(s.Charge==14.5 && s.Battery==12.6 && s.Low==true && s.Replace==true && s.Overload==true && s.Test==1 && s.OnBattery,"NUT");
        vars["ups.status"]="OL CHRG";
        vars["battery.charge"]="255";
        s=Nut.Decode(vars);
        Check(s.Charge==null && s.Mains && s.Charging==true && s.Overload==false,"NUT sentinel");
        Check(!Nut.Decode(new Dictionary<string,string>()).Live,"NUT empty");
        var primary=new Fake{Reading=new Sample{Overload=true}};
        var secondary=new Fake{Reading=WindowsBattery.Decode(1,90,100,13000)};
        using (var combined=new WithBackup(primary,secondary))
        {
            s=combined.Poll();
            Check(s.ViaBatteryDriver && s.Charge==90 && s.Overload==true,"fallback keeps HID alarm");
            primary.Reading=Supply(0,true);
            Check(!combined.Poll().ViaBatteryDriver,"native preferred");
        }
        NutServer();
    }

    static Sample Supply(double t,bool line)
    {
        return new Sample {At=t,AC=line,Discharging=!line,Charge=90,Low=false,Load=38};
    }

    static void Scenarios()
    {
        foreach (Action<Sample> alarm in new Action<Sample>[] {s=>s.Overload=true,s=>s.Hot=true,s=>s.Replace=true,s=>s.Test=3,
            s=>s.Fault=true,s=>s.Missing=true,s=>s.Shutdown=true,s=>s.OtherAlarm=true})
        {
            var r=Example();
            alarm(r.Data[3]);
            Check(Verdict.Analyze(r).Level==Level.Alarm,"latch alarm");
            r.End=End.Removed;
            Check(Verdict.Analyze(r).Level==Level.Alarm,"alarm not erased on unplug");
        }
        var run=Example();
        run.End=End.Removed;
        Check(Verdict.Analyze(run).Level==Level.Warning,"unplug");
        run.End=End.Stopped;
        Check(Verdict.Analyze(run).Level==Level.Unknown,"stopped");
        run=Example();
        foreach (var s in run.Data) {s.Replace=null;s.Low=null;s.Overload=null;}
        Check(Verdict.Analyze(run).Level==Level.Unknown,"missing alarms");
        run=new Run();
        for (int i=0;i<3;i++) run.Add(new Sample{At=i*2});
        Check(run.End==End.NoData && Verdict.Analyze(run).Level==Level.Unknown,"no data");
        run=new Run();
        run.Add(new Sample {At=2,Error="USB"});
        for (int i=4;i<=30;i+=2) run.Add(Supply(i,true));
        Check(run.Extended && run.End==End.Running && run.Target==90,"auto extends on USB");
        for (int i=32;i<=90;i+=2) run.Add(Supply(i,true));
        Check(run.End==End.Complete && Verdict.Analyze(run).Level==Level.Warning,"auto retains USB issue");
        run=new Run {Mode=Mode.Quick};
        for (int i=0;i<=10;i+=2) run.Add(Supply(i,true));
        Check(run.End==End.Complete && !run.Extended,"quick completes");
        run=new Run {Mode=Mode.Battery};
        run.Add(Supply(0,true));run.Add(Supply(2,false));run.Add(Supply(4,false));run.Add(Supply(6,false));run.Add(Supply(8,true));
        var b=Verdict.Analyze(run).Battery;
        Check(run.End==End.Complete && b.Returned && b.Seconds==4,"measured autonomy");
        run=new Run {Mode=Mode.Battery};
        run.Add(Supply(0,true));run.Add(Supply(2,false));run.Add(Supply(90,false));run.Add(Supply(92,true));
        b=Verdict.Analyze(run).Battery;
        Check(run.End==End.Running && !b.Returned && b.Seconds==0,"no bridging gap");
        run.Add(new Sample {At=94,Low=true,AC=false});
        Check(run.End==End.LowBattery,"low stops recording");
        run=Example();
        Check(Verdict.Analyze(run).Battery.Seconds==0,"estimate is not measurement");
        run.Data[2].Load=120;
        Check(Verdict.Analyze(run).Level!=Level.Alarm,"outlier is not defect");
        run.Data[3].Load=120;
        Check(Verdict.Analyze(run).Level==Level.Warning,"overload reading repeated");
        var next=Example();
        run.Device.Serial=next.Device.Serial="";
        Check(!Report.Same(run,next),"no history by model only");
        run.Tag=next.Tag="A-11";
        Check(Report.Same(run,next),"inventory id");
        next.Device.Serial="different";
        Check(!Report.Same(run,next),"serial mismatch");
        Check(Report.Csv(run).Trim().Split('\n').Length==17,"CSV row count");
    }
}
