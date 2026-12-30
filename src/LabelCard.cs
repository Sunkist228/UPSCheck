using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;

namespace UpsCheck
{
    // Take a snapshot before showing the dialog. A different UPS may use the port by print time.
    internal sealed class LabelCard
    {
        public readonly string Model, Number, Stamp, State, Watts, Charge, Battery, Load, Finding, Mode;
        public readonly Level Level;
        public string Note="";

        public LabelCard(Run run)
        {
            if (run==null || run.Device==null || run.End==End.Running)
                throw new ArgumentException("Дождитесь окончания проверки.");
            var v=Verdict.Analyze(run);
            var s=run.Last;
            Model=run.Device.Caption;
            Stamp=run.Started.ToString("dd.MM.yyyy  HH:mm");
            Mode=run.LotNumber>0 ? run.Piece+" · "+run.ModeName : run.ModeName;
            Level=v.Level;
            State=(run.Demo ? "ДЕМО · " : "")+v.Head.ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(run.Tag)) Number="Инв. №  "+run.Tag.Trim();
            else if (!string.IsNullOrWhiteSpace(run.Device.Serial)) Number="S/N  "+run.Device.Serial.Trim();
            else Number=run.LotNumber>0 ? run.LotName+"  ·  "+run.Piece : "";
            Watts=s.RatedPower.HasValue ? Format.Num(s.RatedPower,"Вт") : "";
            Charge=Format.Num(s.Charge,"%");
            Battery=Format.Num(s.Battery,"В");
            Load=Format.Num(s.Load,"%");
            if (v.Level==Level.Alarm)
                Finding=run.Data.Any(x=>x.Fault==true) ? "Сбой ИБП / перезаряд" :
                    run.Data.Any(x=>x.Hot==true) ? "Перегрев" :
                    run.Data.Any(x=>x.Shutdown==true) ? "Сигнал отключения" :
                    run.Data.Any(x=>x.Missing==true) ? "Батарея не обнаружена" :
                    run.Data.Any(x=>x.Replace==true) ? "Требуется замена АКБ" :
                    run.Data.Any(x=>x.Overload==true) ? "Перегрузка" :
                    run.Data.Any(x=>x.OtherAlarm==true) ? "Авария / выход отключён" : "Ошибка самотеста";
            else if (run.End!=End.Complete) Finding=run.EndText;
            else if (run.Bench!=null && run.Bench.Valid)
                Finding=Format.Num(run.Bench.Watts,"Вт")+" · "+Format.Time(run.Bench.Seconds)+
                    (run.Bench.Ratio.HasValue ? " · "+Format.Num(run.Bench.Ratio,"%")+" времени" : "");
            else if (v.Level==Level.Warning)
                Finding=run.Data.Any(x=>x.Low==true) ? "Низкий заряд или резерв" :
                    v.Errors+v.Gaps>0 ? "Пропуски связи" :
                    run.Data.Any(x=>x.OutOfRange==true) ? "Напряжение / частота вне нормы" :
                    "См. предупреждения в отчёте";
            else if (v.Battery.Seconds>0) Finding="На АКБ  "+Format.Time(v.Battery.Seconds)+(v.Battery.LongestReturned ? " · сеть вернулась" : "");
            else Finding="Автономность не проверена";
        }

        static void Write(Graphics g,string value,float x,float y,float width,float height,float px,
            bool bold=false,StringAlignment align=StringAlignment.Near,bool preserveSuffix=false)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            using (var format=new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment=align;
                format.LineAlignment=StringAlignment.Center;
                format.FormatFlags=StringFormatFlags.NoWrap;
                format.Trimming=StringTrimming.EllipsisCharacter;
                for (float size=px;;size--)
                using (var font=new Font("Arial",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                {
                    if (g.MeasureString(value,font,10000,format).Width>width)
                    {
                        if (size>21) continue;
                        if (preserveSuffix)
                        {
                            int take=Math.Min(36,value.Length-1);
                            while (take>6)
                            {
                                int head=(take+1)/2;
                                string shortened=value.Substring(0,head)+"…"+value.Substring(value.Length-(take-head));
                                if (g.MeasureString(shortened,font,10000,format).Width<=width)
                                {
                                    value=shortened;
                                    break;
                                }
                                take--;
                            }
                        }
                    }
                    g.DrawString(value,font,Brushes.Black,new RectangleF(x,y,width,height),format);
                    return;
                }
            }
        }

        public Bitmap Image(LabelSize size,bool frame)
        {
            const int dotsPerMm=20;
            var bitmap=new Bitmap(size.Width*dotsPerMm,size.Height*dotsPerMm,PixelFormat.Format24bppRgb);
            bitmap.SetResolution(508,508);
            using (var g=Graphics.FromImage(bitmap))
            using (var fine=new Pen(Color.Black,1.6f))
            using (var thick=new Pen(Color.Black,4) {StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {
                g.Clear(Color.White);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TextRenderingHint=TextRenderingHint.AntiAlias;
                g.ScaleTransform(bitmap.Width/580f,bitmap.Height/400f);
                if (frame) g.DrawRectangle(fine,1,1,578,398);
                if (Level==Level.Alarm || Level==Level.Warning)
                {
                    g.DrawPolygon(thick,new[]{new Point(24,56),new Point(43,23),new Point(62,56)});
                    g.DrawLine(thick,43,35,43,43);
                    g.FillEllipse(Brushes.Black,40,47,6,6);
                }
                else
                {
                    g.DrawEllipse(thick,25,24,34,34);
                    if (Level==Level.Calm)
                        g.DrawLines(thick,new[]{new Point(33,41),new Point(40,48),new Point(52,34)});
                    else { g.FillEllipse(Brushes.Black,39,30,6,6); g.DrawLine(thick,42,41,42,51); }
                }
                Write(g,State,74,16,Watts==""?482:361,51,30,true);
                Write(g,Watts,438,16,119,51,30,true,StringAlignment.Far);
                g.DrawLine(thick,24,72,556,72);
                Write(g,Model,23,78,534,44,35,true,StringAlignment.Near,true);
                if (Number=="")
                {
                    Write(g,"Инв. №",23,122,108,38,25,true);
                    g.DrawLine(fine,130,151,557,151);
                }
                else Write(g,Number,23,122,534,38,27,true,StringAlignment.Near,true);
                g.DrawLine(fine,23,168,557,168);
                Write(g,"Заряд",23,176,160,29,24);
                Write(g,"Батарея",190,176,200,29,24,false,StringAlignment.Center);
                Write(g,"Нагрузка",393,176,164,29,24,false,StringAlignment.Far);
                Write(g,Charge,23,206,160,43,35,true);
                Write(g,Battery,190,206,200,43,35,true,StringAlignment.Center);
                Write(g,Load,393,206,164,43,35,true,StringAlignment.Far);
                g.DrawLine(fine,23,257,557,257);
                Write(g,Finding,23,262,534,37,26,true);
                Write(g,Mode,23,300,225,35,24);
                Write(g,Stamp,247,300,310,35,24,false,StringAlignment.Far);
                Write(g,"UPSCheck",23,344,136,35,23,true);
                if (string.IsNullOrWhiteSpace(Note)) g.DrawLine(fine,167,373,557,373);
                else Write(g,Note.Trim(),161,342,396,37,25,true,StringAlignment.Far);
            }
            return bitmap;
        }
    }
}
