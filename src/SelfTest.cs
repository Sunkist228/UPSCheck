using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;

namespace UpsCheck
{
    internal static class QuickTest
    {
        public static string Block(Sample s)
        {
            if (!s.Reliable || s.ViaBatteryDriver) return "Нет надёжных показаний USB HID.";
            if (s.Test!=1 && s.Test!=6) return "Проверьте состояние предыдущего самотеста.";
            if (s.AC!=true || s.Discharging!=false || !(s.Input>0 && s.Output>0) ||
                s.OutOfRange==true || s.Boost==true || s.Buck==true || Evidence.OutsideLimits(s))
                return "Нужно стабильное питание от сети с известным входом и выходом.";
            if (!(s.Charge>=90 && s.Charge<=100) || s.Low!=false || s.Replace==true || s.Missing==true)
                return "Нужны заряд от 90 % и отсутствие предупреждений батареи.";
            if (s.Overload!=false || !(s.Load>=0 && s.Load<=75)) return "Нужна известная нагрузка до 75 % без перегрузки.";
            if (s.Shutdown==true || s.Fault==true || s.OtherAlarm==true || s.Bypass==true || s.Hot==true)
                return "Устройство сообщает о сбое, байпасе или отключении.";
            return "";
        }

        public static bool Ready(Run r)
        {
            if (r==null || r.Mode!=Mode.SelfTest || r.End!=End.Running || r.Demo || r.TestRequested ||
                r.Data.Count!=3 || r.Last.At>15 || r.Last.At-r.Data[0].At<3) return false;
            for (int i=0;i<3;i++)
                if (Block(r.Data[i])!="" || (i>0 && (r.Data[i].At<=r.Data[i-1].At || r.Data[i].At-r.Data[i-1].At>5))) return false;
            return r.Data.Max(s=>s.Load)-r.Data.Min(s=>s.Load)<=5 &&
                r.Data.Max(s=>s.Input)-r.Data.Min(s=>s.Input)<=r.Data.Min(s=>s.Input)*0.05;
        }

        // A stored success alone is never evidence of a test in this run.
        public static int? Result(List<Sample> samples)
        {
            bool running=false;
            Sample prev=null;
            int? result=null;
            foreach (var s in samples)
            {
                if (prev==null || prev.At>=s.At || s.At-prev.At>5 || s.ViaBatteryDriver!=prev.ViaBatteryDriver) running=false;
                if (!s.Reliable || !s.Test.HasValue) running=false;
                else if (s.Test==5) { running=true; result=null; }
                else
                {
                    if (running && s.Test>=1 && s.Test<=4) result=s.Test;
                    else if (s.Test!=result) result=null;
                    running=false;
                }
                prev=s;
            }
            return result;
        }
    }

    internal sealed partial class Hid
    {
        [DllImport("hid.dll")] static extern int HidP_SetUsageValue(int type,ushort page,ushort link,ushort usage,
            uint value,IntPtr data,[In,Out] byte[] bytes,int length);
        [DllImport("hid.dll",SetLastError=true)] static extern byte HidD_SetFeature(SafeFileHandle h,byte[] bytes,int length);

        Field testField;
        public bool TestAvailable { get {return testField!=null;} }

        internal static bool SeparateTest(Field f,Capability[] values,Capability[] buttons)
        {
            var c=f.Cap;
            return f.Type==Feature && f.Code==0x8458 && !f.Flag && (f.Group==0x1c || f.Group==0x24 || f.Group==4)
                && c.Page==0x84 && c.First==0x58 && c.Id!=0 && c.Range==0 && c.Alias==0 && c.Count==1 &&
                c.Bits==8 && c.Min>=0 && c.Min<=1 && c.Max==6 && c.Unit==0 && c.Exponent==0 &&
                values.Count(v=>v.Id==c.Id)==1 && !buttons.Any(b=>b.Id==c.Id);
        }

        void IdentifyTest()
        {
            var fields=Fields.Where(f=>f.Type==Feature && f.Code==0x8458).ToList();
            if (fields.Count!=1 || caps[4]<2) return;
            ushort n=caps[30], m=caps[29];
            var values=new Capability[n];
            var buttons=new Capability[m];
            // Check every capability, including vendor-specific fields ignored by the normal decoder.
            if (HidP_GetValueCaps(Feature,values,ref n,data)!=Success || n!=values.Length ||
                (m!=0 && (HidP_GetButtonCaps(Feature,buttons,ref m,data)!=Success || m!=buttons.Length))) return;
            if (SeparateTest(fields[0],values,buttons)) testField=fields[0];
        }

        internal byte[] PrepareQuickTest()
        {
            if (!TestAvailable || data==IntPtr.Zero) throw new InvalidOperationException("Нет отдельного отчёта Test.");
            var c=testField.Cap;
            var bytes=new byte[caps[4]];
            bytes[0]=c.Id;
            if (HidD_GetFeature(handle,bytes,bytes.Length)==0 || bytes[0]!=c.Id)
                throw new InvalidOperationException("Не удалось повторно прочитать состояние теста.");
            int n=HidP_MaxDataListLength(Feature,data);
            var list=new Datum[n];
            if (HidP_GetData(Feature,list,ref n,data,bytes,bytes.Length)!=Success || n!=1 ||
                list[0].Index!=c.Index || (list[0].Raw!=1 && list[0].Raw!=6))
                throw new InvalidOperationException("Состояние самотеста изменилось или формат неизвестен.");
            // USB HID Power Devices, Test 0x58. Only 1 (quick test) can be requested.
            if (HidP_SetUsageValue(Feature,0x84,c.Link,0x58,1,data,bytes,bytes.Length)!=Success ||
                bytes[0]!=c.Id || HidP_GetData(Feature,list,ref n,data,bytes,bytes.Length)!=Success ||
                n!=1 || list[0].Raw!=1 || list[0].Index!=c.Index)
                throw new InvalidOperationException("Драйвер не подтвердил формат быстрого теста.");
            return bytes;
        }

        internal void RequestQuickTest()
        {
            byte[] bytes=PrepareQuickTest();
            if (HidD_SetFeature(handle,bytes,bytes.Length)==0)
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }
}
