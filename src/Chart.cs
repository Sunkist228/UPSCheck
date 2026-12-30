using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace UpsCheck
{
    internal static class Chart
    {
        public static SolidColorBrush Color(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+hex));
            brush.Freeze();
            return brush;
        }

        static readonly Brush grid=Color("E1E9F5"), ink=Color("607494"), blue=Color("2855D9"), green=Color("129D83");

        static void Label(Canvas c, string text, double x, double y)
        {
            var t=new TextBlock {Text=text,Foreground=ink,FontSize=12};
            Canvas.SetLeft(t,x); Canvas.SetTop(t,y);
            c.Children.Add(t);
        }

        public static bool Plot(Canvas c, List<Sample> samples, bool percent)
        {
            c.Children.Clear();
            double left=57, right=c.ActualWidth-22, bottom=c.ActualHeight-24, top=10;
            if (right <= left || bottom <= top) return false;
            Func<Sample,double?> a=s=>percent?s.Charge:s.Input;
            Func<Sample,double?> b=s=>percent?s.Load:s.Output;
            var clean=samples.Where(s=>s.Reliable);
            var numbers = clean.Select(a).Concat(clean.Select(b)).Where(v=>v.HasValue).Select(v=>v.Value).ToList();
            double lo=0, hi=percent ? 100 : 250;
            if (numbers.Count>0 && !percent)
            {
                double diff=numbers.Max()-numbers.Min();
                double step=diff>50 ? 10 : diff>15 ? 5 : 2;
                lo=Math.Max(0, Math.Floor((numbers.Min()-step)/step)*step);
                hi=Math.Ceiling((numbers.Max()+step)/step)*step;
                if (hi-lo<12) { lo=Math.Max(0,lo-4); hi=lo+12; }
            }
            if (numbers.Count>0 && percent) hi=Math.Max(hi,Math.Ceiling(numbers.Max()/10)*10);
            double maxT=samples.Count==0 ? 30 : Math.Max(10,samples.Last().At);
            for (int i=0;i<3;i++)
            {
                double t=i/2.0,y=bottom-(bottom-top)*t;
                c.Children.Add(new Line{X1=left,Y1=y,X2=right,Y2=y,Stroke=grid,StrokeThickness=1});
                Label(c,Format.Num(lo+t*(hi-lo),percent ? "%" : "В"),0,y-9);
            }
            for (int i=0;i<=4;i++)
            {
                double t=i*maxT/4;
                string unit=maxT<90 ? Math.Round(t)+" с" : Math.Floor(t/60)+":"+((int)t%60).ToString("00");
                Label(c,unit, left+(right-left)*i/4-(i==4 ? 21 : 8), bottom+5);
            }
            if (numbers.Count==0) return false;
            for (int series=0;series<2;series++)
            {
                var pick=series==0?a:b;
                var stroke=series==0?blue:green;
                double last=-10;
                Polyline line=null;
                Point? end=null;
                foreach (var s in samples)
                {
                    var value=pick(s);
                    if (!s.Reliable || !value.HasValue) { line=null; continue; }
                    var point=new Point(left+(right-left)*s.At/maxT,bottom-(bottom-top)*(value.Value-lo)/(hi-lo));
                    if (line==null || s.At-last>5)
                    {
                        line=new Polyline{Stroke=stroke,StrokeThickness=series==0?2.8:2.4,StrokeLineJoin=PenLineJoin.Round};
                        if (series==1 && !percent) line.StrokeDashArray=new DoubleCollection {4,2};
                        c.Children.Add(line);
                        Dot(c,point,stroke,4);
                    }
                    line.Points.Add(point);
                    last=s.At;
                    end=point;
                }
                if (end.HasValue) Dot(c,end.Value,stroke,7);
            }
            return true;
        }

        static void Dot(Canvas c, Point p, Brush brush, int size)
        {
            var dot=new Ellipse{Width=size,Height=size,Fill=brush};
            Canvas.SetLeft(dot,p.X-size/2.0);
            Canvas.SetTop(dot,p.Y-size/2.0);
            c.Children.Add(dot);
        }
    }
}
