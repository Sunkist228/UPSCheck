using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UpsCheck
{
    public enum Mode { Auto, Quick, Battery, Detailed, SelfTest, Bench }
    public enum End { Running, Complete, Stopped, Removed, NoData, Timeout, LowBattery }
    public enum Level { Unknown, Calm, Warning, Alarm }

    public sealed class Run
    {
        public Device Device;
        public Mode Mode;
        public DateTime Started;
        public string Tag = "";
        public string LotId="", LotName="";
        public int LotNumber;
        public string Piece {get {return LotNumber>0 ? "№ "+LotNumber.ToString("D3") : "";}}
        public End End;
        public List<Sample> Data = new List<Sample>();
        public bool Extended;
        public bool Demo;
        public LoadTrial Bench;
        internal BenchSession Stand;
        public bool TestRequested, TestSent;
        public string TestIssue="";
        public double Target { get { return Mode == Mode.Quick ? 10 : Mode == Mode.Battery ? 1800 :
            Mode == Mode.Detailed ? 300 : Mode == Mode.SelfTest ? 120 : Bench!=null ? Bench.Limit+225 : Extended ? 90 : 30; } }
        public string ModeName { get { return Mode == Mode.Auto ? "Авто" : Mode == Mode.Quick ? "Быстрая" :
            Mode == Mode.Detailed ? "Подробная" : Mode == Mode.SelfTest ? "Самотест" : Bench!=null ? "Стенд "+Bench.Station : "Автономность"; } }
        public Sample Last { get { return Data.Count == 0 ? new Sample() : Data[Data.Count-1]; } }
        public string EndText
        {
            get
            {
                switch (End)
                {
                    case End.Complete: return "Завершена";
                    case End.Stopped: return "Остановлена";
                    case End.Removed: return "Связь прервана";
                    case End.NoData: return "Нет телеметрии";
                    case End.Timeout: return "Лимит времени";
                    case End.LowBattery: return "Низкий заряд";
                    default: return "Идёт проверка";
                }
            }
        }

        public void Add(Sample s)
        {
            if (End != End.Running) return;
            s.At = Math.Max(Last.At, s.At);
            Data.Add(s);
            if (Mode==Mode.Bench)
            {
                if (Stand==null) {End=End.NoData;return;}
                try {Stand.Step(this);}
                catch (Exception ex) {Bench.Interrupt("Ошибка стенда. "+ex.GetBaseException().Message);End=End.NoData;}
                return;
            }
            if (Data.Count >= 3 && Data.Skip(Data.Count-3).All(v=>!v.Live))
            {
                End = End.NoData;
                return;
            }
            if (Mode==Mode.SelfTest)
            {
                if (TestSent && QuickTest.Result(Data).HasValue) End=End.Complete;
                else if (s.At>=Target) End=End.Timeout;
                return;
            }
            if (Mode == Mode.Battery)
            {
                if (s.Low == true || s.Shutdown == true) End = End.LowBattery;
                else if (s.Mains && new Observation(Data).Returned) End = End.Complete;
                else if (s.At >= Target) End = End.Timeout;
                return;
            }
            if (Mode == Mode.Auto && !Extended)
            {
                var prev = Data.Count > 1 ? Data[Data.Count-2] : s;
                Extended = !s.Reliable || s.OnBattery || Evidence.OutsideLimits(s) ||
                    s.AC == false || s.Low == true || s.OutOfRange == true || s.Load > 100 || s.Test == 5 ||
                    s.Overload==true || s.Replace==true || s.Missing==true || s.Fault==true || s.Hot==true ||
                    s.Shutdown==true || s.OtherAlarm==true || s.Bypass==true || s.Charge<20 ||
                    (s.Output == 0 && s.AC == true) || Math.Abs((s.Charge-prev.Charge) ?? 0) >= 5 ||
                    (s.AC.HasValue && prev.AC.HasValue && s.AC != prev.AC) || s.At-prev.At > 5;
            }
            if (s.At >= Target) End = End.Complete;
        }
    }

    // Only successive samples with explicit discharge and a known interval count.
    // The UPS runtime prediction never participates in this calculation.
    public sealed class Observation
    {
        public double Seconds;
        public double? From, To, MinLoad, MaxLoad;
        public double? MinBattery, BeforeBattery, WattHours, MinWatts, MaxWatts;
        public bool StableLoad, KnownOutput, LongestReturned;
        public bool Controlled { get {return Seconds>=60 && StableLoad && KnownOutput && LongestReturned;} }
        public bool Returned, HasMains, SeenBattery;
        public int Transfers;
        public Observation(List<Sample> data)
        {
            Sample previous = null, first = null, longest = null;
            bool fromMains = false;
            double? min=null,max=null;
            double? minV=null,preV=null,energy=null,minW=null,maxW=null;
            bool allLoad=false,allWatts=false,output=false,noMains=false;
            foreach (var s in data)
            {
                bool continuous = previous != null && s.At > previous.At && s.At-previous.At <= 5 &&
                    s.Reliable && previous.Reliable && s.ViaBatteryDriver==previous.ViaBatteryDriver;
                if (!continuous) { first = null; fromMains = false; }
                if (s.Mains && s.Reliable)
                {
                    if (first != null && previous.OnBattery && fromMains && noMains && previous.At > first.At)
                    {
                        Returned=true;
                        if (first==longest) LongestReturned=true;
                    }
                    HasMains = true;
                }
                if (s.OnBattery && s.Reliable)
                {
                    SeenBattery = true;
                    if (first == null)
                    {
                        fromMains = continuous && previous.Mains;
                        noMains=s.AC==false;
                        if (fromMains && noMains) Transfers++;
                        first = s;
                        min=max=s.Load;
                        allLoad=s.Load.HasValue;
                        allWatts=s.Power.HasValue;
                        minW=maxW=s.Power;
                        preV=fromMains ? previous.Battery : null;
                        minV=s.Battery;
                        energy=0;
                        output=true;
                    }
                    else if (s.Power.HasValue && previous.Power.HasValue)
                        energy+=(s.Power+previous.Power)*(s.At-previous.At)/7200.0;
                    else energy=null;
                    allLoad &= s.Load.HasValue;
                    noMains &= s.AC==false;
                    allWatts &= s.Power.HasValue;
                    output &= s.Output>0 && s.OutOfRange!=true && !Evidence.OutputDeviation(s);
                    if (s.Battery.HasValue) minV=Math.Min(minV??s.Battery.Value,s.Battery.Value);
                    if (s.Power.HasValue)
                    {
                        minW=Math.Min(minW??s.Power.Value,s.Power.Value);
                        maxW=Math.Max(maxW??s.Power.Value,s.Power.Value);
                    }
                    if (s.Load.HasValue)
                    {
                        min = Math.Min(min ?? s.Load.Value, s.Load.Value);
                        max = Math.Max(max ?? s.Load.Value, s.Load.Value);
                    }
                    if (s.At-first.At > Seconds || (s.At-first.At==Seconds && Seconds>0 && !LongestReturned && fromMains && noMains))
                    {
                        longest=first; LongestReturned=false;
                        Seconds=s.At-first.At; From=first.Charge; To=s.Charge; MinLoad=min; MaxLoad=max;
                        MinWatts=minW; MaxWatts=maxW; WattHours=energy; MinBattery=minV; BeforeBattery=preV;
                        KnownOutput=output;
                        StableLoad=allLoad ? min>=15 && max<=100 && max-min<=5 :
                            allWatts && s.RatedPower>0 && minW>=s.RatedPower*0.15 && maxW<=s.RatedPower && maxW-minW<=s.RatedPower*0.05;
                        if (allWatts && (minW<=0 || maxW>minW*1.35)) StableLoad=false;
                    }
                }
                else first = null;
                previous=s;
            }
        }
    }

    public sealed class Verdict
    {
        public Level Level;
        public string Head, Advice, Coverage, Connection;
        public List<string> Notes = new List<string>();
        public Observation Battery;
        public Evidence Evidence;
        public int Good, Errors, Gaps;
        public bool AlarmSeen;

        static bool Twice(List<Sample> data, Func<Sample,bool> condition)
        {
            for (int i=1; i<data.Count; i++)
                if (data[i].Reliable && data[i-1].Reliable && data[i].ViaBatteryDriver==data[i-1].ViaBatteryDriver &&
                    condition(data[i]) && condition(data[i-1]) && data[i].At>data[i-1].At && data[i].At-data[i-1].At <= 5) return true;
            return false;
        }
        public static Verdict Analyze(Run run)
        {
            var v = new Verdict();
            var d = run.Data;
            v.Battery = new Observation(d);
            v.Evidence = new Evidence(run,v.Battery);
            v.Good = d.Count(x=>x.Live);
            v.Errors = d.Count(x=>!x.Live || !string.IsNullOrEmpty(x.Error) || x.Lost == true);
            for (int i=1;i<d.Count;i++) if (d[i].At-d[i-1].At>5) v.Gaps++;
            v.Connection = run.End == End.Removed ? "Соединение потеряно" :
                v.Good == 0 ? "Нет показаний" : v.Errors + v.Gaps > 0 ? "Есть пропуски" : "Без пропусков";
            bool charge = d.Any(x=>x.Charge.HasValue), supply = d.Any(x=>x.AC.HasValue || x.Discharging.HasValue);
            bool line = d.Any(x=>x.Input.HasValue && x.Output.HasValue), load = d.Any(x=>x.Load.HasValue || x.Power.HasValue);
            v.AlarmSeen = d.Any(x=>x.HasAlarms);
            int groups = new[]{charge,supply,line,load,v.AlarmSeen}.Count(x=>x);
            v.Coverage = groups + " из 5";
            List<string> alarms = new List<string>(), checks = new List<string>();
            if (d.Any(x=>x.Fault==true)) alarms.Add("ИБП сообщил о внутренней ошибке или перезаряде.");
            if (d.Any(x=>x.Hot==true)) alarms.Add("Сработал сигнал перегрева.");
            if (d.Any(x=>x.Shutdown==true)) alarms.Add("ИБП сообщил о предстоящем отключении.");
            if (d.Any(x=>x.Missing==true)) alarms.Add("ИБП не обнаружил батарею.");
            if (d.Any(x=>x.Replace==true)) alarms.Add("ИБП требует замены батареи.");
            if (d.Any(x=>x.Overload==true)) alarms.Add("ИБП сообщил о перегрузке.");
            if (d.Any(x=>x.OtherAlarm==true)) alarms.Add("NUT сообщает об аварии или выключенном выходе ИБП.");
            if (d.Any(x=>x.Bypass==true)) checks.Add("Зарегистрирован режим байпаса.");
            if (d.Any(x=>x.Test==3)) alarms.Add(QuickTest.Result(d)==3 ? "Встроенный самотест завершился ошибкой." :
                "В памяти ИБП есть ошибка самотеста. Время запуска неизвестно.");
            if (d.Any(x=>x.Low==true) && !(run.Bench!=null && run.Bench.HitLow)) checks.Add("Сработал сигнал низкого заряда или малого остатка времени.");
            if (d.Any(x=>x.OutOfRange==true)) checks.Add("ИБП сообщил о выходе напряжения или частоты за допустимые пределы.");
            if (d.Any(x=>x.Test==2)) checks.Add("Последний самотест завершился с предупреждением.");
            if (d.Any(x=>x.Test==4)) checks.Add("Последний самотест был прерван.");
            if (run.Last.Test==5 && (run.Mode!=Mode.SelfTest || run.End!=End.Running)) checks.Add("Самотест ИБП ещё идёт.");
            if (!string.IsNullOrEmpty(run.TestIssue)) checks.Add(run.TestIssue);
            if (run.Mode==Mode.SelfTest && run.End!=End.Running && run.TestRequested && !QuickTest.Result(d).HasValue)
                checks.Add("Новый результат самотеста не подтверждён. Проверьте состояние на панели ИБП.");
            if (Twice(d,x=>x.Load>100)) checks.Add("Нагрузка несколько раз превышала 100 %.");
            if (Twice(d,x=>x.Output==0 && x.AC==true)) checks.Add("При наличии сети ИБП передаёт 0 В на выходе. Проверьте выход и режим устройства.");
            if (run.Bench==null && Twice(d,x=>x.Charge<20)) checks.Add("Заряд ниже 20 %. Зарядите батарею и повторите проверку.");
            if (d.Any(x=>x.Charging==true && x.Discharging==true)) checks.Add("ИБП одновременно сообщил о зарядке и разряде.");
            if (d.Any(x=>x.Discharging==true && x.AC==true && x.Test!=5)) checks.Add("Разряд при наличии сети. Проверьте режим ИБП.");
            if (run.Mode==Mode.SelfTest && run.End==End.Complete && !run.Last.Mains) checks.Add("После самотеста питание от сети не подтверждено.");
            if (run.Mode != Mode.Battery && run.Mode!=Mode.SelfTest && run.Mode!=Mode.Bench && d.Any(x=>x.AC==false || x.OnBattery)) checks.Add("Зафиксирована работа без сети или разряд. Проверьте входное питание.");
            if (run.Mode == Mode.Battery && !v.Battery.Returned && run.End != End.Running) checks.Add("Полный переход с сети на батарею и обратно не зафиксирован.");
            if (run.Mode == Mode.Battery && v.Battery.Returned && !v.Battery.Controlled)
                checks.Add("Переход подтверждён, данных о работе под нагрузкой недостаточно. "+v.Evidence.Conditions);
            if (run.End == End.Removed || v.Errors+v.Gaps>0) checks.Add("Есть пропуски связи. Проверьте подключение и повторите опрос.");
            checks.AddRange(v.Evidence.Warnings);
            v.Notes.AddRange(alarms);
            v.Notes.AddRange(checks);
            if (alarms.Count>0)
            {
                v.Level=Level.Alarm;
                v.Head="Тревога ИБП";
                v.Advice=alarms[0];
            }
            else if (v.Good==0 || run.End==End.NoData)
            {
                v.Head="Нет данных для оценки";
                v.Advice="Проверьте подключение и доступ к устройству. Данные ИБП недоступны.";
            }
            else if (checks.Count>0)
            {
                v.Level=Level.Warning;
                v.Head=run.End==End.Removed ? "Потеряна связь" : "Требуется внимание";
                v.Advice=checks[0];
            }
            else if (run.End==End.Stopped || run.End==End.Timeout || run.End==End.LowBattery)
            {
                v.Head="Проверка не завершена";
                v.Advice="Для заключения повторите проверку.";
            }
            else if (!v.AlarmSeen || !charge || !supply || !run.Last.HasAlarms || !run.Last.Charge.HasValue ||
                !(run.Last.AC.HasValue || run.Last.Discharging.HasValue) ||
                d.Count(x=>x.HasAlarms && x.Charge.HasValue && (x.AC.HasValue || x.Discharging.HasValue)) < 3)
            {
                v.Head=run.End==End.Running ? "Сбор показаний" : "Мало данных";
                v.Advice=!charge ? "ИБП не передал процент заряда. Оценка батареи ограничена." :
                    !v.AlarmSeen ? "Устройство не передало сигналы тревог. Проверьте доступные показания в отчёте." :
                    !supply ? "Устройство не указало источник питания." : "Для оценки нужны повторные показания заряда, питания и сигналов тревог.";
            }
            else
            {
                v.Level=Level.Calm;
                v.Head=v.Evidence.FreshPass ? "Самотест пройден" : "Тревог не выявлено";
                v.Advice=v.Battery.Controlled ? "Подтверждён интервал под нагрузкой. Полная ёмкость не измерялась." :
                    v.Battery.Returned ? "Переход на АКБ и возврат сети подтверждены. Данных для оценки под нагрузкой мало." :
                    "По доступным показаниям ИБП. Время работы от батареи под нагрузкой не проверено.";
            }
            if (!v.AlarmSeen) v.Notes.Add("Флаги аварий не получены.");
            if (!d.Any(x=>x.Replace.HasValue)) v.Notes.Add("Сигнал необходимости замены батареи недоступен.");
            if (d.Any(x=>x.Load.HasValue) && d.Max(x=>x.Load)<15) v.Notes.Add("Нагрузка ниже 15 %. Показания при малой нагрузке могут быть неточны. Прогноз нельзя переносить на рабочую нагрузку.");
            if (!v.Battery.Returned) v.Notes.Add("Переход с сети на батарею и обратно не подтверждён.");
            v.Notes.Add("Заряд и прогноз ИБП не измеряют остаточную ёмкость батареи.");
            if (run.Bench!=null) run.Bench.Apply(v,run);
            return v;
        }
    }
}
