using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace UpsCheck
{
    internal interface ISource : IDisposable
    {
        Device Info { get; }
        Sample Poll();
    }

    internal sealed class Endpoint
    {
        public string Key, HidPath, BatteryPath;
        public static string Base(string path)
        {
            int p=path.LastIndexOf("#{",StringComparison.Ordinal);
            return (p<0?path:path.Substring(0,p)).ToLowerInvariant();
        }
        public static string UsbId(string path)
        {
            var match=Regex.Match(path,@"vid_([a-f0-9]{4})&pid_([a-f0-9]{4})",RegexOptions.IgnoreCase);
            return match.Success ? (match.Groups[1].Value+":"+match.Groups[2].Value).ToUpperInvariant() : "";
        }
        public static List<Endpoint> List()
        {
            var result=Hid.Paths().Select(x=>new Endpoint {HidPath=x,Key=Base(x)}).ToList();
            foreach (var path in Hid.Paths(WindowsBattery.Class))
            {
                string key=Base(path);
                var ep=result.FirstOrDefault(e=>e.Key==key);
                if (ep==null) result.Add(new Endpoint {BatteryPath=path,Key=key});
                else ep.BatteryPath=path;
            }
            return result;
        }
        public ISource Open()
        {
            var hid=HidPath==null ? null : Hid.Open(HidPath);
            if (hid!=null && hid.Fields.Count>0 && BatteryPath==null) return hid;
            var battery=BatteryPath==null ? null : WindowsBattery.Open(BatteryPath);
            if (battery==null) return hid;
            if (hid!=null && hid.Fields.Count>0) return new WithBackup(hid,battery);
            if (hid!=null) hid.Dispose();
            return battery;
        }
    }

    // Both interfaces must have the same Windows device instance. Never associate by VID/PID alone.
    internal sealed class WithBackup : ISource
    {
        readonly ISource primary, fallback;
        public Hid Primary {get {return primary as Hid;}}
        public Device Info {get; private set;}
        public WithBackup(ISource first,ISource second)
        {
            primary=first; fallback=second;
            Info=primary.Info;
        }
        public Sample Poll()
        {
            Sample s=primary.Poll();
            if (s.Live) return s;
            try
            {
                var b=fallback.Poll();
                if (!b.Live) return s;
                b.ViaBatteryDriver=true;
                b.Error=s.Error;
                b.Overload=s.Overload; b.Hot=s.Hot; b.Replace=s.Replace; b.Missing=s.Missing;
                b.Test=s.Test; b.Fault=s.Fault; b.Shutdown=s.Shutdown; b.OutOfRange=s.OutOfRange;
                if (s.Low==true) b.Low=true;
                return b;
            }
            catch (IOException) { return s; }
        }
        public void Dispose() { primary.Dispose(); fallback.Dispose(); }
    }

    // Standard battery miniport fallback. Reject laptop batteries and generic AC adapters.
    internal sealed class WindowsBattery : ISource
    {
        public static readonly Guid Class = new Guid("72631e54-78a4-11d0-bcf7-00aa00b7b32a");
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,int share,IntPtr sa,int disposition,int attr,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle h,uint code,uint[] input,int insize,[Out] byte[] bytes,int size,out int count,IntPtr ov);
        const uint TagQuery=0x294040, InfoQuery=0x294044, StatusQuery=0x29404c;
        readonly SafeFileHandle handle;
        uint tag, full, cycles, design;
        public Device Info { get; private set; }

        WindowsBattery(SafeFileHandle h) { handle=h; }
        byte[] Get(uint code, int size, params uint[] args)
        {
            var buf=new byte[size];
            int count;
            if (!DeviceIoControl(handle,code,args,4*args.Length,buf,size,out count,IntPtr.Zero) || count<=0) return null;
            return count==size ? buf : buf.Take(count).ToArray();
        }
        string Name(uint id)
        {
            var bytes=Get(InfoQuery,512,tag,id,0);
            return bytes==null ? "" : new string(Encoding.Unicode.GetString(bytes).Where(c=>!char.IsControl(c)).ToArray()).Trim();
        }
        public static WindowsBattery Open(string path)
        {
            var h=CreateFile(path,0x80000000,3,IntPtr.Zero,3,0,IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); return null; }
            var b=new WindowsBattery(h);
            try
            {
                var response=b.Get(TagQuery,4,0);
                if (response==null || response.Length!=4 || (b.tag=BitConverter.ToUInt32(response,0))==0) return null;
                var info=b.Get(InfoQuery,36,b.tag,0,0);
                if (info==null || info.Length!=36 || (BitConverter.ToUInt32(info,0)&0x20000000)==0) return null;
                b.full=BitConverter.ToUInt32(info,16);
                if ((BitConverter.ToUInt32(info,0)&0x40000000)==0) b.design=BitConverter.ToUInt32(info,12);
                b.cycles=BitConverter.ToUInt32(info,32);
                b.Info=new Device{Path=path,Usb=Endpoint.UsbId(path),Protocol="Windows Battery",Maker=b.Name(6),Model=b.Name(4),Serial=b.Name(8)};
                return b;
            }
            finally { if (b.Info==null) b.Dispose(); }
        }
        internal static Sample Decode(uint state,uint capacity,uint full,uint mv)
        {
            return new Sample {
                AC=(state&1)!=0, Discharging=(state&2)!=0, Charging=(state&4)!=0, Low=(state&8)!=0,
                Charge=full>0 && full!=uint.MaxValue && capacity<=full ? 100.0*capacity/full : (double?)null,
                Battery=mv>0 && mv<700000 ? mv/1000.0 : (double?)null
            };
        }
        public Sample Poll()
        {
            var data=Get(StatusQuery,16,tag,0,0,0,0);
            if (data==null || data.Length!=16) throw new IOException("Windows не передала состояние ИБП.");
            var s=Decode(BitConverter.ToUInt32(data,0),BitConverter.ToUInt32(data,4),full,BitConverter.ToUInt32(data,8));
            if (design>0 && design!=uint.MaxValue && full>0 && full!=uint.MaxValue)
            {
                s.CapacityUnit="мВт·ч"; s.DesignCapacity=design; s.FullCapacity=full;
            }
            var time=Get(InfoQuery,4,tag,3,0);
            if (time!=null && time.Length==4 && BitConverter.ToUInt32(time,0)<=604800) s.Runtime=BitConverter.ToUInt32(time,0);
            if (cycles>0 && cycles!=uint.MaxValue) s.Cycles=cycles;
            return s;
        }
        public void Dispose() { handle.Dispose(); }
    }
}
