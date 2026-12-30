using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace UpsCheck
{
    internal sealed class LabelSize
    {
        public readonly int Width,Height;
        public int Columns { get {return 195/Width;} }
        public int Capacity { get {return Columns*(282/Height);} }
        public LabelSize(int width,int height) {Width=width; Height=height;}
        public override string ToString() {return Width+" × "+Height+" мм";}
        public static readonly LabelSize[] Options={new LabelSize(58,40),new LabelSize(40,30),new LabelSize(50,30),new LabelSize(70,45)};
    }

    internal sealed class LabelSheet : PrintLayout
    {
        public readonly LabelSize Size;
        public readonly LabelCard[] Cards;
        public readonly bool Roll;
        public readonly int Offset;
        public override int PageWidth {get {return Roll ? Size.Width : 210;}}
        public override int PageHeight {get {return Roll ? Size.Height : 297;}}
        public int PerPage {get {return Roll ? 1 : Size.Capacity;}}
        public int Count {get {return Cards.Length*Copies;}}
        public override int Pages {get {return (Count+Offset+PerPage-1)/PerPage;}}
        protected override string Title {get {return "UPSCheck · ярлыки ("+Count+")";}}
        protected override int Images {get {return Cards.Length;}}
        public override Bitmap Render(int i) {return Cards[i].Image(Size,!Roll);}

        public LabelSheet(LabelCard[] cards,LabelSize size,bool roll,int offset,int copies)
        {
            Size=size;
            Roll=roll;
            Cards=cards;
            Copies=copies;
            Offset=roll ? 0 : offset;
            if (cards.Length<1 || copies<1 || copies>20 || Offset<0 || Offset>=PerPage)
                throw new ArgumentException("Проверьте количество ярлыков и начальную позицию.");
        }

        public override RectangleF Slot(int i)
        {
            if (Roll) return new RectangleF(0,0,Size.Width,Size.Height);
            int k=(i+Offset)%PerPage,cols=Size.Columns;
            return new RectangleF((PageWidth-cols*Size.Width)/2f+k%cols*Size.Width,
                (PageHeight-(PerPage/cols)*Size.Height)/2f+k/cols*Size.Height,Size.Width,Size.Height);
        }
        public override IEnumerable<int> OnPage(int page)
        {
            int from=page*PerPage-Offset;
            for (int i=Math.Max(0,from);i<Math.Min(Count,from+PerPage);i++) yield return i;
        }
        public bool Fits(float width,float height,RectangleF printable)
        {
            if (Math.Abs(width-PageWidth)>1 || Math.Abs(height-PageHeight)>1) return false;
            for(int i=0;i<Math.Min(Count,PerPage);i++)
            {
                var rect=Slot(i);
                if (Roll) rect.Inflate(-1.5f,-1.5f);
                if (!printable.Contains(rect)) return false;
            }
            return true;
        }

        protected override void Validate(PageSettings p)
        {
            if (!Fits(p.Bounds.Width*.254f,p.Bounds.Height*.254f,Area(p)))
                throw new InvalidOperationException("Проверьте формат бумаги, ориентацию и поля в свойствах принтера. Нужен формат "+
                    (Roll ? Size.ToString() : "A4, книжная ориентация")+". Ярлыки должны помещаться без обрезки.");
        }
    }

    internal abstract class PrintLayout
    {
        public int Copies {get; protected set;}
        public virtual int PageWidth {get {return 210;}}
        public virtual int PageHeight {get {return 297;}}
        public abstract int Pages {get;}
        protected abstract string Title {get;}
        protected abstract int Images {get;}
        protected abstract void Validate(PageSettings p);
        public abstract Bitmap Render(int i);
        public abstract RectangleF Slot(int i);
        public abstract IEnumerable<int> OnPage(int page);

        sealed class Parent : Forms.IWin32Window
        {
            public IntPtr Handle {get; private set;}
            public Parent(System.Windows.Window window) {Handle=new WindowInteropHelper(window).Handle;}
        }

        protected static RectangleF Area(PageSettings p)
        {
            var a=p.PrintableArea;
            return new RectangleF(a.X*.254f,a.Y*.254f,a.Width*.254f,a.Height*.254f);
        }
        public bool Print(System.Windows.Window owner)
        {
            using (var doc=new PrintDocument())
            using (var dialog=new Forms.PrintDialog())
            {
                doc.DocumentName=Title;
                doc.OriginAtMargins=false;
                dialog.Document=doc;
                dialog.UseEXDialog=true;
                dialog.AllowPrintToFile=false;
                dialog.AllowSomePages=false;
                dialog.AllowSelection=false;
                if (dialog.ShowDialog(new Parent(owner))!=Forms.DialogResult.OK) return false;
                Validate(doc.DefaultPageSettings);
                if (doc.PrinterSettings.CanDuplex) doc.PrinterSettings.Duplex=Duplex.Simplex;
                int page=0;
                doc.PrintPage+=(sender,e)=>{
                    Validate(e.PageSettings);
                    var area=Area(e.PageSettings);
                    e.Graphics.PageUnit=GraphicsUnit.Millimeter;
                    foreach (var i in OnPage(page))
                    {
                        var rect=Slot(i);
                        rect.Offset(-area.X,-area.Y);
                        using(var image=Render(i/Copies)) e.Graphics.DrawImage(image,rect);
                    }
                    e.HasMorePages=++page<Pages;
                };
                doc.Print();
                return page==Pages;
            }
        }

        // Reuse the RGB image's zlib stream with the PDF PNG predictor. No printer driver required.
        static byte[] CompressedPixels(Bitmap image)
        {
            using(var png=new MemoryStream())
            using(var result=new MemoryStream())
            {
                image.Save(png,ImageFormat.Png);
                byte[] b=png.ToArray();
                if (b[24]!=8 || b[25]!=2 || b[28]!=0) throw new InvalidDataException("Ожидалось изображение RGB.");
                for(int pos=8;pos+12<=b.Length;)
                {
                    int n=(b[pos]<<24)|(b[pos+1]<<16)|(b[pos+2]<<8)|b[pos+3];
                    if(n<0 || n>b.Length-pos-12) throw new InvalidDataException("Ошибка кодирования страницы.");
                    if(Encoding.ASCII.GetString(b,pos+4,4)=="IDAT") result.Write(b,pos+8,n);
                    pos+=12+n;
                }
                if(result.Length==0) throw new InvalidDataException("Пустое изображение страницы.");
                return result.ToArray();
            }
        }
        static string Pt(float mm) { return (mm*72.0/25.4).ToString("0.#####",CultureInfo.InvariantCulture); }

        public void Pdf(Stream file)
        {
            var offsets=new List<long>();
            Action<string> write=text=>{
                var bytes=Encoding.ASCII.GetBytes(text);
                file.Write(bytes,0,bytes.Length);
            };
            Action begin=()=>{offsets.Add(file.Position);write(offsets.Count+" 0 obj\n");};
            write("%PDF-1.4\n");
            begin(); write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            begin(); write("<< /Type /Pages /Count "+Pages+" /Kids ["+
                string.Join(" ",Enumerable.Range(0,Pages).Select(p=>(3+2*p)+" 0 R"))+"] >>\nendobj\n");
            int imageBase=3+Pages*2;
            for (int page=0;page<Pages;page++)
            {
                var refs=new StringBuilder();
                var content=new StringBuilder();
                foreach(int i in OnPage(page))
                {
                    RectangleF r=Slot(i);
                    refs.Append("/L"+i+" "+(imageBase+i/Copies)+" 0 R ");
                    content.Append("q "+Pt(r.Width)+" 0 0 "+Pt(r.Height)+" "+Pt(r.X)+" "+Pt(PageHeight-r.Bottom)+" cm /L"+i+" Do Q\n");
                }
                begin();
                write("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 "+Pt(PageWidth)+" "+Pt(PageHeight)+
                    "] /Resources << /XObject << "+refs+">> >> /Contents "+(4+page*2)+" 0 R >>\nendobj\n");
                begin();
                write("<< /Length "+content.Length+" >>\nstream\n"+content+"endstream\nendobj\n");
            }
            for (int i=0;i<Images;i++)
            using (var image=Render(i))
            {
                byte[] pixels=CompressedPixels(image);
                begin();
                write("<< /Type /XObject /Subtype /Image /Width "+image.Width+" /Height "+image.Height+
                    " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /Columns "+
                    image.Width+" /BitsPerComponent 8 >> /Length "+pixels.Length+" >>\nstream\n");
                file.Write(pixels,0,pixels.Length);
                write("\nendstream\nendobj\n");
            }
            long start=file.Position;
            write("xref\n0 "+(offsets.Count+1)+"\n0000000000 65535 f \n");
            foreach(long offset in offsets) write(offset.ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
            write("trailer\n<< /Size "+(offsets.Count+1)+" /Root 1 0 R >>\nstartxref\n"+start+"\n%%EOF\n");
        }
    }
}
