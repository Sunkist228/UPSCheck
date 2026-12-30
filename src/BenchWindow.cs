using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace UpsCheck
{
    internal sealed partial class Dashboard
    {
        void ShowBench()
        {
            var w=Dialog("UPSCheck  ·  Нагрузочный стенд",1110,856);
            w.MinWidth=Math.Min(880,w.Width);
            var view=new BenchView(this,w);
            w.Content=view.Body;
            var pulse=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(400)};
            pulse.Tick+=(sender,e)=>view.Refresh();
            w.Closing+=(sender,e)=>{
                if (view.Running)
                {
                    e.Cancel=true;
                    MessageBox.Show(w,"Есть активные места. Восстановите питание, затем дождитесь завершения или остановите замеры.",
                        "Стенд",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
            };
            w.Closed+=(sender,e)=>pulse.Stop();
            pulse.Start();
            w.ShowDialog();
        }

        internal sealed class BenchView
        {
            readonly Dashboard dash;
            readonly Window owner;
            internal readonly DockPanel Body=new DockPanel {Margin=new Thickness(18,12,18,14)};
            internal readonly Cell[] Cells=new Cell[4];
            readonly TextBlock notice=Line("",14,true);
            public bool Running {get {return Cells.Any(c=>c.Active);}}
            public BenchView(Dashboard board,Window window)
            {
                dash=board;owner=window;
                var top=new DockPanel {Margin=new Thickness(6,0,0,3)};
                DockPanel.SetDock(top,Dock.Top);
                Body.Children.Add(top);
                var exit=Command("Готово",()=>owner.Close());
                DockPanel.SetDock(exit,Dock.Right);
                top.Children.Add(exit);
                var h=Line("Стенд   /   Ручная нагрузка",22,true);
                h.Margin=new Thickness(0);
                h.VerticalAlignment=VerticalAlignment.Center;
                top.Children.Add(h);
                var info=Line("Только отдельная тестовая нагрузка. Компьютер питается отдельно. Управление сетью и нагрузкой остаётся у оператора. При тревоге сразу восстановите входное питание.",13);
                info.Margin=new Thickness(6,3,6,6);
                DockPanel.SetDock(info,Dock.Top);Body.Children.Add(info);
                notice.Margin=new Thickness(6,6,6,0);
                DockPanel.SetDock(notice,Dock.Bottom);Body.Children.Add(notice);
                var grid=new UniformGrid {Rows=2,Columns=2,MinHeight=670};
                for(int i=0;i<4;i++)
                {
                    Cells[i]=new Cell(this,i+1);
                    grid.Children.Add(Cells[i].Card);
                }
                Body.Children.Add(new ScrollViewer {Content=grid,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                for(int i=0;i<Math.Min(4,dash.slots.Count);i++) Cells[i].DeviceBox.SelectedItem=dash.slots[i];
                Refresh();
            }
            public void Refresh()
            {
                foreach(var c in Cells) c.Refresh();
                var urgent=Cells.Where(c=>c.Alert).Select(c=>c.Number.ToString()).ToArray();
                notice.Text=urgent.Length>0 ? "Проверьте возврат сети на местах "+string.Join(", ",urgent)+"!" :
                    "Занято "+Cells.Count(c=>c.Active)+" из 4    ·    "+(dash.flow==null ? "Результаты сохраняются в истории" :
                    "Партия  "+dash.flow.Title)+"    ·    Вт·ч по введённым ваттам — оценка.";
                notice.Foreground=Accent(urgent.Length>0?Level.Alarm:Level.Unknown);
            }
            internal sealed class Cell
            {
                readonly BenchView view;
                readonly Dashboard dash;
                public readonly int Number;
                public readonly Border Card;
                internal readonly ComboBox DeviceBox,Profile;
                internal readonly TextBox WattBox,TimeBox,TagBox;
                internal readonly CheckBox Confirm;
                internal readonly Button ActionButton;
                readonly Button report;
                readonly TextBlock state=Line("",13,true), prompt=Line("",13), data=Line("",14,true), timeLabel=Line("",12);
                readonly Border banner;
                Slot bound;
                Run last;
                Record record;
                bool alerted;
                public bool Active {get {return last!=null && last.End==End.Running;}}
                public bool Alert {get {return last!=null && (last.Bench.Phase==BenchPhase.Restore ||
                    last.Bench.Phase==BenchPhase.Interrupted && !last.Bench.Restored);}}
                static ComboBox Choice()
                {
                    return new ComboBox {Height=31,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(6,2,6,2)};
                }
                static TextBox Entry(string value,int length)
                {
                    return new TextBox {Text=value,MaxLength=length,Height=31,Padding=new Thickness(6,2,6,2),
                        VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=Chart.Color("BFCFE4")};
                }
                static StackPanel Group(TextBlock label,Control field)
                {
                    var p=new StackPanel {Margin=new Thickness(0,0,8,0)};
                    label.Margin=new Thickness(0,0,0,3);
                    p.Children.Add(label);p.Children.Add(field);
                    return p;
                }
                public Cell(BenchView host,int number)
                {
                    view=host;dash=view.dash;Number=number;
                    var body=new StackPanel();
                    Card=new Border {CornerRadius=new CornerRadius(10),Margin=new Thickness(5),Padding=new Thickness(15,9,12,8),
                        Background=Brushes.White,BorderBrush=Chart.Color("D6E1F1"),BorderThickness=new Thickness(1),Child=body};
                    var header=new DockPanel();
                    state.VerticalAlignment=VerticalAlignment.Center;state.Margin=new Thickness(0,0,4,0);
                    state.HorizontalAlignment=HorizontalAlignment.Right;
                    header.Children.Add(Line("Место 0"+number,17,true));
                    header.Children.Add(state);
                    body.Children.Add(header);
                    DeviceBox=Choice();
                    DeviceBox.DisplayMemberPath="Display";
                    DeviceBox.ItemsSource=dash.slots;
                    DeviceBox.ToolTip="Сверьте номер ИБП с выбранным USB-устройством";
                    TagBox=Entry("",50);
                    var devices=new DockPanel();
                    var id=Group(Line("Инв. номер",12),TagBox);
                    id.Width=132;DockPanel.SetDock(id,Dock.Right);
                    devices.Children.Add(id);
                    devices.Children.Add(Group(Line("Подключённый ИБП",12),DeviceBox));body.Children.Add(devices);
                    var row=new DockPanel {Margin=new Thickness(0,6,0,0)};
                    WattBox=Entry("",24);
                    WattBox.ToolTip="Активная мощность на выходе одного ИБП. Введите общие ватты или два отдельных показания, например 148+149. Не складывайте измерения одной нагрузки.";
                    TimeBox=Entry("05:00",6);
                    Profile=Choice();
                    Profile.ItemsSource=new[]{"По времени","До низкого заряда"};
                    var time=Group(timeLabel,TimeBox);time.Width=127;
                    DockPanel.SetDock(time,Dock.Right);row.Children.Add(time);
                    var wattsLabel=Line("Нагрузка, Вт",12);
                    var power=Group(wattsLabel,WattBox);power.Width=128;
                    DockPanel.SetDock(power,Dock.Right);row.Children.Add(power);
                    row.Children.Add(Group(Line("Критерий",12),Profile));
                    body.Children.Add(row);
                    Profile.SelectionChanged+=(sender,e)=>{
                        bool low=Profile.SelectedIndex==1;
                        timeLabel.Text=low ? "Эталон, мин:сс" : "Цель, мин:сс";
                        TimeBox.Text=low ? "" : "05:00";
                        TimeBox.ToolTip=low ? "Время нового ИБП такой же модели до того же сигнала при равных условиях. Оставьте пустым для исходного замера." :
                            "От одной минуты до часа. Проверка минимума без оценки износа.";
                        if (Confirm!=null) Confirm.IsChecked=false;
                    };
                    Profile.SelectedIndex=0;
                    Confirm=new CheckBox {Content="Стенд готов, АКБ заряжена, нагрузка проверена",FontSize=12,
                        Margin=new Thickness(0,9,0,8),VerticalContentAlignment=VerticalAlignment.Center,
                        ToolTip="Нагрузка стабильна. Эталон, если введён, снят при той же мощности, температуре и критерии завершения."};
                    body.Children.Add(Confirm);
                    data.Margin=new Thickness(0,0,0,6);
                    body.Children.Add(data);
                    prompt.Margin=new Thickness(8,5,8,5);
                    banner=new Border {Child=prompt,CornerRadius=new CornerRadius(5),MinHeight=48,Margin=new Thickness(0,0,5,7)};
                    body.Children.Add(banner);
                    var commands=new DockPanel();
                    report=Command("Отчёт",()=>dash.ShowReport(last,record,view.owner));
                    DockPanel.SetDock(report,Dock.Right);commands.Children.Add(report);
                    ActionButton=Command("Начать замер",Toggle,true);
                    commands.Children.Add(ActionButton);
                    body.Children.Add(commands);
                    DeviceBox.SelectionChanged+=(sender,e)=>{
                        if (Active) return;
                        var s=DeviceBox.SelectedItem as Slot;
                        TagBox.Text=s==null ? "" : s.Tag;
                        Confirm.IsChecked=false;
                        if (s!=bound && s!=null) { last=null;record=null;bound=null;TimeBox.Text=Profile.SelectedIndex==0?"05:00":"";WattBox.Clear(); }
                    };
                    WattBox.TextChanged+=(sender,e)=>{
                        Confirm.IsChecked=false;
                        var input=new LoadTrial();
                        wattsLabel.Text=!WattBox.Text.Contains("+") ? "Нагрузка, Вт" :
                            input.SetPower(WattBox.Text) ? "Всего "+LoadTrial.PowerText(input.Watts)+" Вт" : "Введите Вт + Вт";
                    };
                    TimeBox.TextChanged+=(sender,e)=>Confirm.IsChecked=false;
                }
                void Toggle()
                {
                    if (Active)
                    {
                        dash.Finish(bound,End.Stopped);
                        view.Refresh();return;
                    }
                    var slot=DeviceBox.SelectedItem as Slot;
                    if (slot==null || slot.Active || slot.Busy || slot.Removed || dash.demo) return;
                    int seconds=0;
                    bool low=Profile.SelectedIndex==1;
                    var t=new LoadTrial {Station=Number,UntilLow=low,Confirmed=Confirm.IsChecked==true};
                    if (!t.SetPower(WattBox.Text) || (slot.Run!=null && slot.Run.Last.RatedPower>0 && t.Watts>slot.Run.Last.RatedPower))
                    { MessageBox.Show(view.owner,"Введите общую мощность или два отдельных показания (148+149) в пределах номинала ИБП. Допускается до трёх знаков после запятой.");return; }
                    if ((!low || !string.IsNullOrWhiteSpace(TimeBox.Text)) && (!LoadTrial.TimeInput(TimeBox.Text,out seconds) || (!low && seconds<60)))
                    { MessageBox.Show(view.owner,"Укажите минуты или мин:сс. Выдержка от 1 до 60 минут. Эталон можно оставить пустым.");return; }
                    t.MinimumSeconds=low?0:seconds;
                    t.ReferenceSeconds=low?seconds:0;
                    if (t.Invalid()!="") {MessageBox.Show(view.owner,t.Invalid());return;}
                    if (low && MessageBox.Show(view.owner,"Место "+Number+"  ·  "+slot.Info.Caption+
                        "\n\nРазряд до первого сигнала низкого заряда, максимум 60 минут. Выход может отключиться. "+
                        "Оставайтесь у стенда и сразу восстановите сеть при предупреждении. Используйте эталон только при совпадении условий. Начать?",
                        "Контроль автономности",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    if (slot.Active || slot.Busy || slot.Removed || slot!=DeviceBox.SelectedItem) return;
                    slot.Tag=TagBox.Text.Trim();
                    if (slot==dash.Current) dash.Get<TextBox>("TagBox").Text=slot.Tag;
                    bound=slot;record=null;alerted=false;
                    dash.Start(slot,false,t);
                    last=slot.Run;
                    view.Refresh();
                }
                public void Refresh()
                {
                    bool running=Active;
                    var slot=running?bound:DeviceBox.SelectedItem as Slot;
                    bool free=slot!=null && !slot.Busy && !slot.Active && !slot.Removed;
                    foreach (var control in new Control[]{DeviceBox,TagBox,Profile,WattBox,TimeBox,Confirm}) control.IsEnabled=!running;
                    ActionButton.IsEnabled=running || (!dash.demo && free && Confirm.IsChecked==true);
                    ActionButton.Content=running ? "Остановить наблюдение" : "Начать замер";
                    ActionButton.Background=running?Tint(Level.Alarm):Accent(Level.Unknown);
                    ActionButton.Foreground=running?Accent(Level.Alarm):Brushes.White;
                    if (last!=null && !running && record==null && bound.Run==last)
                    {
                        record=bound.Record;
                        if (record!=null) Confirm.IsChecked=false;
                    }
                    report.IsEnabled=last!=null && !running && !view.Running;
                    var sample=last!=null?last.Last:slot!=null && slot.Run!=null ? slot.Run.Last : new Sample();
                    var t=last==null ? null : last.Bench;
                    data.Text=(t==null ? "АКБ" : Format.Time(t.Seconds))+"   ·   "+Format.Num(sample.Charge,"%")+"   ·   "+
                        Format.Num(sample.Battery,"В")+"   ·   "+Format.Num(sample.Load,"%")+
                        (t!=null && t.Seconds>0 ? "   ·   "+(t.MeasuredWh.HasValue?"":"≈ ")+Evidence.Decimal(t.MeasuredWh??t.EstimateWh,"Вт·ч") : "");
                    Level level=Level.Unknown;
                    if (t==null)
                    {
                        state.Text=slot==null ? "Свободно" : !free ? "Идёт опрос" : "Настройка";
                        prompt.Text=dash.demo ? "Стенд недоступен в демонстрации." : slot==null ? "Выберите ИБП после подключения по USB." :
                            !free ? "Дождитесь окончания опроса этого ИБП." : "Сохраните питание от сети. Введите Вт по прибору или два показания отдельных нагрузок, например 148+149.";

                    }
                    else if (running)
                    {
                        state.Text=t.Phase==BenchPhase.Restore ? "Верните сеть" : t.Phase==BenchPhase.Discharge ? "На АКБ" :
                            t.Phase==BenchPhase.Ready ? "Готов к переходу" : "Исходный замер";
                        if (t.Phase==BenchPhase.Ready) level=Level.Calm;
                        prompt.Text=t.Prompt;
                    }
                    else
                    {
                        var v=Verdict.Analyze(last);
                        state.Text=v.Head;
                        level=v.Level;
                        prompt.Text=Alert ? t.Prompt : v.Advice;
                    }
                    if (Alert)
                    {
                        level=Level.Alarm;
                        if (!alerted) {alerted=true;System.Media.SystemSounds.Exclamation.Play();}
                    }
                    banner.Background=Tint(level);prompt.Foreground=state.Foreground=Accent(level);
                }
            }
        }
    }
}
