using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace UpsCheck
{
    internal sealed class Megatec : ISource
    {
        readonly SerialPort port;
        public Device Info { get; private set; }

        public Megatec(string name, int baud)
        {
            if (!Regex.IsMatch(name,@"^COM[1-9]\d{0,3}$") || !SerialPort.GetPortNames().Contains(name))
                throw new IOException("Порт не найден.");
            port=new SerialPort(name,baud,Parity.None,8,StopBits.One) { ReadTimeout=1500, WriteTimeout=800 };
            try
            {
                port.Open();
                Poll(); // validate before accepting this user-selected port
                Info=new Device {Model="Megatec Q1", Maker="", Serial="", Path="com:"+name, Usb=name, Protocol="USB–COM · "+baud};
            }
            catch { port.Dispose(); throw; }
        }

        public Sample Poll()
        {
            port.DiscardInBuffer();
            port.Write("Q1\r");
            var buffer=new StringBuilder();
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while (buffer.Length<120 && timer.ElapsedMilliseconds<2500)
            {
                int c=port.ReadByte();
                if (c==13) return Parse(buffer.ToString());
                if (c!=10) buffer.Append((char)c);
            }
            throw new InvalidDataException("Нет полного ответа на Q1.");
        }
        internal static Sample Parse(string line)
        {
            var fields=line.Trim().TrimEnd('\r').Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length!=8 || !fields[0].StartsWith("(") || !Regex.IsMatch(fields[7],"^[01]{8}$"))
                throw new InvalidDataException("Устройство не ответило в формате Megatec Q1.");
            fields[0]=fields[0].Substring(1);
            var values=new double[7];
            for (int i=0;i<7;i++)
                if (!double.TryParse(fields[i],NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,out values[i]) || double.IsNaN(values[i]) || values[i]<(i==6?-50:0) ||
                    values[i]>(i==3 ? 200 : i==6 ? 150 : 700))
                    throw new InvalidDataException("Недопустимое значение в ответе Q1.");
            string bits=fields[7];
            return new Sample {Input=values[0],Output=values[2],Load=values[3],Hertz=values[4],
                Battery=values[5],Temp=values[6],AC=bits[0]=='0',Discharging=bits[0]=='1',Low=bits[1]=='1',
                Fault=bits[3]=='1',Test=bits[5]=='1'?5:(int?)null,Shutdown=bits[6]=='1'};
        }
        public void Dispose() { port.Dispose(); }
    }

    // Local upsd only. All network requests are read-only LIST operations.
    internal sealed class Nut : ISource
    {
        readonly string name;
        public Device Info { get; private set; }

        public Nut(string id)
        {
            if (!ValidName(id)) throw new InvalidDataException("Некорректное имя ИБП в NUT.");
            name=id;
            Info=Identity(id,Read(id));
        }
        static bool ValidName(string id) { return Regex.IsMatch(id,@"\A[A-Za-z0-9._:-]{1,80}\z"); }
        internal static List<string> List(string subject,int port=3493)
        {
            if (subject!="UPS" && (!subject.StartsWith("VAR ") || !ValidName(subject.Substring(4))))
                throw new InvalidDataException("Некорректный запрос списка NUT.");
            using (var client=new TcpClient())
            {
                var connecting=client.ConnectAsync(IPAddress.Loopback,port);
                if (!connecting.Wait(1500)) throw new IOException("Нет соединения с локальным NUT.");
                client.ReceiveTimeout=1800;
                client.SendTimeout=1500;
                using (var stream=client.GetStream())
                {
                    byte[] command=Encoding.ASCII.GetBytes("LIST "+subject+"\n");
                    stream.Write(command,0,command.Length);
                    var lines=new List<string>();
                    var data=new List<byte>();
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    bool started=false;
                    while (lines.Count<1024 && data.Count<4096 && timer.ElapsedMilliseconds<4000)
                    {
                        int c=stream.ReadByte();
                        if (c<0) break;
                        if (c!=10) { data.Add((byte)c); continue; }
                        string line=Encoding.UTF8.GetString(data.ToArray()).TrimEnd('\r');
                        data.Clear();
                        if (line.StartsWith("ERR ")) throw new IOException("NUT · "+line);
                        if (!started)
                        {
                            if (line!="BEGIN LIST "+subject) break;
                            started=true;
                        }
                        else if (line=="END LIST "+subject) return lines;
                        else lines.Add(line);
                    }
                }
            }
            throw new IOException("Неполный ответ NUT.");
        }
        public static string[] Names()
        {
            return List("UPS").Where(x=>x.StartsWith("UPS ")).Select(x=>x.Split(' ')[1]).Where(ValidName).Distinct().ToArray();
        }
        static Dictionary<string,string> Read(string id) { return Parse(id,List("VAR "+id)); }

        internal static Dictionary<string,string> Parse(string id,IEnumerable<string> lines)
        {
            var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string start="VAR "+id+" ";
            foreach (string line in lines)
            {
                if (!line.StartsWith(start,StringComparison.Ordinal)) continue;
                int index=line.IndexOf(' ',start.Length);
                if (index<=start.Length || line.Length<index+3 || line[index+1]!='"' || !line.EndsWith("\"")) continue;
                string value=line.Substring(index+2,line.Length-index-3).Replace("\\\"","\"").Replace("\\\\","\\");
                map[line.Substring(start.Length,index-start.Length)]=new string(value.Where(c=>!char.IsControl(c)).ToArray());
            }
            return map;
        }

        static string Get(Dictionary<string,string> vars,params string[] keys)
        {
            foreach (string key in keys) if (vars.ContainsKey(key)) return vars[key];
            return "";
        }

        static Device Identity(string name, Dictionary<string,string> vars)
        {
            string model=Get(vars,"device.model","ups.model");
            return new Device {Path="nut:"+name,Usb=name,Protocol="NUT",Maker=Get(vars,"device.mfr","ups.mfr"),
                Model=string.IsNullOrWhiteSpace(model) ? name : model, Serial=Get(vars,"device.serial","ups.serial")};
        }
        static double? Number(Dictionary<string,string> vars,string key,double max,double min=0)
        {
            double v;
            return double.TryParse(Get(vars,key),NumberStyles.Float,CultureInfo.InvariantCulture,out v) && v>=min && v<=max ? v : (double?)null;
        }
        internal static Sample Decode(Dictionary<string,string> vars)
        {
            var status=new HashSet<string>(Get(vars,"ups.status").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
            bool valid=status.Count>0 && !status.Contains("WAIT") && !status.Contains("OFFLINE");
            Func<string,bool?> flag=code=>valid ? status.Contains(code) : (bool?)null;
            bool ob=flag("OB")==true;
            string test=Get(vars,"ups.test.result").ToLowerInvariant();
            return new Sample {
                AC=flag("OL")==true ? true : ob ? false : (bool?)null,
                Charging=flag("CHRG"), Discharging=ob ? true : flag("DISCHRG"),
                Replace=flag("RB"), Low=flag("LB"), Overload=flag("OVER"), Shutdown=flag("FSD"),
                Boost=flag("BOOST"), Buck=flag("TRIM"), Lost=flag("NOCOMM")==true || status.Contains("OFFLINE") || status.Contains("WAIT"),
                OtherAlarm=flag("ALARM")==true || flag("OFF")==true || !string.IsNullOrWhiteSpace(Get(vars,"ups.alarm")),
                Bypass=flag("BYPASS"),
                Test=test.Contains("in progress") ? 5 : test.Contains("abort") ? 4 :
                    test.Contains("fail") || test.Contains("error") ? 3 : test.Contains("warn") ? 2 : test.Contains("passed") ? 1 : (int?)null,
                Charge=Number(vars,"battery.charge",100), Runtime=Number(vars,"battery.runtime",604800),
                Battery=Number(vars,"battery.voltage",700), RatedBattery=Number(vars,"battery.voltage.nominal",700),
                Cycles=Number(vars,"battery.cycles",1000000), Load=Number(vars,"ups.load",250),
                Power=Number(vars,"ups.realpower",1000000), RatedPower=Number(vars,"ups.realpower.nominal",1000000),
                RatedOutput=Number(vars,"output.voltage.nominal",600,50),RatedOutHz=Number(vars,"output.frequency.nominal",400,40),
                OutAmps=Number(vars,"output.current",10000),Apparent=Number(vars,"ups.power",1000000),
                RatedVA=Number(vars,"ups.power.nominal",1000000,1),TransferLow=Number(vars,"input.transfer.low",600,30),
                TransferHigh=Number(vars,"input.transfer.high",650,50),
                Temp=Number(vars,"ups.temperature",150,-50), Input=Number(vars,"input.voltage",600),
                Output=Number(vars,"output.voltage",600), RatedInput=Number(vars,"input.voltage.nominal",600),
                Hertz=Number(vars,"input.frequency",500), OutHertz=Number(vars,"output.frequency",500)
            };
        }

        public Sample Poll()
        {
            var vars=Read(name);
            var device=Identity(name,vars);
            if (device.Model!=Info.Model || device.Serial!=Info.Serial) throw new IOException("В NUT сменился ИБП. Подключите источник заново.");
            return Decode(vars);
        }
        public void Dispose() {}
    }
}
