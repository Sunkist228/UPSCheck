using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UpsCheck
{
    internal sealed partial class Dashboard
    {
        void ShowPrint(Window owner,Run[] runs)
        {
            if (runs.Length==0) return;
            try
            {
                var job=new ReportBook(runs,archive.Previous);
                var w=Dialog("UPSCheck  ·  Печать отчётов",850,880);
                w.Owner=owner;
                w.MinWidth=Math.Min(740,w.Width);
                var panel=new DockPanel {Margin=new Thickness(18)};
                var actions=new DockPanel {Margin=new Thickness(0,0,0,12)};
                DockPanel.SetDock(actions,Dock.Top);
                panel.Children.Add(actions);
                int page=0;
                var counter=Line("",15,true);
                counter.Margin=new Thickness(14,0,0,0);
                counter.VerticalAlignment=VerticalAlignment.Center;
                var preview=new Image {Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(preview,BitmapScalingMode.HighQuality);
                var view=new ScrollViewer {Content=preview,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
                var zoom=new CheckBox {Content="По ширине",VerticalAlignment=VerticalAlignment.Center};
                zoom.Click+=(s,e)=>view.VerticalScrollBarVisibility=zoom.IsChecked==true ?
                    ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
                var buttons=new WrapPanel();
                DockPanel.SetDock(buttons,Dock.Right);
                buttons.Children.Add(Command("Сохранить PDF…",()=>{
                    var save=new Microsoft.Win32.SaveFileDialog {FileName="UPSCheck-"+runs[0].Started.ToString("yyyyMMdd-HHmmss"),
                        DefaultExt=".pdf",Filter="Отчёты PDF|*.pdf"};
                    if (save.ShowDialog(w)!=true) return;
                    try
                    {
                        using(var buffer=new MemoryStream())
                        {
                            job.Pdf(buffer);
                            File.WriteAllBytes(save.FileName,buffer.ToArray());
                        }
                        counter.Text="PDF сохранён";
                    }
                    catch(Exception ex){MessageBox.Show(w,ex.Message,"Ошибка сохранения PDF");}
                }));
                buttons.Children.Add(Command("Печать…",()=>{
                    try {if(job.Print(w)) counter.Text="Передано на печать";}
                    catch(Exception ex){MessageBox.Show(w,ex.Message,"Проверьте параметры печати");}
                },true));
                actions.Children.Add(buttons);
                DockPanel.SetDock(zoom,Dock.Right);
                zoom.Margin=new Thickness(4,0,18,0);
                actions.Children.Add(zoom);
                Action<int> show=null;
                var back=Command("←",()=>show(-1));
                var next=Command("→",()=>show(1));
                actions.Children.Add(back);
                actions.Children.Add(next);
                actions.Children.Add(counter);
                show=delta=>{
                    page+=delta;
                    back.IsEnabled=page>0;
                    next.IsEnabled=page<job.Pages-1;
                    counter.Text="Лист "+(page+1)+" из "+job.Pages+"   ·   Отчётов "+job.Count;
                    using (var bitmap=job.Render(page))
                    using (var stream=new MemoryStream())
                    {
                        bitmap.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
                        stream.Position=0;
                        var source=new BitmapImage();
                        source.BeginInit();
                        source.CacheOption=BitmapCacheOption.OnLoad;
                        source.StreamSource=stream;
                        source.EndInit();
                        source.Freeze();
                        preview.Source=source;
                    }
                    view.ScrollToTop();
                };
                show(0);
                panel.Children.Add(view);
                w.Content=panel;
                w.ShowDialog();
            }
            catch(Exception e) {Error("Не удалось подготовить отчёт. "+e.GetBaseException().Message);}
        }
    }
}
