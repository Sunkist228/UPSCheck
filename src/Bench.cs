using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UpsCheck
{
    // One session per physical station. The driver receives requests, never HID commands.
    // A future driver must implement its own interlocks and an independent restore watchdog.
    internal interface IBenchPort
    {
        int Station {get;}
        string Source {get;}
        void ReadMeter(Sample sample);
        void Request(BenchRequest action);
    }

    public enum BenchRequest { Monitor, SimulateOutage, RestoreSupply, EndSession }
    public enum BenchPhase { Check, Ready, Discharge, Restore, Finished, Interrupted }
    public sealed class LoadTrial
    {
        public int Station;
        public string Driver="Ручной стенд";
        public double Watts;
        public double[] BranchWatts;
        public bool SplitLoad {get {return BranchWatts!=null && BranchWatts.Length==2;}}
        public static string PowerText(double value)
        {
            return value.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU"));
        }
        public string EnteredPower
        {
            get
            {
                var total=PowerText(Watts)+" Вт";
                return SplitLoad ? PowerText(BranchWatts[0])+" + "+PowerText(BranchWatts[1])+" = "+total : total;
            }
        }
        // Both wattmeters must measure separate AC loads on the same UPS.
        public bool SetPower(string input)
        {
            if (Phase!=BenchPhase.Check) return false;
            var parts=(input??"").Split('+');
            if (parts.Length>2) return false;
            var watts=new double[parts.Length];
            decimal total=0;
            for (int i=0;i<parts.Length;i++)
            {
                decimal value;
                var text=parts[i].Trim().Replace(',','.');
                if (!decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out value) ||
                    value<=0 || value>1000000 || decimal.Round(value,3)!=value) return false;
                watts[i]=(double)value;
                total+=value;
            }
            if (total<1 || total>1000000) return false;
            Watts=(double)total;
            BranchWatts=parts.Length==2 ? watts : null;
            return true;
        }
        public int MinimumSeconds, ReferenceSeconds;
        public bool UntilLow;
        public bool Confirmed;
        public BenchPhase Phase;
        public string Issue="";
        public double StartAt, CutAt, Seconds;
        public bool HitLow, Reached, Restored;
        public double? MinLoad,MaxLoad,MinPower,MaxPower,MeasuredWh;
        public int Points,PowerPoints,LoadPoints,OutputPoints;
        public bool ExternalPower;
        public string Method {get {return UntilLow ? "До низкого заряда" : "Выдержка "+Format.Time(MinimumSeconds);}}
        public double? EstimateWh {get {return Seconds>0 && !MeasuredWh.HasValue ? Watts*Seconds/3600 : (double?)null;}}
        public bool Valid {get {return Phase==BenchPhase.Finished && Restored && Confirmed && Reached &&
            Points>=2 && Seconds>0 && string.IsNullOrEmpty(Issue);}}
        public bool Comparable {get {return Valid && UntilLow && HitLow && OutputPoints==Points &&
            ((PowerPoints==Points && MinPower>=Watts*.95 && MaxPower<=Watts*1.05) ||
             (PowerPoints==0 && LoadPoints==Points && MinLoad>=15 && MaxLoad-MinLoad<=5));}}
        public double? Ratio {get {return Comparable && ReferenceSeconds>0 ? Seconds*100/ReferenceSeconds : (double?)null;}}
        public bool PassedTime {get {return Valid && !UntilLow && Seconds>=MinimumSeconds;}}
        public bool DataLimited {get {return OutputPoints!=Points || (PowerPoints!=Points && (LoadPoints!=Points || MinLoad<15));}}
        public double Limit {get {return UntilLow ? 3600 : MinimumSeconds+30;}}
        public string Result
        {
            get
            {
                if (!Valid) return "Замер не подтверждён";
                if (!UntilLow) return PassedTime ? "Время выдержано" : "Не выдержал время";
                if (!Comparable) return "Сравнение недоступно";
                if (!Ratio.HasValue) return "Автономность измерена";
                return Ratio<80 ? "Проверить АКБ" : "От 80 % эталона";
            }
        }
        public string Energy
        {
            get
            {
                if (MeasuredWh.HasValue) return Evidence.Decimal(MeasuredWh,"Вт·ч")+(ExternalPower ? " по прибору" : " по данным ИБП");
                return EstimateWh.HasValue ? "≈ "+Evidence.Decimal(EstimateWh,"Вт·ч")+" по введённым Вт" : "—";
            }
        }
        public string Details
        {
            get
            {
                if (!Valid) return string.IsNullOrEmpty(Issue) ? "Для вывода нужны разряд и подтверждённый возврат сети." : Issue;
                var desc=Format.Time(Seconds)+" при "+Format.Num(Watts,"Вт")+" (ввод оператора). ";
                if (!UntilLow && DataLimited && PassedTime) return desc+"Интервал записан, данных о выходе или нагрузке недостаточно.";
                if (!UntilLow) return desc+(PassedTime ? "Минимум выдержан. Остаточная ёмкость неизвестна." :
                    "Низкий заряд до заданного времени. Проверьте АКБ и нагрузку.");
                if (!Comparable) return desc+"Недостаточно данных о постоянстве нагрузки или выходном напряжении.";
                if (!Ratio.HasValue) return desc+"До сигнала низкого заряда. Эталон не задан.";
                return desc+Format.Num(Ratio,"%")+" времени эталона. "+(Ratio<80 ?
                    "Проверьте АКБ после заряда." : "Оценка относится к автономности ИБП.");
            }
        }
        public string Prompt
        {
            get
            {
                switch (Phase)
                {
                    case BenchPhase.Check: return "Проверка сети, нагрузки и АКБ. Сохраните питание от сети.";
                    case BenchPhase.Ready: return "Можно имитировать пропадание сети на входе ИБП штатным переключателем стенда.";
                    case BenchPhase.Discharge: return "Идёт разряд. Контролируйте нагрузку и индикацию ИБП.";
                    case BenchPhase.Restore: return "Восстановите сеть сейчас. "+(HitLow?"Сигнал низкого заряда.":"Время выдержано.");
                    case BenchPhase.Finished: return Details;
                    default: return (Restored ? "" : "Проверьте возврат сети! ")+Issue;
                }
            }
        }
        public static bool TimeInput(string value,out int seconds)
        {
            seconds=0;
            var t=(value??"").Trim().Split(':');
            int m,s=0;
            if (t.Length>2 || !int.TryParse(t[0],NumberStyles.None,CultureInfo.InvariantCulture,out m) || m>60 ||
                (t.Length==2 && (t[1].Length!=2 || !int.TryParse(t[1],NumberStyles.None,CultureInfo.InvariantCulture,out s) || s>59))) return false;
            seconds=m*60+s;
            return seconds>=1 && seconds<=3600;
        }
        public string Invalid()
        {
            if (Station<1 || Station>4 || !Confirmed) return "Подтвердите готовность отдельного стенда и нагрузку.";
            if (!(Watts>=1 && Watts<=1000000)) return "Введите мощность нагрузки в ваттах.";
            if (UntilLow ? ReferenceSeconds<0 || ReferenceSeconds>3600 : MinimumSeconds<60 || MinimumSeconds>3600)
                return "Проверьте время в формате мин:сс. Выдержка от 1 до 60 минут.";
            return "";
        }

        public void Interrupt(string reason)
        {
            Phase=BenchPhase.Interrupted;
            Issue=reason;
        }
        public void Apply(Verdict v,Run run)
        {
            if (run.End==End.Running) return;
            v.Notes.Add("Время до сигнала и энергия на выходе не определяют ёмкость АКБ в А·ч.");
            if (Valid && DataLimited) v.Notes.Add("ИБП не подтверждает стабильную нагрузку или выход на всём интервале.");
            if (v.Level==Level.Alarm || v.Level==Level.Warning)
            {
                if (Details!=v.Advice) v.Notes.Add(Details);
                return;
            }
            v.Head=DataLimited && PassedTime ? "Мало данных" : Result;
            v.Advice=Details;
            if (!Valid || run.End!=End.Complete) v.Level=Level.Unknown;
            else if ((!UntilLow && !PassedTime) || Ratio<80) v.Level=Level.Warning;
            else if (DataLimited || (UntilLow && !Comparable)) v.Level=Level.Unknown;
            else if (v.Level==Level.Calm && UntilLow && !Ratio.HasValue) v.Level=Level.Unknown;
        }
    }

    internal sealed class ManualBench : IBenchPort
    {
        public int Station {get;private set;}
        public string Source {get {return "Ручной стенд";}}
        public BenchRequest Last {get;private set;}
        public ManualBench(int station) { Station=station; }
        public void ReadMeter(Sample sample) {}
        public void Request(BenchRequest action) {Last=action;}
    }

    internal sealed class BenchSession
    {
        readonly LoadTrial trial;
        readonly IBenchPort port;
        bool closed;
        public BenchSession(LoadTrial plan,IBenchPort driver)
        {
            if (plan.Invalid()!="" || plan.Station!=driver.Station || plan.Phase!=BenchPhase.Check)
                throw new ArgumentException("Неверное место или параметры испытания.");
            trial=plan;
            port=driver;
            trial.Driver=driver.Source;
            port.Request(BenchRequest.Monitor);
        }
        public Sample Poll(ISource source)
        {
            var sample=source.Poll();
            port.ReadMeter(sample);
            return sample;
        }
        public void Close(string reason)
        {
            if (closed) return;
            closed=true;
            if (trial.Phase!=BenchPhase.Finished && trial.Phase!=BenchPhase.Interrupted) trial.Interrupt(reason);
            try
            {
                if (!trial.Restored) port.Request(BenchRequest.RestoreSupply);
            }
            finally {port.Request(BenchRequest.EndSession);}
        }
        void Reject(Run r,string cause,End end=End.Stopped)
        {
            trial.Interrupt(cause);
            r.End=end;
        }
        public void Step(Run r)
        {
            if (closed || r.End!=End.Running || r.Bench!=trial) return;
            var s=r.Last;
            int n=r.Data.Count;
            var p=n>1 ? r.Data[n-2] : null;
            var t=trial;
            if (!s.Reliable || (p!=null && (s.At<=p.At || s.At-p.At>5 || s.ViaBatteryDriver!=p.ViaBatteryDriver)))
            { Reject(r,"Разрыв данных или смена источника. Проверьте питание и USB.",End.NoData);return; }
            if (s.Overload==true || s.Replace==true || s.Fault==true || s.Bypass==true || s.Hot==true ||
                s.Missing==true || s.Shutdown==true || s.OtherAlarm==true || s.OutOfRange==true ||
                s.Test==5 || s.Test==3 || s.Load>100 || s.Charging==true && s.Discharging==true ||
                s.Battery==0 || Evidence.OutputDeviation(s) || s.RatedPower>0 && (t.Watts>s.RatedPower || s.Power>s.RatedPower))
            { Reject(r,"Авария, самотест, недопустимая нагрузка или некорректный выход.");return; }
            if (t.Phase==BenchPhase.Restore)
            {
                if (s.Mains)
                {
                    t.Restored=true;
                    if (t.Points<2 || t.Seconds<=0) {Reject(r,"Разряд слишком короткий. Проверьте АКБ.");return;}
                    t.Phase=BenchPhase.Finished;
                    r.End=End.Complete;
                }
                else if (s.At-t.CutAt>=45) Reject(r,"Возврат сети не подтверждён.",End.Timeout);
                return;
            }
            if (t.UntilLow && !s.Low.HasValue)
            {Reject(r,"Нет сигнала низкого заряда. Выберите выдержку по времени.");return;}
            if (t.Phase==BenchPhase.Check || (t.Phase==BenchPhase.Ready && s.Mains))
            {
                if (!s.Mains || s.Low==true || s.Charge<95 || s.Input==0)
                { Reject(r,"Нужны питание от сети и полностью заряженная батарея.");return; }
                if (s.At>180) {Reject(r,"Переход на батарею не начался за 3 минуты.",End.Timeout);return;}
                var pre=s.MeterWatts??s.Power;
                if (s.Load<=0 || pre<=0 || s.MeterOutput<=0 || (pre.HasValue && !(pre>=t.Watts*.95 && pre<=t.Watts*1.05)))
                {Reject(r,"Проверьте нагрузку, выход и введённую мощность. Допуск ±5 %.");return;}
                if (n>=3 && s.At-r.Data[0].At>=3 && t.Phase==BenchPhase.Check)
                {
                    t.Phase=BenchPhase.Ready;
                    port.Request(BenchRequest.SimulateOutage);
                }
                return;
            }
            if (s.Mains) {t.Restored=true;Reject(r,"Сеть вернулась до критерия завершения. Получен только частичный интервал.");return;}
            if (!s.OnBattery || s.AC!=false) {Reject(r,"Нет однозначного подтверждения разряда.");return;}
            var watts=s.MeterWatts??s.Power;
            if (watts.HasValue && !(watts>=.95*t.Watts && watts<=1.05*t.Watts) ||
                s.Load<=0 || s.MeterOutput<=0 || s.MeterWatts.HasValue && !s.MeterOutput.HasValue)
            { Reject(r,"Нагрузка вышла за допуск ±5 % или пропал выход. Сверьте мощность.");return; }
            if (watts.HasValue && ((t.MinPower.HasValue && watts-t.MinPower>t.Watts*.05) ||
                (t.MaxPower.HasValue && t.MaxPower-watts>t.Watts*.05)))
            { Reject(r,"Изменение мощности больше 5 % от заданной.");return; }
            if (t.Phase==BenchPhase.Ready)
            {
                t.Phase=BenchPhase.Discharge;
                t.StartAt=s.At;
                t.ExternalPower=s.MeterWatts.HasValue;
            }
            if (t.ExternalPower!=s.MeterWatts.HasValue || (t.Points>0 && (watts.HasValue!=(t.PowerPoints>0) ||
                s.Load.HasValue!=(t.LoadPoints>0) || (s.MeterOutput??s.Output).HasValue!=(t.OutputPoints>0))))
            { Reject(r,"Набор датчиков изменился во время разряда.");return; }
            if (s.Load.HasValue)
            {
                t.MinLoad=Math.Min(t.MinLoad??s.Load.Value,s.Load.Value);
                t.MaxLoad=Math.Max(t.MaxLoad??s.Load.Value,s.Load.Value);
                if (t.MaxLoad-t.MinLoad>5 && !watts.HasValue)
                {Reject(r,"Изменение нагрузки больше 5 процентных пунктов.");return;}
                t.LoadPoints++;
            }
            if ((s.MeterOutput??s.Output)>0) t.OutputPoints++;
            if (watts.HasValue)
            {
                t.PowerPoints++;
                t.MinPower=Math.Min(t.MinPower??watts.Value,watts.Value);
                t.MaxPower=Math.Max(t.MaxPower??watts.Value,watts.Value);
                if (t.Points>0) t.MeasuredWh=(t.MeasuredWh??0)+(watts+(p.MeterWatts??p.Power))*(s.At-p.At)/7200.0;
            }
            t.Points++;
            t.Seconds=s.At-t.StartAt;
            if (s.Low==true || (!t.UntilLow && t.Seconds>=t.MinimumSeconds))
            {
                t.HitLow=s.Low==true;
                t.Reached=true;
                t.CutAt=s.At;
                t.Phase=BenchPhase.Restore;
                port.Request(BenchRequest.RestoreSupply);
            }
            else if (t.Seconds>=t.Limit) Reject(r,"Лимит испытания. Сигнал низкого заряда не получен.",End.Timeout);
        }
    }
}
