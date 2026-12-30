using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace UpsCheck
{
    internal static class Format
    {
        public static string Num(double? n, string unit = "")
        {
            return n.HasValue ? n.Value.ToString("0.#",CultureInfo.GetCultureInfo("ru-RU")) +
                (unit.Length == 0 ? "" : " " + unit) : "—";
        }
        public static string Yes(bool? b) { return b==true ? "Да" : b==false ? "Нет" : "—"; }
        public static string Text(string s) { return string.IsNullOrWhiteSpace(s) ? "—" : s; }
        public static string Time(double? seconds)
        {
            if (!seconds.HasValue) return "—";
            int t = Math.Max(0,(int)seconds);
            return string.Format("{0}:{1:00}:{2:00}", t/3600,t/60%60,t%60);
        }
        public static string Span(double? lo, double? hi, string unit)
        {
            return lo==hi ? Num(lo,unit) : Num(lo)+"–"+Num(hi,unit);
        }
        public static string Range(Run r, Func<Sample,double?> pick, string unit)
        {
            return Span(r.Data.Min(pick),r.Data.Max(pick),unit);
        }
    }

    internal static class Report
    {
        public static bool Same(Run a, Run b)
        {
            if (a.Demo != b.Demo || a.Device.Model != b.Device.Model || a.Device.Usb != b.Device.Usb || a.Device.Protocol!=b.Device.Protocol) return false;
            string x=(a.Device.Serial??"").Trim().ToUpperInvariant(), y=(b.Device.Serial??"").Trim().ToUpperInvariant();
            if (x != y) return false;
            if (!string.IsNullOrWhiteSpace(a.Tag) || !string.IsNullOrWhiteSpace(b.Tag))
                return !string.IsNullOrWhiteSpace(a.Tag) && string.Equals(a.Tag.Trim(),(b.Tag??"").Trim(),StringComparison.OrdinalIgnoreCase);
            return x.Length>=4 && x.Distinct().Count()>1 && !new[]{"NONE","UNKNOWN","123456","12345678","123456789","1234567890","SERIAL","DEFAULT","NOT SET"}.Contains(x);
        }

        public static string Text(Run run, Run previous=null)
        {
            var v = Verdict.Analyze(run);
            var s=run.Last;
            var b=v.Battery;
            var text=new StringBuilder();
            Action<string,string> row = (key,value)=>text.AppendLine(key.PadRight(30)+value);
            Action<string> title = label => { text.AppendLine(); text.AppendLine(label); text.AppendLine(new string('─',57)); };
            text.AppendLine("UPSCheck   /   Проверка ИБП" + (run.Demo ? "   /   ДЕМО" : ""));
            text.AppendLine(run.Device.Caption);
            row("Дата и время",run.Started.ToString("dd.MM.yyyy HH:mm:ss"));
            row("Подключение",run.Device.Protocol);
            if (run.Data.Any(x=>x.ViaBatteryDriver)) row("Резервный опрос","Windows Battery");
            row("Идентификатор",run.Device.Usb);
            row("Серийный номер",Format.Text(run.Device.Serial));
            row("Инвентарный номер",Format.Text(run.Tag));
            row("Режим",run.ModeName+(run.Extended ? " · расширенная выборка" : ""));
            row("Состояние",run.EndText+" · "+Format.Time(s.At));
            title(v.Head.ToUpperInvariant());
            text.AppendLine(v.Advice);
            foreach (var note in v.Notes.Where(n=>n!=v.Advice)) text.AppendLine("• "+note);
            title("СВЯЗЬ И ПОЛНОТА ДАННЫХ");
            row("Связь",v.Connection);
            row("Опросов с показаниями",v.Good+" из "+run.Data.Count);
            row("Сбои опроса / паузы",v.Errors+" / "+v.Gaps);
            row("Группы показаний",v.Coverage);
            text.AppendLine("Заряд, режим питания, вход и выход, нагрузка, тревоги.");
            foreach (string error in run.Data.Select(x=>x.Error).Where(e=>!string.IsNullOrEmpty(e)).Distinct().Take(5)) text.AppendLine("USB · "+error);
            title("ПИТАНИЕ   /   ПОСЛЕДНИЙ ОПРОС И ДИАПАЗОН ЗА ПРОВЕРКУ");
            row("Источник",s.Source);
            Action<string, Func<Sample,double?>, string> range=(label,pick,unit)=>
                row(label,Format.Num(pick(s),unit).PadRight(14)+Format.Range(run,pick,unit));
            range("Вход",x=>x.Input,"В");
            range("Выход",x=>x.Output,"В");
            range("Нагрузка",x=>x.Load,"%");
            range("Активная мощность",x=>x.Power,"Вт");
            range("Входная частота",x=>x.Hertz,"Гц");
            range("Выходная частота",x=>x.OutHertz,"Гц");
            range("Температура",x=>x.Temp,"°C");
            row("Номинальная мощность",Format.Num(s.RatedPower,"Вт"));
            row("Номинал на входе",Format.Num(s.RatedInput,"В"));
            title("БАТАРЕЯ");
            row("Режим",s.BatteryState);
            range("Заряд",x=>x.Charge,"%");
            range("Напряжение АКБ",x=>x.Battery,"В");
            row("Номинал АКБ",Format.Num(s.RatedBattery,"В"));
            row("Циклы",Format.Num(s.Cycles));
            row("Прогноз ИБП, ч:мин:с",Format.Time(s.Runtime));
            row("На батарее непрерывно",b.Seconds>0 ? Format.Time(b.Seconds) : "Нет подтверждённого интервала");
            if (b.Seconds>0)
            {
                row("Заряд за интервал",Format.Num(b.From,"%")+" → "+Format.Num(b.To,"%"));
                row("Нагрузка за интервал",Format.Span(b.MinLoad,b.MaxLoad,"%"));
            }
            row("Сеть → АКБ → сеть",b.Returned ? "Зафиксировано" : "Не подтверждено");
            row("Самотест по данным ИБП",s.TestState);
            text.AppendLine("Программа только читает показания. Самотест не запускался программой.");
            title("СИГНАЛЫ В ПОСЛЕДНЕМ ОПРОСЕ   /   «—» ОЗНАЧАЕТ НЕТ ДАННЫХ");
            row("Нужна замена АКБ",Format.Yes(s.Replace));
            row("Нет батареи",Format.Yes(s.Missing));
            row("Малый остаток",Format.Yes(s.Low));
            row("Перегрузка",Format.Yes(s.Overload));
            row("Перегрев",Format.Yes(s.Hot));
            row("Ошибка / перезаряд",Format.Yes(s.Fault));
            row("AVR вверх / вниз",Format.Yes(s.Boost)+" / "+Format.Yes(s.Buck));
            row("Выход за пределы",Format.Yes(s.OutOfRange));
            row("Ожидается отключение",Format.Yes(s.Shutdown));
            if (previous != null && Same(run,previous))
            {
                title("ПРЕДЫДУЩАЯ ПРОВЕРКА   /   "+previous.Started.ToString("dd.MM.yyyy HH:mm"));
                row("Результат",Verdict.Analyze(previous).Head);
                row("Заряд ранее → сейчас",Format.Num(previous.Last.Charge,"%")+" → "+Format.Num(s.Charge,"%"));
                row("Нагрузка ранее → сейчас",Format.Num(previous.Last.Load,"%")+" → "+Format.Num(s.Load,"%"));
                row("Циклы ранее → сейчас",Format.Num(previous.Last.Cycles)+" → "+Format.Num(s.Cycles));
                row("Самотест ранее → сейчас",previous.Last.TestState+" → "+s.TestState);
            }
            else text.AppendLine("\nНет предыдущей проверки с подтверждённым совпадением номера.");
            return text.ToString();
        }

        public static string Csv(Run run)
        {
            var text = new StringBuilder("Время;Прошло с;Режим;Вход В;Выход В;Заряд %;АКБ В;Нагрузка %;Мощность Вт;Прогноз с;Вход Гц;Выход Гц;Температура C;Сеть;Зарядка;Разряд;Низкий заряд;Замена;Нет АКБ;Перегрузка;Перегрев;Сбой;Отключение;Вне диапазона;Самотест;Ошибка опроса\r\n");
            foreach (var s in run.Data)
            {
                var values = new List<string> {run.Started.AddSeconds(s.At).ToString("dd.MM.yyyy HH:mm:ss.fff"),
                    s.At.ToString("0.000",CultureInfo.GetCultureInfo("ru-RU")),s.Source};
                values.AddRange(new[]{s.Input,s.Output,s.Charge,s.Battery,s.Load,s.Power,s.Runtime,s.Hertz,s.OutHertz,s.Temp}
                    .Select(n=>n.HasValue ? n.Value.ToString("0.###",CultureInfo.GetCultureInfo("ru-RU")) : ""));
                values.AddRange(new[]{s.AC,s.Charging,s.Discharging,s.Low,s.Replace,s.Missing,s.Overload,s.Hot,s.Fault,s.Shutdown,s.OutOfRange}
                    .Select(x=>x.HasValue ? (x.Value ? "1" : "0") : ""));
                values.Add(s.TestState);
                values.Add("\"" + (string.IsNullOrEmpty(s.Error) ? "" : "USB "+s.Error.Replace("\"","\"\"")) + "\"");
                text.AppendLine(string.Join(";",values));
            }
            return text.ToString();
        }
    }

    internal sealed class Record
    {
        public Run Run;
        public string Folder;
        public string Summary;
        public string Date { get { return Run.Started.ToString("dd.MM.yyyy  HH:mm:ss"); } }
        public string Model { get { return Run.Device.Caption; } }
        public string Number { get { return Format.Text(string.IsNullOrWhiteSpace(Run.Tag) ? Run.Device.Serial : Run.Tag); } }
        public string Result { get { return Summary; } }
        public string Mode { get { return Run.ModeName; } }
        public string Duration { get { return Format.Time(Run.Last.At); } }
    }

    internal sealed class Archive
    {
        static readonly XmlSerializer serializer = new XmlSerializer(typeof(Run));
        public readonly string Root;
        public readonly List<Record> Items = new List<Record>();
        public int Skipped;
        public Archive(string directory)
        {
            Root=Path.GetFullPath(directory);
            if (!Directory.Exists(Root)) return;
            foreach (string path in Directory.EnumerateDirectories(Root,"UPS-*").OrderByDescending(x=>x))
            {
                try
                {
                    using (var file = XmlReader.Create(Path.Combine(path,"session.xml"),new XmlReaderSettings{
                        DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8000000}))
                    {
                        var r=(Run)serializer.Deserialize(file);
                        if (r.Device==null || r.Data==null || r.Data.Contains(null) || r.Data.Count>5000) { Skipped++; continue; }
                        Items.Add(new Record {Run=r,Folder=path,Summary=Verdict.Analyze(r).Head});
                    }
                }
                catch (Exception) { Skipped++; }
            }
        }
        public Run Previous(Run run)
        {
            return Items.Select(i=>i.Run).Where(r=>r.Started<run.Started && r.End==End.Complete && Report.Same(r,run))
                .OrderByDescending(r=>r.Started).FirstOrDefault();
        }
        public void Retag(Record record,string tag)
        {
            var run=record.Run;
            string old=run.Tag;
            string file=Path.Combine(record.Folder,"session.xml"), text=Path.Combine(record.Folder,"Отчёт.txt");
            string suffix="."+Guid.NewGuid().ToString("N");
            try
            {
                run.Tag=tag;
                using (var stream=File.Create(file+suffix)) serializer.Serialize(stream,run);
                File.WriteAllText(text+suffix,Report.Text(run,Previous(run)),Encoding.UTF8);
                File.Replace(text+suffix,text,text+suffix+".bak");
                try { File.Replace(file+suffix,file,null); }
                catch { File.Replace(text+suffix+".bak",text,null); throw; }
            }
            catch {run.Tag=old;throw;}
            try { File.Delete(text+suffix+".bak"); } catch (IOException) {}
        }
        public Record Save(Run run)
        {
            if (run.Demo) throw new InvalidOperationException("Демонстрация не сохраняется в истории.");
            Directory.CreateDirectory(Root);
            string id=Guid.NewGuid().ToString("N").Substring(0,8);
            string dir=Path.Combine(Root,"UPS-"+run.Started.ToString("yyyyMMdd-HHmmss-fff")+"-"+id);
            string temp=Path.Combine(Root,".pending-"+id);
            Directory.CreateDirectory(temp);
            File.WriteAllText(Path.Combine(temp,"Отчёт.txt"),Report.Text(run,Previous(run)),Encoding.UTF8);
            File.WriteAllText(Path.Combine(temp,"Измерения.csv"),Report.Csv(run),Encoding.UTF8);
            using (var file=File.Create(Path.Combine(temp,"session.xml"))) serializer.Serialize(file,run);
            Directory.Move(temp,dir);
            var item=new Record { Run=run, Folder=dir, Summary=Verdict.Analyze(run).Head };
            Items.Insert(0,item);
            return item;
        }
    }
}
