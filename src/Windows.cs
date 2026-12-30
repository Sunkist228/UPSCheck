using System;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace UpsCheck
{
    internal sealed partial class Dashboard
    {
        void Page(bool history)
        {
            Visible("Home",!history);
            Visible("History",history);
            Button("HomeTab").Foreground=Chart.Color(history?"162340":"2855D9");
            Button("HistoryTab").Foreground=Chart.Color(history?"2855D9":"162340");
            Button("HomeTab").Background=history?Brushes.White:Tint(Level.Unknown);
            Button("HistoryTab").Background=history?Tint(Level.Unknown):Brushes.White;
            if (history) Filter(); else Draw();
        }
        void Filter()
        {
            ListLots();
            var grid=Get<DataGrid>("Records");
            var previous=grid.SelectedItems.Cast<Record>().ToList();
            string q=Get<TextBox>("Search").Text.Trim();
            var matches=archive.Items.Where(x=>(lotFilter=="" || x.Run.LotId==lotFilter) &&
                (x.Model+" "+x.Number+" "+x.Run.Device.Serial+" "+x.Run.Device.Usb+" "+x.Run.LotName+" "+x.Piece+" "+x.Mode)
                    .IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0);
            var shown=(lotFilter=="" ? matches.OrderByDescending(x=>x.Run.Started) : matches.OrderBy(x=>x.Run.LotNumber)).ToList();
            grid.ItemsSource=shown;
            foreach (var item in previous.Intersect(shown)) grid.SelectedItems.Add(item);
            if (grid.SelectedItems.Count==0 && shown.Count>0) grid.SelectedIndex=0;
            Text("HistoryCaption","История"+(archive.Items.Count>0?"   "+archive.Items.Count:""));
            Visible("NoRecords",shown.Count==0);
            Text("NoRecords",q.Length>0?"Совпадений нет":demo ? "Демонстрационные проверки не сохраняются" :
                flow!=null ? "Результаты появятся после завершения проверки ИБП" : "Проверок пока нет");
            Button("SelectAll").IsEnabled=shown.Count>0;
            Button("AllReady").IsEnabled=shown.Any(x=>x.Run.End==End.Complete);
            FlowState();
            HistoryButtons();
        }
        void HistoryButtons()
        {
            var grid=Get<DataGrid>("Records");
            int n=grid.SelectedItems.Count;
            Button("HistoryResult").IsEnabled=n==1;
            Button("HistoryFolder").IsEnabled=n==1;
            Button("HistoryLabels").IsEnabled=n>0;
            Button("HistoryPrint").IsEnabled=n>0;
            Button("HistoryPrint").Content=n>1 ? "Печать отчётов · "+n : "Печать отчёта…";
            Button("HistoryLabels").Content=n>1 ? "Печать ярлыков · "+n : "Печать ярлыка";
            Text("HistoryCount","Выбрано "+n+" из "+grid.Items.Count+
                (archive.Skipped>0 ? "   Не прочитано · "+archive.Skipped : "    ·    Ctrl или Shift"));
        }
        void OpenFolder()
        {
            var record=Get<DataGrid>("Records").SelectedItem as Record;
            if (record!=null) Open(record.Folder);
        }
        void Open(string path)
        {
            try
            {
                if (!Directory.Exists(path)) throw new IOException("Папка не найдена.");
                Process.Start(new ProcessStartInfo {FileName=path,UseShellExecute=true});
            }
            catch(Exception e) { Error(e.Message); }
        }
        void ShowSelected()
        {
            var record=Get<DataGrid>("Records").SelectedItem as Record;
            if (record!=null) ShowReport(record.Run,record);
        }

        Window Dialog(string name,double w,double h)
        {
            var window=new Window {Owner=Window,Title=name,Width=Math.Min(w,SystemParameters.WorkArea.Width),
                Height=Math.Min(h,SystemParameters.WorkArea.Height),MinWidth=550,MinHeight=420,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Chart.Color("F3F6FB"),
                Foreground=Chart.Color("162340"),FontFamily=new FontFamily("Segoe UI"),FontSize=14};
            window.Resources=Window.Resources;
            return window;
        }
        static Button Command(string name, Action click, bool primary=false)
        {
            var b=new Button{Content=name,Margin=new Thickness(0,0,9,0)};
            if (primary) { b.Background=Accent(Level.Unknown); b.Foreground=Brushes.White; }
            b.Click+=(sender,e)=>click();
            return b;
        }
        static TextBlock Line(string value,int size=14,bool bold=false)
        {
            return new TextBlock {Text=value,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,9),Foreground=Chart.Color(bold?"162340":"526887")};
        }
        void ShowReport(Run run,Record record,Window owner=null)
        {
            if (run==null) return;
            var w=Dialog("UPSCheck  ·  Отчёт",835,725);
            if (owner!=null) w.Owner=owner;
            var v=Verdict.Analyze(run);
            var panel=new DockPanel {Margin=new Thickness(22)};
            var title=Line((run.End==End.Running ? "Промежуточный отчёт" : v.Head)+"  ·  "+run.Device.Caption,20,true);
            title.Foreground=Accent(v.Level);
            DockPanel.SetDock(title,Dock.Top);
            panel.Children.Add(title);
            var buttons=new WrapPanel {Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(buttons,Dock.Bottom);
            panel.Children.Add(buttons);
            var content=Report.Text(run,archive.Previous(run));
            buttons.Children.Add(Command("Скопировать",()=>{
                try {Clipboard.SetText(content);} catch (Exception ex) {Error(ex.Message);}
            }));
            if (record!=null) buttons.Children.Add(Command("Папка с CSV",()=>Open(record.Folder)));
            if (run.End!=End.Running) buttons.Children.Add(Command("Печать отчёта…",()=>ShowPrint(w,new[]{run})));
            if (run.End!=End.Running) buttons.Children.Add(Command("Ярлык…",()=>ShowLabels(w,new[]{run})));
            buttons.Children.Add(Command("Сохранить как…",()=>{
                var save=new Microsoft.Win32.SaveFileDialog{FileName="UPSCheck-"+run.Started.ToString("yyyyMMdd-HHmmss"),DefaultExt=".txt",
                    Filter="Текстовый отчёт|*.txt|Измерения CSV|*.csv"};
                if (save.ShowDialog(w)==true)
                    try { File.WriteAllText(save.FileName,save.FilterIndex==2 ? Report.Csv(run) : content,Encoding.UTF8); }
                    catch (Exception ex) {Error(ex.Message);}
            }));
            buttons.Children.Add(Command("Готово",()=>w.Close(),true));
            var pages=new TabControl {BorderBrush=Chart.Color("D9E3F1"),Padding=new Thickness(0),Background=Brushes.White};
            pages.Items.Add(new TabItem {Header="Состояние",Padding=new Thickness(16,6,16,6),Content=Overview(run,v)});
            pages.Items.Add(new TabItem {Header="Полный отчёт",Padding=new Thickness(16,6,16,6),Content=new TextBox {Text=content,
                IsReadOnly=true,BorderThickness=new Thickness(0),Padding=new Thickness(17),
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                TextWrapping=TextWrapping.Wrap,Foreground=Chart.Color("1D3453"),FontFamily=new FontFamily("Consolas"),FontSize=15}});
            panel.Children.Add(pages);
            w.Content=panel;
            w.ShowDialog();
        }

        internal static ScrollViewer Overview(Run run,Verdict v)
        {
            var e=v.Evidence;
            var s=run.Last;
            var b=v.Battery;
            var stack=new StackPanel {Margin=new Thickness(18,15,18,14)};
            var callout=Line(v.Advice,14,true);
            callout.Margin=new Thickness(13,10,13,10);
            callout.Foreground=Accent(v.Level);
            stack.Children.Add(new Border {Background=Tint(v.Level),CornerRadius=new CornerRadius(8),Child=callout});
            Action<string,string,string> metric=(name,value,note)=>{
                var row=new DockPanel {Margin=new Thickness(8,9,8,9)};
                var label=Line(name,14,true);
                label.Width=154;
                label.Margin=new Thickness(0);
                row.Children.Add(label);
                var detail=new StackPanel();
                var main=Line(value,14,true);
                main.Margin=new Thickness(0,0,0,2);
                var sub=Line(note,13);
                sub.Margin=new Thickness(0);
                detail.Children.Add(main);
                detail.Children.Add(sub);
                row.Children.Add(detail);
                stack.Children.Add(row);
                stack.Children.Add(new Border {Height=1,Background=Chart.Color("E5EBF4")});
            };
            if (run.Bench!=null)
                metric("Место "+run.Bench.Station,run.Bench.Method+"   ·   "+run.Bench.Energy,run.Bench.Details);
            metric("Вход",s.Source+"   ·   "+Format.Num(e.MedianInput,"В"),
                "Диапазон "+Format.Range(run,x=>x.Input,"В")+"   ·   Пороги ИБП "+Format.Num(s.TransferLow,"В")+" / "+Format.Num(s.TransferHigh,"В"));
            metric("Выход",e.Output,"Диапазон "+Format.Range(run,x=>x.Output,"В")+"   ·   Частота "+Format.Range(run,x=>x.OutHertz,"Гц")+
                "   ·   Номинал "+Format.Num(s.RatedOutput,"В"));
            metric("Нагрузка",Format.Range(run,x=>x.Load,"%")+"   ·   "+Format.Range(run,x=>x.Power,"Вт"),
                "Номинал "+Format.Num(s.RatedPower,"Вт")+"   ·   "+Format.Num(s.RatedVA,"В·А")+
                (e.MeanLoad<15 ? "   ·   На малой нагрузке точность ограничена" : ""));
            metric("Аккумулятор",e.Battery,e.Capacity+"   ·   Циклы "+Format.Num(s.Cycles));
            metric("Самотест",e.SelfTest,run.TestSent ? "Передан запрос короткого теста." :
                run.TestRequested ? "Нет подтверждения отправки." : "UPSCheck считывал состояние из памяти ИБП.");
            metric("Автономность",e.Autonomy+(b.WattHours.HasValue?"   ·   "+Evidence.Decimal(b.WattHours,"Вт·ч"):""),
                b.Seconds>0 ? e.Conditions : "Прогноз ИБП "+Format.Time(s.Runtime)+". Для замера нужен разряд под нагрузкой.");
            metric("Связь",e.Link+"   ·   Сигналы тревог "+e.AlarmChannels+" из 8",
                "Наибольший интервал "+Evidence.Decimal(e.LongestGap,"с")+"   ·   Группы показаний "+v.Coverage);
            var hints=Line("Ограничения и замечания",15,true);
            hints.Margin=new Thickness(8,13,8,7);
            stack.Children.Add(hints);
            foreach (var note in v.Notes.Where(x=>x!=v.Advice))
            {
                var item=Line("•  "+note,13);
                item.Margin=new Thickness(8,0,8,5);
                stack.Children.Add(item);
            }
            stack.Children.Add(Line("Прочерк означает, что показатель недоступен. Диапазоны и медианы учитывают только опросы без ошибок.",13));
            return new ScrollViewer {Content=stack,Background=Brushes.White,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        }

        void Connect()
        {
            var w=Dialog("UPSCheck  ·  Подключение",650,660);
            var p=new StackPanel {Margin=new Thickness(24,18,24,16)};
            w.Content=new ScrollViewer {Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            p.Children.Add(Line("Устройства Windows",19,true));
            p.Children.Add(Line("UPSCheck автоматически ищет ИБП USB HID и резервные батареи Windows. Если ИБП не появился, проверьте кабель передачи данных и наличие драйвера."));
            var usb=Line("Поиск интерфейсов…",13);
            p.Children.Add(usb);
            w.Loaded+=async (sender,e)=>{
                try
                {
                    var all=await Task.Run(()=>Endpoint.List());
                    var others=all.Where(x=>!slots.Any(s=>s.Key==x.Key)).Select(x=>Endpoint.UsbId(x.Key)).Where(x=>x!="").Distinct().Take(14);
                    string ids=string.Join("   ",others);
                    usb.Text="Распознано ИБП Windows · "+slots.Count(s=>!s.Manual)+(ids=="" ? "" :
                        "\nДругие интерфейсы HID и батарей (могут быть не ИБП)\n"+ids);
                }
                catch (Exception ex) {usb.Text=ex.Message;}
            };
            p.Children.Add(Line("Network UPS Tools",18,true));
            p.Children.Add(Line("Для устройств с уже настроенным драйвером NUT. Только чтение с локального сервера 127.0.0.1, порт 3493."));
            var nutRow=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,15)};
            var names=new ComboBox {Width=178,Margin=new Thickness(0,0,10,0),VerticalContentAlignment=VerticalAlignment.Center};
            var status=Line("",13);
            var add=Command("Подключить",()=>{},true);
            add.IsEnabled=false;
            Button discover=null;
            discover=Command("Найти в NUT",async ()=>{
                discover.IsEnabled=false;
                add.IsEnabled=false;
                try
                {
                    var list=await Task.Run(()=>Nut.Names());
                    names.ItemsSource=list;
                    names.SelectedIndex=list.Length>0 ? 0 : -1;
                    add.IsEnabled=list.Length>0;
                    status.Text=list.Length>0 ? "" : "Сервер NUT не вернул ни одного ИБП.";
                }
                catch(Exception ex) {status.Text="Не удалось получить список NUT. "+ex.GetBaseException().Message;}
                finally {discover.IsEnabled=true;}
            });
            nutRow.Children.Add(discover);nutRow.Children.Add(names);nutRow.Children.Add(add);
            p.Children.Add(nutRow);
            p.Children.Add(Line("Megatec Q1 · USB–COM или Cypress",18,true));
            p.Children.Add(Line("Выберите только ИБП с поддержкой Q1. Программа запрашивает состояние. Для COM используется 8N1. Напряжение АКБ иногда передаётся на один блок."));
            var ports=new ComboBox {Width=188,Margin=new Thickness(0,0,10,0),VerticalContentAlignment=VerticalAlignment.Center};
            var bridges=new System.Collections.Generic.Dictionary<string,string>();
            try
            {
                foreach (string port in SerialPort.GetPortNames()) ports.Items.Add(port);
                foreach (string path in Hid.Paths().Where(x=>Endpoint.UsbId(x)=="0665:5161"))
                {
                    string label="USB 0665:5161 · "+(bridges.Count+1);
                    bridges.Add(label,path);
                    ports.Items.Add(label);
                }
            }
            catch(Exception ex) {status.Text=ex.Message;}
            var speed=new ComboBox {Width=115,Margin=new Thickness(0,0,10,0),ItemsSource=new[]{2400,4800,9600,19200}, SelectedIndex=0,VerticalContentAlignment=VerticalAlignment.Center};
            var comRow=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,14)};
            var q1=Command("Запросить Q1",()=>{},true);
            q1.IsEnabled=false;
            ports.SelectionChanged+=(sender,e)=>{
                q1.IsEnabled=ports.SelectedItem!=null;
                speed.IsEnabled=ports.SelectedItem!=null && !bridges.ContainsKey((string)ports.SelectedItem);
            };
            comRow.Children.Add(ports);comRow.Children.Add(speed);comRow.Children.Add(q1);
            p.Children.Add(comRow);
            if (ports.Items.Count==0) status.Text="COM-порты и мосты Cypress 0665:5161 не найдены.";
            status.Foreground=Accent(Level.Warning);
            p.Children.Add(status);
            Func<string,Func<ISource>,Task> attach=async (key,create)=>{
                var existing=slots.FirstOrDefault(x=>x.Key==key);
                if (existing!=null) {Get<ComboBox>("Selector").SelectedItem=existing; Page(false); w.Close();return;}
                p.IsEnabled=false;
                status.Text="Проверяю ответ ИБП…";
                try
                {
                    var src=await Task.Run(create);
                    if (!w.IsVisible) {src.Dispose(); return;}
                    Add(src,key);
                    Page(false);
                    w.Close();
                }
                catch(Exception ex) {status.Text="Подключение не выполнено. "+ex.GetBaseException().Message;}
                finally { p.IsEnabled=true; }
            };
            add.Click+=async (sender,e)=>{
                var id=names.SelectedItem as string;
                if (id!=null) await attach("nut:"+id,()=>new Nut(id));
            };
            q1.Click+=async (sender,e)=>{
                var id=ports.SelectedItem as string; int rate=(int)speed.SelectedItem;
                if (id==null) return;
                if (bridges.ContainsKey(id)) await attach(Endpoint.Base(bridges[id]),()=>new Hid.Cypress(bridges[id]));
                else await attach("com:"+id,()=>new Megatec(id,rate));
            };
            var footer=new WrapPanel();
            var selected=Current;
            if (selected!=null && selected.Manual)
                footer.Children.Add(Command("Отключить "+selected.Info.Usb,()=>{ Release(selected);w.Close(); }));
            footer.Children.Add(Command("Закрыть",()=>w.Close()));
            p.Children.Add(footer);
            w.ShowDialog();
        }
    }
}
