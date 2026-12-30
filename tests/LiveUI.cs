using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using UpsCheck;

partial class Tests
{
    // Runs only when explicitly requested, using real local HID/Windows UPS interfaces.
    static int LiveUI()
    {
        var app=new Application();
        var output="artifacts/Gui-"+DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var archive=new Archive(output);
        var board=new Dashboard(archive,false);
        var window=board.Window;
        window.ShowInTaskbar=false;
        window.ShowActivated=false;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-20000;
        window.Top=0;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(500)};
        bool captured=false;
        int code=1;
        timer.Tick+=(sender,e)=>{
            var slot=board.Get<ComboBox>("Selector").SelectedItem as Slot;
            if (!captured && slot!=null && slot.Active && slot.Run.Data.Count>=3)
            {
                captured=true;Render(board,"Live");
            }
            if (archive.Items.Count>0)
            {
                timer.Stop();
                var record=archive.Items[0];
                Render(board,"Result");
                Console.WriteLine(record.Folder+" · "+record.Result+" · "+record.Run.Data.Count);
                code=record.Run.End==End.Complete && record.Run.Data.All(s=>s.Live) ? 0 : 2;
                window.Close();
            }
            else if (watch.Elapsed.TotalSeconds>105 || (watch.Elapsed.TotalSeconds>10 && slot==null))
            {
                timer.Stop();
                Console.WriteLine("Timeout: "+board.Get<TextBlock>("Advice").Text);
                window.Close();
            }
        };
        timer.Start();
        app.Run(window);
        return code;
    }
}
