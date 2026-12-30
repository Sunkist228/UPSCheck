using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace UpsCheck
{
    internal sealed class Slot
    {
        public ISource Source;
        public Device Info;
        public string Key;
        public int Number;
        public string Display { get { return Number+"  ·  "+Info.Caption; } }
        public string Tag="";
        public Mode Selection;
        public bool Busy, Removed;
        public Hid Usb { get {return Source is WithBackup ? ((WithBackup)Source).Primary : Source as Hid;} }
        public Run Run;
        public Record Record;
        public Stopwatch Clock;
        public bool Active { get { return Run!=null && Run.End==End.Running; } }
        public bool Manual { get { return Source is Megatec || Source is Nut || Source is Hid.Cypress; } }
    }

    internal sealed partial class Dashboard
    {
        public readonly Window Window;
        readonly Archive archive;
        readonly bool demo;
        readonly ObservableCollection<Slot> slots=new ObservableCollection<Slot>();
        readonly HashSet<string> inspected=new HashSet<string>();
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        Notifications notifications;
        bool scanning, closing, switching;
        int counter;
        string searchError="";
        public T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        Slot Current { get { return Get<ComboBox>("Selector").SelectedItem as Slot; } }
        void Text(string id,string value) { Get<TextBlock>(id).Text=value; }
        Button Button(string id) { return Get<Button>(id); }
        RadioButton Radio(string id) { return Get<RadioButton>(id); }
        void Visible(string id,bool value) { Get<FrameworkElement>(id).Visibility=value ? Visibility.Visible : Visibility.Collapsed; }
        void Error(string text) { MessageBox.Show(Window,text,"UPSCheck",MessageBoxButton.OK,MessageBoxImage.Warning); }

        public Dashboard(Archive history,bool demoMode,bool design=false)
        {
            archive=history;
            demo=demoMode;
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(stream);
            double fit=Math.Min(1,Math.Min(SystemParameters.WorkArea.Width/Window.MinWidth,SystemParameters.WorkArea.Height/Window.MinHeight));
            if (fit<1)
            {
                Window.MinWidth*=fit;
                Window.MinHeight*=fit;
                ((FrameworkElement)Window.Content).LayoutTransform=new ScaleTransform(fit,fit);
            }
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width);
            var selector=Get<ComboBox>("Selector");
            selector.ItemsSource=slots;
            selector.SelectionChanged+=(sender,e)=>SelectSlot();
            Get<TextBox>("TagBox").TextChanged+=(sender,e)=>{
                var slot=Current;
                if (!switching && slot!=null)
                {
                    slot.Tag=Get<TextBox>("TagBox").Text.Trim();
                    if (slot.Active) slot.Run.Tag=slot.Tag;
                    TagState();
                }
            };
            Button("SaveTag").Click+=(sender,e)=>{
                var slot=Current;
                if (slot==null || slot.Record==null) return;
                try { archive.Retag(slot.Record,slot.Tag); Filter(); TagState(); }
                catch (Exception ex) { Error("Не удалось обновить номер. "+ex.Message); }
            };
            foreach (string key in new[]{"AutoMode","QuickMode","DetailedMode","BatteryMode"})
                Radio(key).Checked+=(sender,e)=>{
                    if (!switching && Current!=null)
                    {
                        Current.Selection=Radio("QuickMode").IsChecked==true ? Mode.Quick :
                            Radio("DetailedMode").IsChecked==true ? Mode.Detailed :
                            Radio("BatteryMode").IsChecked==true ? Mode.Battery : Mode.Auto;
                        Draw();
                    }
                };
            Radio("GraphAc").Checked+=(sender,e)=>Plot();
            Radio("GraphPct").Checked+=(sender,e)=>Plot();
            Get<Canvas>("Chart").SizeChanged+=(sender,e)=>Plot();
            Button("Action").Click+=(sender,e)=>{
                var slot=Current;
                if (slot==null) return;
                if (slot.Active) Finish(slot,End.Stopped);
                else Start(slot);
            };
            Button("OpenResult").Click+=(sender,e)=>{ if (Current!=null) ShowReport(Current.Run,Current.Record); };
            Button("StartTest").Click+=(sender,e)=>ConfirmTest(Current);
            Button("Label").Click+=(sender,e)=>{ if (Current!=null) ShowLabels(Window,new[]{Current.Run}); };
            ConfigureFlow();
            Button("BenchButton").Click+=(sender,e)=>ShowBench();
            Button("HistoryLabels").Click+=(sender,e)=>ShowLabels(Window,Selected().Select(x=>x.Run).ToArray());
            Button("HistoryPrint").Click+=(sender,e)=>ShowPrint(Window,Selected().Select(x=>x.Run).ToArray());
            Get<DataGrid>("Records").SelectionChanged+=(sender,e)=>HistoryButtons();
            Button("HomeTab").Click+=(sender,e)=>Page(false);
            Button("HistoryTab").Click+=(sender,e)=>Page(true);
            Button("HistoryFolder").Click+=(sender,e)=>OpenFolder();
            Button("HistoryResult").Click+=(sender,e)=>ShowSelected();
            Button("AddSource").Click+=(sender,e)=>Connect();
            ConfigureUpdates(!design && !demo && Assembly.GetExecutingAssembly().GetName().Name=="UPSCheck");
            Get<DataGrid>("Records").MouseDoubleClick+=(sender,e)=>ShowSelected();
            Get<TextBox>("Search").TextChanged+=(sender,e)=>Filter();
            Button("Refresh").Click+=(sender,e)=>{ inspected.Clear(); Scan(); };
            timer.Tick+=(sender,e)=>Scan();
            Window.Closing+=(sender,e)=>{
                closing=true;
                bool idle=!slots.Any(x=>x.Active || x.Busy);
                timer.Stop();
                foreach (var slot in slots.ToArray())
                {
                    if (slot.Active) Finish(slot,End.Stopped);
                    Release(slot);
                }
                if (notifications!=null) notifications.Dispose();
                if (idle) InstallOnClose();
            };
            if (demo || design)
            {
                Button("AddSource").IsEnabled=false;
                Button("Refresh").IsEnabled=false;
                Visible("DemoLabel",demo);
            }
            if (!design)
                Window.Loaded+=(sender,e)=>{
                    if (demo) Add(new DemoSource(),"demo");
                    else
                    {
                        notifications=new Notifications(Window,path=>{
                            var key=Endpoint.Base(path);
                            inspected.Remove(key);
                            foreach (var item in slots.Where(x=>x.Key==key).ToArray()) Release(item);
                        },Scan);
                        timer.Start();
                        Scan();
                    }
                };
            Filter();
            Draw();
        }

        public void Add(ISource source,string key)
        {
            if (closing || slots.Any(x=>x.Key==key)) { source.Dispose(); return; }
            var slot=new Slot {Source=source,Info=source.Info,Key=key,Number=++counter,Selection=flow==null?Mode.Auto:flow.Mode};
            slots.Add(slot);
            if (Current==null || slot.Manual || flow!=null) Get<ComboBox>("Selector").SelectedItem=slot;
            if (Get<CheckBox>("AutoStart").IsChecked==true) Start(slot);
            Draw();
        }

        async void Scan()
        {
            if (scanning || closing || demo) return;
            scanning=true;
            try
            {
                var endpoints=await Task.Run(()=>Endpoint.List());
                if (closing) return;
                var available=new HashSet<string>(endpoints.Select(x=>x.Key));
                inspected.IntersectWith(available);
                foreach (var slot in slots.Where(x=>(!x.Manual || x.Source is Hid.Cypress) && !available.Contains(x.Key)).ToArray()) Release(slot);
                foreach (var endpoint in endpoints)
                {
                    if (inspected.Contains(endpoint.Key) || slots.Any(x=>x.Key==endpoint.Key)) continue;
                    inspected.Add(endpoint.Key);
                    var source=await Task.Run(()=>endpoint.Open());
                    if (source==null) continue;
                    if (closing || !inspected.Contains(endpoint.Key)) { source.Dispose(); continue; }
                    Add(source,endpoint.Key);
                }
                if (searchError!="") { searchError=""; Draw(); }
            }
            catch (Exception ex) { searchError=ex.GetBaseException().Message; Draw(); }
            finally { scanning=false; }
        }

        void Release(Slot slot)
        {
            if (slot.Removed) return;
            if (slot.Active) Finish(slot,End.Removed);
            slot.Removed=true;
            if (!slot.Busy) slot.Source.Dispose();
            if (closing) return;
            slots.Remove(slot);
            if (Current==null && slots.Count>0) Get<ComboBox>("Selector").SelectedIndex=0;
            Draw();
        }

        string TestBlocked(Slot slot)
        {
            if (flow!=null) return "Самотест во время потока недоступен.";
            if (slot==null || demo || slot.Removed || slot.Usb==null || !slot.Usb.TestAvailable)
                return "Для этой команды нужен отдельный стандартный отчёт USB HID Test.";
            if (slot.Active || slot.Busy) return "Дождитесь окончания опроса.";
            if (slot.Run==null || slot.Run.End!=End.Complete || slot.Run.Data.Count<3)
                return "Сначала завершите обычную проверку от сети.";
            var problem=QuickTest.Block(slot.Run.Last);
            if (problem!="") return problem;
            if (Verdict.Analyze(slot.Run).Level!=Level.Calm)
                return "Сначала устраните замечания и повторите обычную проверку.";
            return "";
        }

        void ConfirmTest(Slot slot)
        {
            if (TestBlocked(slot)!="") return;
            var title="Самотест ИБП № "+slot.Number+"  ·  "+slot.Info.Caption;
            var number=string.IsNullOrWhiteSpace(slot.Tag) ? Format.Text(slot.Info.Serial) : slot.Tag;
            if (MessageBox.Show(Window,title+"\nНомер устройства  "+number+"\n\n"+
                "Только на отдельном стенде без компьютера и важной нагрузки. Во время самотеста ИБП может перейти на батарею. "+
                "При неисправной АКБ нагрузка может отключиться.\n\n"+
                "После трёх новых замеров UPSCheck один раз запросит короткий тест. После отправки команды «Остановить» прекратит только наблюдение.\n\n"+
                "Стенд готов и можно запустить тест?", "UPSCheck  ·  Подтверждение",MessageBoxButton.YesNo,
                MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes && slot==Current && TestBlocked(slot)=="")
                Start(slot,true);
        }

        async void Start(Slot slot,bool selfTest=false,LoadTrial trial=null)
        {
            if (closing || slot.Removed || slot.Busy || slot.Active) return;
            slot.Record=null;
            slot.Run=new Run {Started=DateTime.Now,Device=slot.Info,Mode=trial!=null?Mode.Bench:selfTest?Mode.SelfTest:slot.Selection,
                Tag=slot.Tag,Demo=demo,Bench=trial,Stand=trial==null?null:new BenchSession(trial,new ManualBench(trial.Station))};
            if (flow!=null) flow.Include(slot.Run);
            slot.Clock=Stopwatch.StartNew();
            var run=slot.Run;
            Draw();
            while (!slot.Removed && slot.Active && slot.Run==run && !closing)
            {
                slot.Busy=true;
                Sample s;
                try
                {
                    var pending=Task.Run(()=>run.Stand==null ? slot.Source.Poll() : run.Stand.Poll(slot.Source));
                    if (await Task.WhenAny(pending,Task.Delay(10000))!=pending && slot.Run==run && slot.Active)
                    {
                        run.Add(new Sample {At=slot.Clock.Elapsed.TotalSeconds,Error="Тайм-аут ответа устройства"});
                        Finish(slot,End.NoData);
                    }
                    s=await pending;
                }
                catch (Exception ex) { s=new Sample {Error=ex.GetBaseException().Message}; }
                finally
                {
                    slot.Busy=false;
                    if (slot.Removed) slot.Source.Dispose();
                }
                if (slot.Removed || closing || slot.Run!=run) return;
                if (!slot.Active) { Draw(); return; }
                s.At=slot.Clock.Elapsed.TotalSeconds;
                run.Add(s);
                if (run.End!=End.Running) { Finish(slot,run.End); return; }
                if (selfTest && !run.TestRequested)
                {
                    string issue=QuickTest.Block(s);
                    if (issue!="" || (run.Data.Count>=3 && !QuickTest.Ready(run)))
                    {
                        run.TestIssue="Команда не отправлена. "+(issue!="" ? issue : "Нестабильные показания перед запуском.");
                        Finish(slot,End.Stopped);
                        return;
                    }
                    if (QuickTest.Ready(run))
                    {
                        slot.Busy=true;
                        run.TestRequested=true;
                        string error=null;
                        try { await Task.Run(()=>slot.Usb.RequestQuickTest()); }
                        catch (Exception ex) {error=ex.GetBaseException().Message;}
                        finally
                        {
                            slot.Busy=false;
                            if (slot.Removed) slot.Source.Dispose();
                        }
                        if (slot.Removed || closing || !slot.Active || slot.Run!=run) return;
                        if (error!=null)
                        {
                            run.TestIssue="Нет подтверждения отправки команды. "+error;
                            Finish(slot,End.Stopped);
                            return;
                        }
                        run.TestSent=true;
                    }
                }
                if (slot==Current) Draw();
                await Task.Delay(2000);
            }
        }

        internal void Finish(Slot slot,End reason)
        {
            var run=slot.Run;
            run.End=reason;
            if (run.Stand!=null)
            {
                try {run.Stand.Close(run.EndText+". Испытание прервано.");}
                catch (Exception ex) {run.Bench.Interrupt("Проверьте питание. "+ex.GetBaseException().Message);run.End=End.NoData;}
            }
            if (!demo && slot.Record==null)
            {
                try { slot.Record=archive.Save(run); Filter(); }
                catch (Exception ex) { Error("Не удалось сохранить проверку. "+ex.Message); }
            }
            if (!closing) Draw();
        }

        void TagState()
        {
            var slot=Current;
            bool pending=slot!=null && slot.Record!=null && slot.Run.Tag!=slot.Tag;
            Button("Label").IsEnabled=slot!=null && slot.Run!=null && !slot.Active && !pending;
            Visible("SaveTag",pending);
            Visible("TagNote",!pending);
        }

        void SelectSlot()
        {
            switching=true;
            var slot=Current;
            Get<TextBox>("TagBox").Text=slot==null ? "" : slot.Tag;
            var mode=slot==null ? Mode.Auto : slot.Selection;
            Radio(mode==Mode.Quick ? "QuickMode" : mode==Mode.Battery ? "BatteryMode" :
                mode==Mode.Detailed ? "DetailedMode" : "AutoMode").IsChecked=true;
            switching=false;
            Draw();
        }

        void Plot()
        {
            var run=Current==null ? null : Current.Run;
            var samples=run==null ? new List<Sample>() : run.Data;
            var s=run==null ? new Sample() : run.Last;
            bool pct=Radio("GraphPct").IsChecked==true;
            bool shown=Chart.Plot(Get<Canvas>("Chart"),samples,pct);
            Visible("NoChart",!shown);
            Text("NoChart",samples.Count==0 ? "График появится после первых измерений" :
                pct ? "ИБП не передал заряд или нагрузку" : "Напряжение недоступно. Выберите «Заряд и нагрузка».");
            Text("GraphTitle",pct ? "Заряд и нагрузка" : "Вход и выход");
            Text("LegendOne",pct ? "Заряд   "+Format.Num(s.Charge,"%") : "Вход   "+Format.Num(s.Input,"В"));
            Text("LegendTwo",pct ? "Нагрузка   "+Format.Num(s.Load,"%") : "Выход   "+Format.Num(s.Output,"В"));
        }

        static Brush Accent(Level level)
        {
            return Chart.Color(level==Level.Alarm?"C12D42":level==Level.Warning?"996004":level==Level.Calm?"08785D":"2855D9");
        }
        static Brush Tint(Level level)
        {
            return Chart.Color(level==Level.Alarm?"FFECEF":level==Level.Warning?"FFF3D6":level==Level.Calm?"E5F7F1":"EAF0FF");
        }

        public void Draw()
        {
            FlowState();
            var slot=Current;
            var run=slot==null ? null : slot.Run;
            var s=run==null ? new Sample() : run.Last;
            bool active=slot!=null && slot.Active;
            bool ready=slot!=null;
            bool results=run!=null && !active;
            var v=run==null ? null : Verdict.Analyze(run);
            Visible("Selector",slots.Count>1);
            Get<System.Windows.Shapes.Ellipse>("UsbDot").Fill=Chart.Color(ready?"13A486":"93A6C3");
            Text("Connected",demo?"Симулятор":ready?"Подключено ИБП · "+slots.Count:"Поиск ИБП");
            Text("DeviceName",ready ? slot.Info.Caption : "Ожидание ИБП");
            Get<TextBlock>("DeviceName").ToolTip=ready ? slot.Info.Caption : null;
            Text("UsbCode",ready ? ((run!=null && run.LotNumber>0 ? run.Piece+"   ·   " : "")+
                (s.ViaBatteryDriver ? "Windows Battery" : slot.Info.Protocol)+"   ·   "+slot.Info.Usb).TrimEnd(' ','·') : "USB HID");
            Text("Serial",ready ? Format.Text(slot.Info.Serial) : "—");
            Get<TextBlock>("Serial").ToolTip=ready ? Format.Text(slot.Info.Serial) : null;
            Text("Rated",Format.Num(s.RatedPower,"Вт"));
            Text("BatteryVoltage",Format.Num(s.Battery,"В"));
            Text("SelfTest",run==null ? "—" : s.Test==1 && !v.Evidence.FreshPass ? "Ранее пройден" : s.TestState);
            Get<TextBlock>("SelfTest").ToolTip=run==null ? "" : v.Evidence.SelfTest;
            var block=TestBlocked(slot);
            Button("StartTest").IsEnabled=block=="";
            Button("StartTest").ToolTip=block=="" ? "Короткий тест на отдельном стенде. Потребуется подтверждение." : block;
            Get<Canvas>("Tower").Opacity=ready?1:.5;
            Get<TextBox>("TagBox").IsEnabled=ready;
            TagState();
            Get<StackPanel>("Modes").IsEnabled=ready && !active;
            Radio("BatteryMode").IsEnabled=flow==null;
            Get<StackPanel>("Modes").Opacity=ready?1:.6;
            Button("Action").IsEnabled=ready && (active || !slot.Busy);
            Button("Action").Content=active ? "Остановить" : results && slot.Selection==run.Mode ? "Повторить" : "Начать";
            Button("Action").Background=active ? Tint(Level.Alarm) : Accent(Level.Unknown);
            Button("Action").Foreground=active ? Accent(Level.Alarm) : Brushes.White;
            Button("OpenResult").IsEnabled=run!=null && run.Data.Count>0;
            Text("Charge",Format.Num(s.Charge,"%"));
            Text("Load",Format.Num(s.Load,"%"));
            Text("BatteryState",s.BatteryState);
            Text("Watts",s.Power.HasValue ? Format.Num(s.Power,"Вт") : s.RatedPower.HasValue ? "Номинал "+Format.Num(s.RatedPower,"Вт") : "—");
            Text("Runtime",Format.Time(s.Runtime));
            Text("RuntimeNote",s.Load<15 ? "Малая нагрузка" : "При этой нагрузке");
            Text("Observed",v!=null && v.Battery.Seconds>0 ? Format.Time(v.Battery.Seconds) : "—");
            Text("ObservedNote",v!=null && v.Battery.Seconds>0 ? "Измерено" : "Нет измерения");
            Text("Source",s.Live ? s.Source : "—");
            Text("Link",v!=null ? v.Connection : "—");
            Text("Coverage",v!=null ? v.Evidence.AlarmChannels+" из 8" : "—");
            string head,advice,phase,progress;
            Level level=Level.Unknown;
            if (!ready)
            {
                head=flow==null ? "Подключите ИБП по USB" : "Поток запущен. Подключите следующий ИБП";
                advice=searchError!="" ? searchError : flow!=null ? flow.Title+"   ·   Для печати партии откройте историю." :
                    "Для поиска других устройств или подключения через COM и NUT откройте «Подключение».";
                phase="Ожидание"; progress="Нет измерений";
            }
            else if (run==null)
            {
                head="ИБП подключён";
                advice=slot.Selection==Mode.Battery ? "Будет записан переход на батарею и обратно. Программа не переключает питание." : "Выберите режим проверки и нажмите «Начать».";
                phase="Готов к проверке"; progress="Ожидание запуска";
            }
            else
            {
                if (!active || v.Level==Level.Alarm || v.Level==Level.Warning) level=v.Level;
                head=active ? (run.Mode==Mode.Battery ? "Наблюдение за питанием" : run.Extended ? "Расширенная проверка" : "Проверка ИБП") : v.Head;
                advice=active ? (run.Mode==Mode.Battery ? (s.OnBattery ? "Идёт разряд. Ожидаю возврата сети." : "Ожидаю перехода с сети на батарею. Питание не переключается.") :
                    run.Extended ? "Зафиксированы изменения. Опрос продлён до 90 секунд." : "Считываю параметры питания, состояние батареи и сигналы тревог.") : v.Advice;
                if (active && run.Mode==Mode.SelfTest)
                {
                    head=run.TestSent ? "Наблюдение за самотестом" : "Подготовка к самотесту";
                    advice=run.TestSent ? "Запрос отправлен. Ожидаю начало и результат теста. Остановка прервёт только наблюдение." :
                        "Проверяю питание, заряд, нагрузку и сигналы тревог перед отправкой команды.";
                }
                if (active && (v.Level==Level.Alarm || v.Level==Level.Warning)) { head=v.Head; advice=v.Advice; }
                if (active && run.Data.Count>0 && !s.Live) advice="Нет показаний. Повторяю запрос к ИБП.";
                phase=run.EndText;
                progress=run.ModeName+"   ·   Опросов с данными  "+v.Good+" из "+run.Data.Count;
                if (s.ViaBatteryDriver) progress+="   ·   Windows";
                if (slot.Record!=null) progress+="   ·   Сохранено в истории";
            }
            if (active && run.Bench!=null)
            {
                head=run.ModeName+"   ·   "+Format.Time(run.Bench.Seconds);
                advice=run.Bench.Prompt;
                if (run.Bench.Phase==BenchPhase.Restore) level=Level.Warning;
            }
            Text("Heading",head);
            Text("Advice",advice);
            Text("Phase",phase);
            Text("Progress",progress);
            Text("Timer",Format.Time(s.At)+(active ? "  /  "+Format.Time(run.Target) : ""));
            Get<TextBlock>("Heading").Foreground=level==Level.Unknown ? Chart.Color("162340") : Accent(level);
            Get<TextBlock>("Phase").Foreground=Accent(level);
            Get<Border>("StateTag").Background=Tint(level);
            var bar=Get<Border>("Bar");
            bar.Background=Accent(level);
            bar.RenderTransform=new ScaleTransform(run==null?0:run.End==End.Complete?1:Math.Min(1,s.At/run.Target),1);
            Plot();
        }
    }
}
