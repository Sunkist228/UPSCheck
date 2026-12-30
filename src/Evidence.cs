using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UpsCheck
{
    // Statistics describe the measurements we actually received. They are not a health score.
    public sealed class Evidence
    {
        public readonly List<string> Warnings=new List<string>();
        public readonly int Clean, AlarmChannels, MissingCharge;
        public readonly double? MedianInput, MedianOutput, MedianBattery, MeanLoad, Ratio, LongestGap;
        public readonly string Autonomy, Capacity, SelfTest, Output, Link, Battery, Conditions;
        public readonly bool FreshPass;
        public readonly double? Drop;
        public static bool OutputDeviation(Sample s)
        {
            return s.Output==0 || (s.RatedOutput>0 && s.Output.HasValue && Math.Abs(s.Output.Value-s.RatedOutput.Value)>s.RatedOutput.Value*0.1);
        }
        public static bool OutsideLimits(Sample s)
        {
            return OutputDeviation(s) ||
                (s.TransferLow>0 && s.TransferHigh>s.TransferLow && (s.Input<s.TransferLow || s.Input>s.TransferHigh)) ||
                (s.RatedOutHz>0 && Math.Abs((s.OutHertz-s.RatedOutHz)??0)>s.RatedOutHz*0.05) ||
                s.Input==0 || s.Battery==0 || s.CapacityRatio<80 || (s.RatedPower>0 && s.Power>s.RatedPower) ||
                (s.RatedVA>0 && s.Apparent>s.RatedVA);
        }
        static bool Repeated(List<Sample> samples,Func<Sample,bool> predicate)
        {
            int n=0;
            Sample prev=null;
            foreach (var s in samples)
            {
                if (prev==null || s.At<=prev.At || s.At-prev.At>5 || s.ViaBatteryDriver!=prev.ViaBatteryDriver) n=0;
                if (!s.Reliable || !predicate(s)) n=0;
                else if (++n>=3) return true;
                prev=s;
            }
            return false;
        }
        internal static double? Median(IEnumerable<double?> values)
        {
            var a=values.Where(v=>v.HasValue).Select(v=>v.Value).OrderBy(v=>v).ToArray();
            return a.Length==0 ? (double?)null : (a[(a.Length-1)/2]+a[a.Length/2])/2;
        }
        public static string Decimal(double? v,string unit)
        {
            return v.HasValue ? v.Value.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"))+" "+unit : "—";
        }
        public Evidence(Run run,Observation b)
        {
            var d=run.Data;
            var clean=d.Where(x=>x.Reliable).ToList();
            Clean=clean.Count;
            MissingCharge=d.Count(x=>!x.Charge.HasValue);
            MedianInput=Median(clean.Select(x=>x.Input));
            MedianOutput=Median(clean.Select(x=>x.Output));
            MedianBattery=Median(clean.Select(x=>x.Battery));
            MeanLoad=clean.Average(x=>x.Load);
            Ratio=Median(clean.Select(x=>x.CapacityRatio));
            if(d.Count>1) LongestGap=d.Skip(1).Select((x,i)=>x.At-d[i].At).Max();
            Link=Clean+" из "+d.Count+" без ошибок";
            var channels=new Func<Sample,bool?>[]{s=>s.Low,s=>s.Replace,s=>s.Missing,s=>s.Overload,s=>s.Hot,s=>s.Fault,s=>s.Shutdown,s=>s.OutOfRange};
            AlarmChannels=channels.Count(signal=>clean.Any(s=>signal(s).HasValue));
            FreshPass=QuickTest.Result(d)==1;
            SelfTest=FreshPass ? "Пройден в этой проверке" :
                run.Last.Test==1 ? "Пройден ранее, дата неизвестна" : run.Last.TestState;
            if (Repeated(d,s=>s.RatedPower>0 && s.Power>s.RatedPower))
                Warnings.Add("Активная мощность устойчиво выше номинала ИБП.");
            if (Repeated(d,s=>s.RatedVA>0 && s.Apparent>s.RatedVA))
                Warnings.Add("Полная мощность устойчиво выше номинала в В·А.");
            if (Repeated(d,s=>s.TransferLow>0 && s.TransferHigh>s.TransferLow && s.AC==true && (s.Input<s.TransferLow || s.Input>s.TransferHigh)))
                Warnings.Add("При работе от сети входное напряжение за порогами переключения ИБП. Проверьте сеть и режим AVR.");
            bool abnormal=Repeated(d,OutputDeviation);
            if (abnormal) Warnings.Add("Повторное отсутствие напряжения или отклонение выхода более чем на 10 % от переданного номинала. Сверьте с паспортом модели.");
            if (Repeated(d,x=>x.RatedOutHz>0 && Math.Abs((x.OutHertz-x.RatedOutHz)??0)>x.RatedOutHz*0.05))
                Warnings.Add("Выходная частота отклоняется от номинала больше чем на 5 %. Сверьте с паспортом.");
            if (Repeated(d,s=>s.CapacityRatio<80))
                Warnings.Add("По данным контроллера полная ёмкость ниже 80 % проектной. Подтвердите результат на стенде.");
            if (Repeated(d,s=>s.Full==true && s.Charge<85 && s.Discharging!=true))
                Warnings.Add("Признак полного заряда расходится с процентом заряда. Проверьте данные контроллера.");
            if (Repeated(d,s=>s.Output>0 && s.Power>0 && s.Apparent>0 && s.Power>s.Apparent*1.1))
                Warnings.Add("Активная мощность превышает полную. Проверьте единицы измерения и драйвер.");
            if (Repeated(d,s=>s.Power>0 && s.Output==0))
                Warnings.Add("ИБП одновременно передаёт потребление мощности и 0 В на выходе.");
            if (Repeated(d,s=>s.AC==true && s.Input==0))
                Warnings.Add("ИБП сообщает о работе от сети при 0 В на входе. Проверьте показания.");
            if (Repeated(d,s=>s.Battery==0))
                Warnings.Add("Контроллер передаёт 0 В на батарее. Проверьте АКБ и поддержку измерения напряжения.");
            if (d.Count>=4 && clean.Count(s=>s.Charge.HasValue && s.HasAlarms && (s.AC.HasValue || s.Discharging.HasValue))<d.Count*0.8 &&
                clean.Any(s=>s.Charge.HasValue && s.HasAlarms && (s.AC.HasValue || s.Discharging.HasValue)))
                Warnings.Add("Заряд, режим питания и сигналы тревог доступны вместе менее чем в 80 % опросов.");
            if (clean.Count>=3 && clean.All(s=>s.Mains) && clean.Last().Charge<=clean.First().Charge-5 &&
                clean.Take(2).All(s=>s.Charge>=clean.First().Charge-1) && clean.Skip(clean.Count-2).All(s=>s.Charge<=clean.First().Charge-5))
                Warnings.Add("При питании от сети заряд снизился минимум на 5 процентных пунктов. Проверьте зарядное устройство и показания АКБ.");
            Output=abnormal ? "Проверьте напряжение" : !MedianOutput.HasValue ? "Нет данных о выходе" :
                Format.Num(MedianOutput,"В")+" · медиана";
            Capacity=Ratio.HasValue ? Format.Num(Ratio,"%")+" от проектной, оценка контроллера" : "Нет абсолютных данных о ёмкости";
            Battery=run.Last.Replace==true ? "Запрошена замена АКБ" :
                run.Last.Missing==true ? "Батарея не обнаружена" :
                run.Last.Charge.HasValue ? "Заряд "+Format.Num(run.Last.Charge,"%")+" · "+Format.Num(run.Last.Battery,"В") : "Заряд не передан";
            Drop=b.BeforeBattery>=b.MinBattery ? b.BeforeBattery-b.MinBattery : null;
            Autonomy=b.Seconds<=0 ? "Не измерялась" : Format.Time(b.Seconds)+(b.Controlled ? " под нагрузкой" : " · неполные условия");
            Conditions=b.Seconds<=0 ? "Не зафиксирован непрерывный разряд." :
                !b.LongestReturned ? "Для этого интервала не подтверждены оба перехода питания." :
                !b.KnownOutput ? "Выход под нагрузкой не подтверждён." :
                !b.StableLoad ? "Нагрузка мала, неизвестна или менялась." :
                b.Seconds<60 ? "Интервал короче 60 секунд." : "Есть интервал от 60 секунд при стабильной нагрузке.";
        }
    }
}
