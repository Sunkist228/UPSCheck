using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace UpsCheck
{
    internal sealed class Lot
    {
        public string Id;
        public string Title {get;set;}
        public Mode Mode;
        public int Count;

        internal static Lot Create(string name,Mode mode)
        {
            if (mode!=Mode.Auto && mode!=Mode.Quick && mode!=Mode.Detailed)
                throw new ArgumentException("Для потока доступна только проверка от сети без управления ИБП.");
            string stamp=DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss");
            return new Lot {Id=Guid.NewGuid().ToString("N"),Mode=mode,
                Title=string.IsNullOrWhiteSpace(name) ? "Партия "+stamp : name.Trim()+" · "+stamp};
        }
        internal bool Include(Run run)
        {
            if (run==null || run.Demo || run.End!=End.Running || run.LotNumber>0 ||
                (run.Mode!=Mode.Quick && run.Mode!=Mode.Detailed && run.Mode!=Mode.Auto && run.Mode!=Mode.Bench)) return false;
            run.LotId=Id;
            run.LotName=Title;
            run.LotNumber=++Count;
            return true;
        }
    }

    internal sealed partial class Dashboard
    {
        Lot flow;
        bool changingLot;
        string lotFilter="";
        void ConfigureFlow()
        {
            Button("FlowButton").Click+=(sender,e)=>{
                if (flow==null) ChooseFlow();
                else {SelectLot(flow.Id);Page(true);}
            };
            Button("HistoryFlow").Click+=(sender,e)=>{
                if (flow==null) ChooseFlow(); else EndFlow();
            };
            Get<ComboBox>("Lots").SelectionChanged+=(sender,e)=>{
                var selected=Get<ComboBox>("Lots").SelectedItem as Lot;
                if (!changingLot && selected!=null) SelectLot(selected.Id);
            };
            Button("SelectAll").Click+=(sender,e)=>Get<DataGrid>("Records").SelectAll();
            Button("AllReady").Click+=(sender,e)=>{
                var grid=Get<DataGrid>("Records");
                grid.UnselectAll();
                foreach (var item in grid.Items.Cast<Record>().Where(x=>x.Run.End==End.Complete))
                    grid.SelectedItems.Add(item);
                HistoryButtons();
            };
            Button("HistoryFlow").IsEnabled=Button("FlowButton").IsEnabled=!demo;
        }

        internal Record[] Selected()
        {
            var grid=Get<DataGrid>("Records");
            var selected=new HashSet<Record>(grid.SelectedItems.Cast<Record>());
            return grid.Items.Cast<Record>().Where(selected.Contains).ToArray();
        }
        void SelectLot(string id)
        {
            lotFilter=id;
            Get<TextBox>("Search").Clear();
            Filter();
        }
        void ListLots()
        {
            var lots=new List<Lot> {new Lot {Id="",Title="Все проверки"}};
            if (flow!=null) lots.Add(flow);
            foreach (var slot in slots.Where(x=>x.Active && x.Run.LotNumber>0))
                if (!lots.Any(l=>l.Id==slot.Run.LotId)) lots.Add(new Lot {Id=slot.Run.LotId,Title=slot.Run.LotName});
            foreach (var g in archive.Items.Where(x=>x.Run.LotNumber>0).GroupBy(x=>x.Run.LotId))
                if (!lots.Any(l=>l.Id==g.Key)) lots.Add(new Lot {Id=g.Key,Title=g.First().Run.LotName});
            var combo=Get<ComboBox>("Lots");
            changingLot=true;
            try
            {
                if (!lots.Any(l=>l.Id==lotFilter)) lotFilter="";
                combo.ItemsSource=lots;
                combo.SelectedItem=lots.First(x=>x.Id==lotFilter);
            }
            finally {changingLot=false;}
        }
        void FlowState()
        {
            bool active=flow!=null;
            int ongoing=slots.Count(s=>s.Active && active && s.Run.LotId==flow.Id);
            int saved=active ? archive.Items.Count(x=>x.Run.LotId==flow.Id) : 0;
            Button("FlowButton").Content=active ? "Поток  ·  Сохранено "+saved+"  →" : "Начать поток…";
            Button("FlowButton").ToolTip=active ? flow.Title+"  ·  Открыть партию для печати" :
                "Автоматическая нумерация и сохранение проверок одной партии";
            Button("FlowButton").Background=active ? Tint(Level.Calm) : System.Windows.Media.Brushes.White;
            Button("HistoryFlow").Content=active ? "Завершить поток" : "Начать поток…";
            Button("HistoryFlow").ToolTip=active ? "Текущие проверки завершатся в этой партии. Следующие подключения будут проверяться в обычном режиме." : "Создать новую партию";
            Text("LotStatus",active ? "Поток   ·   В работе "+ongoing+"   ·   Сохранено "+saved+"   ·   "+flow.Title :
                lotFilter=="" ? "Подключайте ИБП по одному или одновременно" : "Проверки партии по порядку подключения");
            Get<CheckBox>("AutoStart").IsEnabled=!active;
        }

        void ChooseFlow()
        {
            if (demo || closing || flow!=null) return;
            var w=Dialog("UPSCheck  ·  Поток",585,477);
            var p=new StackPanel {Margin=new Thickness(25,19,25,17)};
            w.Content=new ScrollViewer {Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            p.Children.Add(Line("Новая партия ИБП",22,true));
            p.Children.Add(Line("Подключайте устройства по очереди или через разные USB-порты. Дождитесь сохранения результата перед отсоединением. Каждый новый запуск получит следующий номер."));
            p.Children.Add(Line("Название партии  ·  по желанию",13,true));
            var name=new TextBox {MaxLength=26,Padding=new Thickness(7,6,7,6),Margin=new Thickness(0,0,0,10)};
            p.Children.Add(name);
            p.Children.Add(Line("Режим для новых подключений",13,true));
            var modes=new ComboBox {ItemsSource=new[]{"Авто    ·    30–90 с","Быстрая    ·    10 с","Подробная    ·    5 мин"},
                SelectedIndex=0,Padding=new Thickness(7),Margin=new Thickness(0,0,0,12)};
            p.Children.Add(modes);
            var connected=new CheckBox {IsChecked=true,Content="Включить уже подключённые ИБП",Margin=new Thickness(0,0,0,7)};
            p.Children.Add(connected);
            p.Children.Add(Line("Текущие обычные проверки сохранят свой режим. Для свободных ИБП начнётся новый опрос. Самотест в потоке отключён.",13));
            var row=new WrapPanel {Margin=new Thickness(0,6,0,0)};
            row.Children.Add(Command("Начать поток",()=>{
                var mode=new[]{Mode.Auto,Mode.Quick,Mode.Detailed}[modes.SelectedIndex];
                w.Close();
                BeginFlow(name.Text,mode,connected.IsChecked==true);
            },true));
            row.Children.Add(Command("Отмена",()=>w.Close()));
            p.Children.Add(row);
            w.ShowDialog();
        }

        bool previousAuto;
        internal void BeginFlow(string name,Mode mode,bool connected)
        {
            if (demo || closing || flow!=null) return;
            flow=Lot.Create(name,mode);
            previousAuto=Get<CheckBox>("AutoStart").IsChecked==true;
            Get<CheckBox>("AutoStart").IsChecked=true;
            if (connected)
            {
                foreach (var slot in slots.ToArray())
                {
                    if (slot.Active) { flow.Include(slot.Run); slot.Selection=mode; }
                    else if (!slot.Busy && !slot.Removed) { slot.Selection=mode; Start(slot); }
                }
            }
            foreach(var slot in slots.Where(s=>s.Selection==Mode.Battery)) slot.Selection=mode;
            SelectLot(flow.Id);
            SelectSlot();
            FlowState();
        }
        internal void EndFlow()
        {
            if (flow==null) return;
            var id=flow.Id;
            flow=null;
            Get<CheckBox>("AutoStart").IsChecked=previousAuto;
            SelectLot(id);
            Draw();
        }
    }
}
