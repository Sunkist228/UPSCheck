using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using UpsCheck;

partial class Tests
{
    static int checks;
    static void Check(bool ok,string label)
    {
        if (!ok) throw new Exception(label);
        checks++;
    }

    static void Render(Dashboard board, string name, int width=1134, int height=748)
    {
        var element=(FrameworkElement)board.Window.Content;
        Snapshot(element,name,width,height);
    }

    static void Snapshot(FrameworkElement element,string name,int width,int height)
    {
        var size=new Size(width,height);
        element.Measure(size);
        element.Arrange(new Rect(size));
        element.UpdateLayout();
        element.Dispatcher.Invoke(new Action(()=>{}),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        element.UpdateLayout();
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var file=File.Create("artifacts/"+name+".png")) encoder.Save(file);
    }

    static Run Example()
    {
        var demo=new DemoSource();
        var r=new Run {Device=demo.Info,Started=new DateTime(2026,1,1)};
        for(int i=0;i<=15;i++)
        {
            var s=demo.Poll();
            s.At=i*2;
            r.Add(s);
        }
        return r;
    }

    static void UI(Archive archive)
    {
        var app=new Application();
        var board=new Dashboard(archive,true,true);
        Render(board,"Empty");
        var selector=board.Get<ComboBox>("Selector");
        board.Get<CheckBox>("AutoStart").IsChecked=false;
        board.Add(new DemoSource(),"example");
        var slot=(Slot)selector.SelectedItem;
        slot.Run=Example();
        board.Draw();
        Check(board.Get<Button>("Label").IsEnabled,"print on completed run");
        Check(!board.Get<Button>("StartTest").IsEnabled,"no self test from demo");
        board.Get<RadioButton>("DetailedMode").IsChecked=true;
        Check(slot.Selection==Mode.Detailed && slot.Run.Mode==Mode.Auto,"detailed mode selection independent");
        board.Get<RadioButton>("AutoMode").IsChecked=true;
        LabelTests(board,slot.Run);
        Render(board,"Demo");
        Snapshot(Dashboard.Overview(slot.Run,Verdict.Analyze(slot.Run)),"Overview",775,560);
        board.Get<RadioButton>("GraphPct").IsChecked=true;
        board.Draw();
        Render(board,"Percent",965,603);
        board.Add(new DemoSource(),"second");
        Check(selector.Items.Count==2,"two slots");
        selector.SelectedIndex=1;
        Check(board.Get<TextBlock>("Charge").Text=="—","no stale charge on device switch");
        selector.SelectedIndex=0;
        Check(board.Get<TextBlock>("Charge").Text=="96 %","slot restored");
        board.Get<Button>("HistoryTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(board,"History");
        Check(board.Get<DataGrid>("Records").Items.Count>=1,"history");
        Check(board.Get<Button>("HistoryLabels").IsEnabled,"history print");
        var more=Example();
        more.Started=more.Started.AddDays(1);
        more.Tag="К-016";
        archive.Save(more);
        board.Get<Button>("HistoryTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        board.Get<DataGrid>("Records").SelectAll();
        Check(board.Get<DataGrid>("Records").SelectedItems.Count==2,"batch selection");
        Check(board.Get<Button>("HistoryLabels").Content.ToString().EndsWith("2") && !board.Get<Button>("HistoryResult").IsEnabled,"batch print controls");
        board.Get<Button>("HistoryTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(board.Get<DataGrid>("Records").SelectedItems.Count==2,"batch selection preserved");
        Render(board,"BatchHistory");
        board.Get<TextBox>("Search").Text="none-at-all";
        Check(board.Get<DataGrid>("Records").Items.Count==0,"history search");
        Check(!board.Get<Button>("HistoryLabels").IsEnabled,"no selection, no print");
        var sync=System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(app.Dispatcher));
        try { FlowTests(); BenchUI(); }
        finally { System.Threading.SynchronizationContext.SetSynchronizationContext(sync); }
        app.Shutdown();
    }

    static int Preview(string directory)
    {
        var archive=new Archive(directory);
        var latest=archive.Items.First();
        var app=new Application();
        var board=new Dashboard(archive,false,true);
        board.Get<CheckBox>("AutoStart").IsChecked=false;
        board.Add(new Fake(),"preview");
        var slot=(Slot)board.Get<ComboBox>("Selector").SelectedItem;
        slot.Run=latest.Run;
        slot.Record=latest;
        slot.Info=latest.Run.Device;
        if (latest.Run.Mode==Mode.Detailed) board.Get<RadioButton>("DetailedMode").IsChecked=true;
        board.Get<TextBox>("TagBox").Text=latest.Run.Tag;
        board.Get<CheckBox>("AutoStart").IsChecked=true;
        board.Get<Button>("AddSource").IsEnabled=true;
        board.Get<Button>("Refresh").IsEnabled=true;
        board.Draw();
        Render(board,"UPSCheck");
        Snapshot(Dashboard.Overview(slot.Run,Verdict.Analyze(slot.Run)),"Status",775,565);
        File.WriteAllText("artifacts/UPSCheck-report.txt",Report.Text(slot.Run,archive.Previous(slot.Run)),Encoding.UTF8);
        File.WriteAllText("artifacts/UPSCheck-data.csv",Report.Csv(slot.Run),Encoding.UTF8);
        using (var file=File.Create("artifacts/UPSCheck-report.pdf"))
            new ReportBook(new[]{slot.Run},archive.Previous).Pdf(file);
        SampleLabels(board,latest.Run);
        app.Shutdown();
        return 0;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding=Encoding.UTF8;
            if (args.Contains("--verify-package")) return VerifyRelease(false);
            if (args.Contains("--verify-github")) return VerifyRelease(true);
            UpdateTests();
            if (args.Contains("--live-ui")) return LiveUI();
            if (args.Contains("--live-flow")) return LiveUI(true);
            if (args.Length==2 && args[0]=="--preview") return Preview(args[1]);
            Protocols();
            Scenarios();
            DiagnosticTests();
            BenchTests();
            SheetTests();
            Directory.CreateDirectory("artifacts");
            var directory="artifacts/test-"+Guid.NewGuid().ToString("N");
            var archive=new Archive(directory);
            var r=Example();
            Check(r.End==End.Complete,"auto complete");
            Check(Verdict.Analyze(r).Level==Level.Calm,"typical HID");
            archive.Save(r);
            var copy=new Archive(directory);
            Check(copy.Items.Count==1 && copy.Items[0].Run.Last.Charge==96,"save and load");
            copy.Retag(copy.Items[0],"К-015");
            Check(new Archive(directory).Items[0].Run.Tag=="К-015","update tag");
            Check(File.ReadAllText(Path.Combine(copy.Items[0].Folder,"Отчёт.txt")).Contains("К-015"),"update report");
            UI(copy);
            Console.WriteLine("OK "+checks);
            return 0;
        }
        catch (Exception e) {Console.WriteLine(e.ToString()); return 1;}
    }
}
