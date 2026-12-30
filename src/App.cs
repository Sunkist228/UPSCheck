using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;

[assembly: AssemblyTitle("UPSCheck")]
[assembly: AssemblyDescription("Диагностика ИБП через USB")]
[assembly: AssemblyProduct("UPSCheck")]
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]

namespace UpsCheck
{
    internal sealed class DemoSource : ISource
    {
        public Device Info {get; private set;}
        int index;
        public DemoSource()
        {
            Info=new Device {Model="Demo 1000",Maker="ИБП",Usb="DEMO",Serial="DEMO-01",Protocol="Симулятор"};
        }
        public Sample Poll()
        {
            var i=index++;
            return new Sample {Input=229+Math.Round(2*Math.Sin(i*.73)),Output=230+Math.Round(Math.Cos(i*.72)),
                Load=24+i%4, Power=144+6*(i%4), RatedPower=600, AC=true, Charge=96, Charging=true, Battery=27.2,
                Runtime=1980-i, Overload=false, Replace=false, Test=1, Discharging=false, Low=false};
        }
        public void Dispose() {}
    }

    internal static class App
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length>0 && args[0]=="--install-update") return Updates.Install(args);
            if (args.Length>0 && args[0]=="--health")
            {
                try
                {
                    using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
                    {
                        var test=(Window)System.Windows.Markup.XamlReader.Load(stream);
                        return test.FindName("UpdateButton")!=null && Release.Key().Length>400 ? 0 : 1;
                    }
                }
                catch { return 1; }
            }
            bool batch=Array.IndexOf(args,"--check")>=0;
            try
            {
                if (batch)
                {
                    int output=Array.IndexOf(args,"--out");
                    string folder=output<0 ? Batch.DefaultDirectory : args[output+1];
                    var mode=Array.IndexOf(args,"--quick")>=0 ? Mode.Quick : Array.IndexOf(args,"--detailed")>=0 ? Mode.Detailed : Mode.Auto;
                    var task=Task.Run(()=>Batch.Check(folder,mode,Array.IndexOf(args,"--nut")>=0));
                    return task.Wait(TimeSpan.FromSeconds(mode==Mode.Detailed ? 360 : 150)) ? task.Result : 1;
                }
                bool demo=Array.IndexOf(args,"--demo")>=0;
                var app=new Application();
                var archive=new Archive(demo?Path.Combine(Batch.DefaultDirectory,"Demo"):Batch.DefaultDirectory);
                var view=new Dashboard(archive,demo);
                return app.Run(view.Window);
            }
            catch(Exception e)
            {
                if (!batch) MessageBox.Show(e.GetBaseException().Message,"UPSCheck",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
