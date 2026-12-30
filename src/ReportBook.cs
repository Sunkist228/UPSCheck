using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Linq;

namespace UpsCheck
{
    // One immutable print job. Break long reports at row boundaries, and start every UPS on a new sheet.
    internal sealed class ReportBook : PrintLayout
    {
        const int W=1680, H=2376, Left=96, Top=239, Column=717, Bottom=2186;
        readonly List<Page> pages=new List<Page>();
        public readonly int Count;
        public override int Pages {get{return pages.Count;}}
        protected override int Images {get{return Pages;}}
        protected override string Title {get{return "UPSCheck · отчёты ("+Count+")";}}
        public override RectangleF Slot(int i) {return new RectangleF(0,0,210,297);}
        public override IEnumerable<int> OnPage(int page) {yield return page;}
        protected override void Validate(PageSettings p)
        {
            if (Math.Abs(p.Bounds.Width*.254f-210)>1 || Math.Abs(p.Bounds.Height*.254f-297)>1 ||
                !Area(p).Contains(new RectangleF(11,10,188,277)))
                throw new InvalidOperationException("Выберите бумагу A4 и книжную ориентацию. Проверьте поля принтера.");
        }

        sealed class Row
        {
            public string Key,Value;
            public bool Heading;
            public int X,Y,Height;
        }
        sealed class Page
        {
            public string Name,Stamp,Number,Result;
            public Level Level;
            public int Index,Total;
            public readonly List<Row> Rows=new List<Row>();
        }
        static Bitmap Paper()
        {
            var image=new Bitmap(W,H,PixelFormat.Format24bppRgb);
            image.SetResolution(203.2f,203.2f);
            return image;
        }
        static Font Face(float size,bool bold=false)
        {
            return new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel);
        }
        static int Height(Graphics g,string value,Font f,int width)
        {
            return (int)Math.Ceiling(g.MeasureString(value,f,width).Height);
        }
        public ReportBook(IEnumerable<Run> runs,Func<Run,Run> previous)
        {
            Copies=1;
            var list=runs.ToArray();
            Count=list.Length;
            if (Count==0) throw new ArgumentException("Выберите хотя бы один отчёт.");
            using (var paper=Paper())
            using (var g=Graphics.FromImage(paper))
            using (var face=Face(23))
            using (var head=Face(22,true))
            {
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                foreach(var run in list)
                {
                    if (run.End==End.Running) throw new ArgumentException("Дождитесь окончания проверки.");
                    var verdict=Verdict.Analyze(run);
                    int start=pages.Count;
                    Func<Page> create=()=>{
                        var page=new Page {Name=run.Device.Caption,Stamp=run.Started.ToString("dd.MM.yyyy   HH:mm:ss"),
                            Number=run.Piece+"   "+(run.Demo ? "ДЕМО" : "")+"   "+(string.IsNullOrWhiteSpace(run.Tag) ?
                                (string.IsNullOrWhiteSpace(run.Device.Serial) ? "Подпись __________________" : run.Device.Serial) : run.Tag),
                            Result=verdict.Head,Level=verdict.Level,Index=pages.Count-start+1};
                        pages.Add(page);
                        return page;
                    };
                    var current=create();
                    int x=Left,y=Top;
                    string section="УСТРОЙСТВО И ПРОВЕРКА";
                    Action advance=()=>{
                        if (x==Left) x=W-Left-Column;
                        else {current=create();x=Left;}
                        y=Top;
                    };
                    Action<string> heading=text=>{
                        int h=Height(g,text,head,Column-22)+18;
                        if (y+h+90>Bottom) advance();
                        current.Rows.Add(new Row {X=x,Y=y,Value=text,Height=h,Heading=true});
                        y+=h+2;
                    };
                    Action<string,string> add=(key,value)=>{
                        value=(value??"").Trim();
                        if (key!=null && section!="УСТРОЙСТВО И ПРОВЕРКА")
                            value=System.Text.RegularExpressions.Regex.Replace(value,@" {2,}","  ·  ");
                        if(value=="—  ·  —") value="—";
                        int h=key==null ? Height(g,value,face,Column-18)+11 :
                            Math.Max(Height(g,key,face,327),Height(g,value,face,357))+10;
                        if (y+h>Bottom) {advance();heading(section+"   /   ПРОДОЛЖЕНИЕ");}
                        current.Rows.Add(new Row {X=x,Y=y,Key=key,Value=value,Height=h});
                        y+=h;
                    };
                    heading(section);
                    int index=0;
                    Report.Describe(run,previous==null ? null : previous(run),
                        text=>{if(index>0)add(null,text);},add,
                        title=>{
                            index++;
                            if (index==1) title="ЗАКЛЮЧЕНИЕ";
                            if (index==3) title="ПИТАНИЕ   /   ПОСЛЕДНЕЕ И ДИАПАЗОН";
                            if (index==5) title="АВТОНОМНОСТЬ   /   НЕПРЕРЫВНЫЙ РАЗРЯД";
                            if (index==6) title="СИГНАЛЫ В ПОСЛЕДНЕМ ОПРОСЕ";
                            section=title;
                            y+=18;
                            heading(title);
                        });
                    for (int i=start;i<pages.Count;i++) pages[i].Total=pages.Count-start;
                }
            }
        }

        public override Bitmap Render(int i)
        {
            var p=pages[i];
            var bitmap=Paper();
            using (var g=Graphics.FromImage(bitmap))
            using (var face=Face(23))
            using (var head=Face(22,true))
            using (var large=Face(41,true))
            using (var medium=Face(27,true))
            using (var muted=new SolidBrush(Color.FromArgb(63,80,103)))
            using (var ink=new SolidBrush(Color.FromArgb(19,35,63)))
            using (var blue=new SolidBrush(Color.FromArgb(34,75,171)))
            using (var light=new SolidBrush(Color.FromArgb(232,239,250)))
            using (var stroke=new Pen(Color.FromArgb(213,223,236),2))
            using (var trim=new StringFormat {FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            using (var right=new StringFormat {Alignment=StringAlignment.Far,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
            {
                g.Clear(Color.White);
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                g.FillRectangle(blue,Left,86,11,101);
                g.DrawString("UPSCheck     /     ПРОТОКОЛ ПРОВЕРКИ ИБП",head,blue,Left+32,85);
                g.DrawString(p.Name,large,ink,new RectangleF(Left+30,125,920,65),trim);
                g.DrawString(p.Stamp,face,muted,new RectangleF(1020,85,565,45),right);
                g.DrawString(p.Result,medium,p.Level==Level.Alarm ? Brushes.DarkRed : p.Level==Level.Warning ? Brushes.SaddleBrown :
                    p.Level==Level.Calm ? Brushes.DarkGreen : ink,new RectangleF(1020,138,565,48),right);
                g.DrawLine(stroke,Left,209,W-Left,209);
                g.DrawLine(stroke,W/2,Top,W/2,Bottom);
                foreach(var row in p.Rows)
                {
                    if (row.Heading)
                    {
                        g.FillRectangle(light,row.X,row.Y,Column,row.Height);
                        g.DrawString(row.Value,head,blue,new RectangleF(row.X+11,row.Y+8,Column-22,row.Height-8));
                    }
                    else
                    {
                        if (row.Key!=null)
                        {
                            g.DrawString(row.Key,face,muted,new RectangleF(row.X+7,row.Y+4,327,row.Height-4));
                            g.DrawString(row.Value,face,ink,new RectangleF(row.X+350,row.Y+4,357,row.Height-4));
                        }
                        else g.DrawString(row.Value,face,ink,new RectangleF(row.X+8,row.Y+4,Column-18,row.Height-4));
                        g.DrawLine(stroke,row.X,row.Y+row.Height,row.X+Column,row.Y+row.Height);
                    }
                }
                g.DrawLine(stroke,Left,2214,W-Left,2214);
                g.DrawString(p.Number.Trim(),head,ink,new RectangleF(Left,2239,550,45),trim);
                g.DrawString("Прочерк означает отсутствие данных",face,muted,619,2239);
                g.DrawString("Стр. "+p.Index+" из "+p.Total,head,ink,new RectangleF(1180,2239,402,45),right);
            }
            return bitmap;
        }
    }
}
