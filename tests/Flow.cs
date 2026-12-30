using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UpsCheck;

partial class Tests
{
    static void Press(Dashboard board,string name)
    {
        board.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void FlowTests()
    {
        var path="artifacts/flow-"+Guid.NewGuid().ToString("N");
        var archive=new Archive(path);
        archive.Save(Example());
        var board=new Dashboard(archive,false,true);
        var selector=board.Get<ComboBox>("Selector");
        board.Get<CheckBox>("AutoStart").IsChecked=false;
        board.Add(new DemoSource(),"connected");
        board.BeginFlow("Приёмка",Mode.Quick,true);
        var first=(Slot)selector.SelectedItem;
        Check(first.Active && first.Run.LotNumber==1 && first.Run.Mode==Mode.Quick,"start on connected");
        board.Add(new DemoSource(),"new");
        var second=(Slot)selector.SelectedItem;
        Check(second.Run.LotNumber==2 && second.Active && first.Active,"parallel slots");
        board.Add(new DemoSource(),"new");
        Check(selector.Items.Count==2,"no duplicate enumeration");
        board.Add(new DemoSource(),"removed");
        var third=(Slot)selector.SelectedItem;
        Check(third.Run.LotNumber==3 && !third.Run.TestRequested,"automatic passive flow");
        Check(!board.Get<CheckBox>("AutoStart").IsEnabled && !board.Get<Button>("StartTest").IsEnabled,"stream lock");
        foreach(var slot in new[]{second,third,first})
        {
            slot.Run.Data=Example().Data.Take(6).ToList();
            slot.Run.Device.Serial="";
            if (slot==second) slot.Run.Data[3].Replace=true;
            board.Finish(slot,slot==third?End.Removed:End.Complete);
        }
        Press(board,"HistoryTab");
        var grid=board.Get<DataGrid>("Records");
        Check(grid.Items.Count==3,"lot includes only current records");
        Press(board,"SelectAll");
        Check(board.Selected().Length==3,"select all includes interruptions");
        Press(board,"AllReady");
        var selected=board.Selected().Select(x=>x.Run).ToArray();
        Check(selected.Length==2 && selected[0].LotNumber==1 && selected[1].LotNumber==2,"finish out of order, print in lot order");
        Check(board.Get<Button>("HistoryPrint").IsEnabled && board.Get<Button>("HistoryLabels").IsEnabled,"print selected");
        Check(Verdict.Analyze(selected[1]).Level==Level.Alarm,"include completed alarms");
        var cards=selected.Select(r=>new LabelCard(r)).ToArray();
        Check(cards[0].Number.Contains("001") && cards[1].Mode.Contains("002"),"lot markers on label");
        Export(new LabelSheet(cards,LabelSize.Options[0],false,0,1),"artifacts/lot-labels.pdf");
        var job=new ReportBook(selected,archive.Previous);
        Check(job.Count==2 && job.Pages>=2 && job.OnPage(1).Single()==1,"batch reports start on new page");
        Check(Report.Text(selected[0]).Contains("Приёмка") && Report.Text(selected[1]).Contains("№ 002"),"lot on report");
        using (var file=File.Create("artifacts/lot-reports.pdf")) job.Pdf(file);
        Render(board,"Lot");
        board.Get<TextBox>("Search").Text="002";
        Press(board,"AllReady");
        Check(board.Selected().Length==1 && board.Selected()[0].Run.LotNumber==2,"filter before printing");
        board.EndFlow();
        Check(board.Get<CheckBox>("AutoStart").IsChecked==false && grid.Items.Count==3,"stop restores previous autostart");
        board.Add(new DemoSource(),"outside");
        Check(((Slot)selector.Items[3]).Run==null,"outside stream");
        var saved=new Archive(path);
        var restored=new Dashboard(saved,false,true);
        var combo=restored.Get<ComboBox>("Lots");
        Check(combo.Items.Count==2 && saved.Items.Count==4,"lot persisted");
        combo.SelectedIndex=1;
        Press(restored,"AllReady");
        Check(restored.Selected().Length==2 && restored.Selected()[1].Run.LotNumber==2,"print lot after restart");
        var flow=Lot.Create("",Mode.Auto);
        Check(!flow.Include(new Run{Mode=Mode.SelfTest}) && !flow.Include(new Run{Mode=Mode.Battery}) &&
            !flow.Include(new Run{Demo=true}) && !flow.Include(first.Run),"no adoption of active test or existing records");
        bool rejected=false;
        try {Lot.Create("",Mode.SelfTest);} catch(ArgumentException) {rejected=true;}
        Check(rejected,"no self test profile");
        var longRun=Transfer();
        longRun.Device.Model="Испытательный стенд 750";
        longRun.Device.Serial="ДЛИННЫЙ-СЕРИЙНЫЙ-НОМЕР-12891122-0854";
        longRun.Tag="Инвентарный номер 00000123";
        for(int i=0;i<5;i++) longRun.Data[i].Error="Ошибка измерения "+i+" "+new string('А',230);
        var many=new ReportBook(new[]{longRun},null);
        Check(many.Pages>=2,"long report wraps to additional pages");
        using (var file=File.Create("artifacts/lot-long.pdf")) many.Pdf(file);
        bool provisional=false;
        try {new ReportBook(new[]{new Run()},null);} catch(ArgumentException) {provisional=true;}
        Check(provisional,"no unfinished report printing");
    }
}
