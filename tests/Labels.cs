using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows;
using UpsCheck;

partial class Tests
{
    static void SheetTests()
    {
        var r=Example();
        r.Tag="АКБ-19";
        var first=new LabelCard(r);
        r.Tag="АКБ-20";
        Check(first.Number.Contains("АКБ-19"),"snapshot");
        Check(first.Finding.Contains("не проверена"),"no false autonomy");
        r.End=End.Stopped;
        Check(new LabelCard(r).State.Contains("НЕ ЗАВЕРШЕНА"),"stopped label");
        r.Data[1].Replace=true;
        var fault=new LabelCard(r);
        Check(fault.State.Contains("ТРЕВОГА") && fault.Finding.Contains("замена"),"alarm on label");
        r.End=End.Running;
        bool rejected=false;
        try { new LabelCard(r); } catch (ArgumentException) {rejected=true;}
        Check(rejected,"no provisional label");
        foreach (var size in LabelSize.Options)
        {
            var a4=new LabelSheet(new[]{first,fault},size,false,size.Capacity-1,2);
            Check(a4.Pages==2 && a4.OnPage(0).Count()==1 && a4.OnPage(1).Count()==3,"A4 wrap");
            Check(a4.Slot(0).X>a4.Slot(1).X && a4.Slot(0).Y>a4.Slot(1).Y,"sheet order");
            Check(a4.Fits(210,297,new RectangleF(5,5,200,287)),"A4 margins");
            Check(!a4.Fits(297,210,new RectangleF(0,0,297,210)),"wrong orientation");
            Check(!a4.Fits(210,297,new RectangleF(0,0,90,100)),"unprintable");
            var single=new LabelSheet(new[]{first,fault},size,true,9,2);
            Check(single.Pages==4 && single.Offset==0 && single.OnPage(2).Single()==2,"single pages");
            Check(single.Fits(size.Width,size.Height,new RectangleF(1,1,size.Width-2,size.Height-2)),"roll margins");
            Check(!single.Fits(210,297,new RectangleF(0,0,210,297)),"roll size mismatch");
        }
    }

    static void Export(LabelSheet sheet,string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using(var file=File.Create(path)) sheet.Pdf(file);
    }
    static Dashboard.Labels Editor(Dashboard board,params Run[] runs)
    {
        var dialog=new Window {Resources=board.Window.Resources,FontFamily=board.Window.FontFamily,FontSize=14};
        var editor=new Dashboard.Labels(dialog,runs);
        var root=new System.Windows.Controls.Grid {Background=Chart.Color("F3F6FB")};
        root.Children.Add(editor.Body);
        dialog.Content=root;
        return editor;
    }
    static void LabelView(Dashboard.Labels editor,string name)
    {
        Snapshot((FrameworkElement)editor.Body.Parent,name,855,616);
    }
    static void LabelTests(Dashboard board,Run r)
    {
        var second=Example();
        second.Data[2].Replace=true;
        second.Device.Model="Super Long Technology Power Backup 10000 AVR Plus";
        second.Device.Serial="ABCDEFGHIJKLMNOPQRSTUVWXYZ1234567890ABCDEF";
        var editor=Editor(board,r,second);
        editor.Note.Text="Склад 1, полка 3";
        editor.Position.SelectedIndex=20;
        editor.Copies.SelectedIndex=1;
        Check(editor.Sheet().Count==4 && editor.Sheet().Pages==2,"copies across pages");
        LabelView(editor,"Two-labels");
        Export(editor.Sheet(),"artifacts/A4-batch.pdf");
        editor.Move(1);
        Check(editor.Note.Text=="","separate notes");
        editor.Note.Text="Заменить АКБ";
        editor.Paper.SelectedIndex=1;
        Check(editor.Sheet().Pages==4 && !editor.Position.IsEnabled,"roll preview");
        for (int i=0;i<LabelSize.Options.Length;i++)
        {
            editor.SizeBox.SelectedIndex=i;
            var sheet=editor.Sheet();
            Export(sheet,"artifacts/Roll-"+sheet.Size.Width+".pdf");
        }
        editor.Move(-1);
        Check(editor.Note.Text=="Склад 1, полка 3","note retained");
    }

    static void SampleLabels(Dashboard board,Run run)
    {
        var editor=Editor(board,run);
        LabelView(editor,"Labels");
        Export(editor.Sheet(),"output/pdf/UPSCheck-UT650EG-A4.pdf");
        editor.Paper.SelectedIndex=1;
        Export(editor.Sheet(),"output/pdf/UPSCheck-UT650EG-58x40.pdf");
        LabelView(editor,"Roll");
    }
}
