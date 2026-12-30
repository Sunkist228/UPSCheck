using System;
using System.Collections.Generic;
using System.Linq;

namespace UpsCheck
{
    // One independent observation. Never fill gaps from a previous poll.
    public sealed class Sample
    {
        public double At;
        public double? MeterWatts, MeterOutput;
        public double? Input, Output, Battery, Charge, Load, Runtime, Power, Temp, Hertz, OutHertz;
        public double? RatedPower, RatedBattery, RatedInput, Cycles;
        public double? RatedOutput, RatedOutHz, RatedVA, Apparent, OutAmps, TransferLow, TransferHigh;
        public double? DesignCapacity, FullCapacity, ChargeError;
        public string CapacityUnit;
        public double? CapacityRatio
        {
            get
            {
                if ((CapacityUnit!="мА·ч" && CapacityUnit!="мВт·ч") || !(DesignCapacity>100) ||
                    !(FullCapacity>0) || FullCapacity>DesignCapacity*1.3) return null;
                return 100*FullCapacity/DesignCapacity;
            }
        }
        public int? Test;
        public bool? AC, Charging, Discharging, Low, Replace, Overload, Hot, Fault, Missing, Shutdown,
            OutOfRange, Lost, Boost, Buck, Full, OtherAlarm, Bypass;
        public string Error = "";
        public bool ViaBatteryDriver;
        public bool Live
        {
            get { return Input.HasValue || Output.HasValue || Charge.HasValue || Battery.HasValue ||
                Load.HasValue || Runtime.HasValue || Power.HasValue || AC.HasValue || Discharging.HasValue; }
        }
        public bool HasAlarms
        {
            get { return Low.HasValue || Replace.HasValue || Overload.HasValue || Fault.HasValue ||
                Hot.HasValue || Missing.HasValue || Shutdown.HasValue || OutOfRange.HasValue; }
        }
        public bool Reliable {get {return Live && Lost!=true && string.IsNullOrEmpty(Error);}}
        public bool OnBattery { get { return Discharging == true && AC != true && Charging != true && Missing != true; } }
        public bool Mains { get { return AC == true && Discharging != true; } }
        public string Source
        {
            get
            {
                if (AC == true && Discharging == true) return "Сеть и разряд";
                if (OnBattery) return "От батареи";
                if (Mains) return "От сети";
                if (AC == false) return "Сети нет";
                return "Нет данных";
            }
        }
        public string BatteryState
        {
            get
            {
                if (Missing == true) return "Нет батареи";
                if (Replace == true) return "Нужна замена";
                if (Low == true) return "Низкий заряд";
                if (Charging == true && Discharging == true) return "Проверить данные";
                if (Discharging == true) return "Разряд";
                if (Charging == true) return "Зарядка";
                if (Full == true || Charge == 100) return "Заряжена";
                return "—";
            }
        }
        public string TestState
        {
            get
            {
                switch (Test)
                {
                    case 1: return "Пройден";
                    case 2: return "Предупреждение";
                    case 3: return "Ошибка";
                    case 4: return "Прерван";
                    case 5: return "Выполняется";
                    case 6: return "Не запускался";
                    default: return "Нет данных";
                }
            }
        }
    }

    internal static class Telemetry
    {
        // USB-IF HID Power Devices, tables 1–3. Read only the measurement and status reports.
        static readonly HashSet<int> wanted = new HashSet<int> {
            0x8430,0x8431,0x8432,0x8433,0x8434,0x8435,0x8436,0x8440,0x8442,0x8443,0x8444,
            0x8453,0x8454,0x8458,0x8462,0x8463,
            0x8464,0x8465,0x8466,0x8467,0x8468,0x8469,0x846e,0x846f,0x8473,
            0x852c,0x8542,0x8543,0x8544,0x8545,0x8546,0x8547,0x854b,0x8564,0x8566,
            0x8563,0x8567,0x8568,0x856b,0x8583,0x85d0,0x85d1,0x85d5
        };

        public static Sample Poll(Hid hid) { return Decode(hid.Read(f => wanted.Contains(f.Code))); }

        internal static double Scale(uint raw, Capability c)
        {
            int exp = (int)(c.Exponent & 15);
            if (exp > 7) exp -= 16;
            // HID uses centimetres and grams. A volt, watt or VA has exponent 7.
            if (c.Unit == 0xf0d121 || c.Unit == 0xd121) exp -= 7;
            double v = raw;
            if (c.PhysicalMax > c.PhysicalMin && c.Max > c.Min && c.Min >= 0 &&
                raw >= c.Min && raw <= c.Max)
                v = c.PhysicalMin + (raw - c.Min) * ((double)c.PhysicalMax - c.PhysicalMin) / (c.Max - c.Min);
            return v * Math.Pow(10, exp);
        }

        static double? Range(double? v, double min, double max)
        {
            return v >= min && v <= max ? v : null;
        }

        sealed class Reading
        {
            readonly Frame frame;
            public Reading(Frame f) { frame = f; }
            public Field Find(int code, params int[] groups)
            {
                foreach (int group in groups)
                {
                    Field match = frame.Values.Keys.FirstOrDefault(x=>x.Code == code && x.Group == group);
                    if (match != null) return match;
                }
                return groups.Length == 0 ? frame.Values.Keys.FirstOrDefault(x=>x.Code == code) : null;
            }
            public double? Value(int code, params int[] groups)
            {
                Field f = Find(code,groups);
                if (f == null) return null;
                uint raw = frame.Values[f];
                if (raw == uint.MaxValue || raw == 65535 || (f.Cap.HasNull!=0 && f.Cap.Max > 0 && raw>f.Cap.Max)) return null;
                if (f.Cap.Unit == 0 && (code == 0x8568 || code == 0x856b || code == 0x8458)) return raw;
                return Scale(raw, f.Cap);
            }
            // Alarm bits may be exposed both by the UPS and a subassembly.
            public bool? Bit(bool active, params int[] codes)
            {
                bool? value = null;
                foreach (var kv in frame.Values)
                    if (codes.Contains(kv.Key.Code) && kv.Value <= 1)
                    {
                        if ((kv.Value == 1) == active) return true;
                        value = false;
                    }
                return value;
            }
            public bool? State(int code)
            {
                var field = Find(code,0x24) ?? Find(code);
                if (field == null || frame.Values[field] > 1) return null;
                return frame.Values[field] == 1;
            }
            public double? Charge()
            {
                double? relative = Range(Value(0x8564),0,100);
                if (relative.HasValue) return relative;
                Field f = Find(0x8566,0x24) ?? Find(0x8566);
                if (f == null) return null;
                double? remaining = Value(0x8566,f.Group);
                double? full = Value(0x8567,f.Group);
                double? mode = Value(0x852c,f.Group) ?? Value(0x852c);
                if (mode == 3) return null; // Boolean capacity
                if (mode == 2 || (!mode.HasValue && (f.Cap.Max == 100 || full == 100)))
                    return Range(remaining,0,100);
                return full > 0 ? Range(remaining * 100.0 / full,0,100) : null;
            }
            public void Capacity(Sample sample)
            {
                var f=Find(0x8567,0x24,0x12,0x10);
                if(f==null) return;
                int group=f.Group;
                var design=Find(0x8583,group);
                var mode=Value(0x852c,group);
                if (design==null || (mode!=0 && mode!=1) || f.Cap.Unit!=design.Cap.Unit ||
                    f.Cap.Exponent!=design.Cap.Exponent || f.Cap.Unit!=0 || f.Cap.Exponent!=0) return;
                sample.FullCapacity=Range(Value(0x8567,group),1,100000000);
                sample.DesignCapacity=Range(Value(0x8583,group),1,100000000);
                sample.CapacityUnit=mode==0 ? "мА·ч" : "мВт·ч";
            }
        }

        internal static Sample Decode(Frame frame)
        {
            var r = new Reading(frame);
            const int input=0x1a, output=0x1c, battery=0x12, system=0x10, summary=0x24;
            double? nominal = Range(r.Value(0x8440,battery,system,summary),1,600);
            double? volts = Range(r.Value(0x8430,battery,system,summary),0,700);
            if (nominal.HasValue && volts > 2 * nominal) volts = null;
            // Unqualified PowerSummary voltage on non-conforming models can be mains voltage.
            if (!nominal.HasValue && volts > 96 && r.Find(0x8430,battery,system)==null) volts = null;
            double? kelvin = r.Value(0x8436);
            var sample=new Sample {
                Input=Range(r.Value(0x8430,input),0,600), Output=Range(r.Value(0x8430,output),0,600),
                Battery=volts, RatedBattery=nominal, RatedInput=Range(r.Value(0x8440,input),50,600),
                Load=Range(r.Value(0x8435,output,summary) ?? r.Value(0x8435),0,200),
                Power=Range(r.Value(0x8434,output,summary),0,1000000),
                RatedPower=Range(r.Value(0x8444,output,summary) ?? r.Value(0x8444),1,1000000),
                RatedOutput=Range(r.Value(0x8440,output),50,600), RatedOutHz=Range(r.Value(0x8442,output),40,400),
                Apparent=Range(r.Value(0x8433,output,summary),0,1000000),RatedVA=Range(r.Value(0x8443,output,summary),1,1000000),
                TransferLow=Range(r.Value(0x8453,input,output),30,600),TransferHigh=Range(r.Value(0x8454,input,output),50,650),
                OutAmps=Range(r.Value(0x8431,output),0,10000),ChargeError=Range(r.Value(0x8563),0,100),
                Charge=r.Charge(), Runtime=Range(r.Value(0x8568),0,604800),
                Hertz=Range(r.Value(0x8432,input),0,500), OutHertz=Range(r.Value(0x8432,output),0,500),
                Cycles=Range(r.Value(0x856b),0,65534), Temp=Range(kelvin-273.15,-50,125),
                Test=(int?)Range(r.Value(0x8458),1,6), AC=r.State(0x85d0), Charging=r.State(0x8544),
                Discharging=r.State(0x8545), Full=r.State(0x8546),
                Low=r.Bit(true,0x8542,0x8543,0x8547), Replace=r.Bit(true,0x854b),
                Missing=r.Bit(false,0x85d1), Fault=r.Bit(true,0x8462,0x8466),
                Overload=r.Bit(true,0x8465), Hot=r.Bit(true,0x8467,0x85d5),
                Shutdown=r.Bit(true,0x8468,0x8469), OutOfRange=r.Bit(true,0x8463,0x8464),
                Lost=r.Bit(true,0x8473), Boost=r.Bit(true,0x846e), Buck=r.Bit(true,0x846f),
                Error=string.Join(" · ",frame.Errors.Distinct().Take(3))
            };
            r.Capacity(sample);
            return sample;
        }
    }
}
