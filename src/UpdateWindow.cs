using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace UpsCheck
{
    internal sealed partial class Dashboard
    {
        bool checking, restart;
        string pending;
        string updateStatus="Проверка обновлений доступна вручную и автоматически.";
        readonly DispatcherTimer updateTimer=new DispatcherTimer {Interval=TimeSpan.FromHours(1)};
        Action showStatus;

        void ConfigureUpdates(bool enabled)
        {
            Button("UpdateButton").IsEnabled=enabled;
            if (!enabled) return;
            Window.Title+="  ·  "+Updates.Current.ToString(3);
            Button("UpdateButton").Click+=(sender,e)=>UpdateDialog();
            updateTimer.Tick+=(sender,e)=>CheckUpdates(false);
            Window.Loaded+=(sender,e)=>{
                if (File.Exists(Updates.ErrorFile))
                {
                    Button("UpdateButton").Foreground=Accent(Level.Warning);
                    updateStatus="Прошлое обновление не установлено. Проверьте права на запись в папку программы.";
                    try {updateStatus+=" "+File.ReadAllText(Updates.ErrorFile);} catch (IOException) {}
                }
                else CheckUpdates(false);
                updateTimer.Start();
            };
        }

        async void CheckUpdates(bool manual)
        {
            if (checking || closing || pending!=null || (!manual && !Updates.Due())) return;
            checking=true;
            updateStatus="Проверяю стабильный выпуск на GitHub…";
            if(showStatus!=null) showStatus();
            try
            {
                pending=await Task.Run(()=>Updates.Check());
                updateStatus=pending==null ? "Установлена последняя стабильная версия." :
                    "Подпись и содержимое версии "+Updates.Validate(pending).Version.ToString(3)+" проверены. Обновление готово.";
                if (pending!=null)
                {
                    Button("UpdateButton").Background=Tint(Level.Calm);
                    Button("UpdateButton").Foreground=Accent(Level.Calm);
                    Button("UpdateButton").Content="Обновить";
                }
            }
            catch(Exception e)
            {
                pending=null;
                updateStatus="Не удалось проверить обновление. "+e.GetBaseException().Message;
            }
            finally
            {
                checking=false;
                if(showStatus!=null) showStatus();
            }
        }

        void InstallOnClose()
        {
            updateTimer.Stop();
            if (pending==null || (!restart && !Updates.Enabled)) return;
            try {Updates.Launch(pending,restart);}
            catch(Exception e){Error("Не удалось запустить обновление. "+e.Message);}
        }

        void UpdateDialog()
        {
            var w=Dialog("UPSCheck  ·  Обновления",635,450);
            var p=new StackPanel { Margin=new Thickness(25) };
            w.Content=new ScrollViewer {Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            p.Children.Add(Line("UPSCheck  "+Updates.Current.ToString(3),23,true));
            p.Children.Add(Line("Стабильный выпуск   ·   GitHub / Sunkist228 / UPSCheck"));
            var auto=new CheckBox { Content="Обновлять автоматически",IsChecked=Updates.Enabled,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,9) };
            p.Children.Add(auto);
            p.Children.Add(Line("Раз в сутки программа проверяет GitHub и загружает подписанный выпуск. Установка происходит при выходе, когда проверки ИБП завершены. Отчёты и номера устройств остаются на компьютере."));
            var status=Line("",14,true);
            status.Margin=new Thickness(0,20,0,20);
            p.Children.Add(status);
            var row=new WrapPanel();
            var check=Command("Проверить",()=>CheckUpdates(true));
            var install=Command("Обновить и перезапустить",()=>{
                if(slots.Any(s=>s.Active || s.Busy))
                {
                    MessageBox.Show(w,"Дождитесь окончания опроса всех ИБП.","UPSCheck");
                    return;
                }
                restart=true;
                w.Close();
                Window.Close();
            },true);
            row.Children.Add(check);
            row.Children.Add(install);
            row.Children.Add(Command("Закрыть",()=>w.Close()));
            p.Children.Add(row);
            showStatus=()=>{
                status.Text=updateStatus;
                check.IsEnabled=!checking && pending==null;
                install.IsEnabled=pending!=null && !checking;
            };
            auto.Click+=(s,e)=>{
                try {Updates.Enabled=auto.IsChecked==true; if(Updates.Enabled) CheckUpdates(false);}
                catch(Exception ex){auto.IsChecked=Updates.Enabled;Error(ex.Message);}
            };
            showStatus();
            w.Closed+=(sender,e)=>showStatus=null;
            w.ShowDialog();
        }
    }
}
