using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UpsCheck
{
    internal sealed partial class Dashboard
    {
        void ShowLabels(Window owner,Run[] runs)
        {
            if (runs.Length==0) return;
            try
            {
                var dialog=Dialog("UPSCheck  ·  Печать ярлыков",875,655);
                dialog.Owner=owner;
                dialog.MinWidth=Math.Min(800,dialog.Width);
                dialog.MinHeight=Math.Min(595,dialog.Height);
                var editor=new Labels(dialog,runs);
                dialog.Content=editor.Body;
                dialog.ShowDialog();
            }
            catch(Exception e) { Error("Не удалось открыть ярлыки. "+e.GetBaseException().Message); }
        }

        internal sealed class Labels
        {
            readonly Window owner;
            readonly LabelCard[] cards;
            internal readonly DockPanel Body=new DockPanel {Margin=new Thickness(22,16,22,18)};
            internal readonly ComboBox SizeBox=Choice(LabelSize.Options);
            internal readonly ComboBox Paper=Choice(new[]{"Лист A4","Одна на страницу"});
            internal readonly ComboBox Copies=Choice(Enumerable.Range(1,20).ToArray());
            internal readonly ComboBox Position=new ComboBox {Height=33,VerticalContentAlignment=VerticalAlignment.Center};
            internal readonly TextBox Note=new TextBox {MaxLength=26,Height=35,Padding=new Thickness(9,5,9,5),BorderBrush=Chart.Color("C7D3E5")};
            readonly Image image=new Image {Stretch=Stretch.Uniform};
            readonly UniformGrid plan=new UniformGrid();
            readonly TextBlock count=Line("",14,true),hint=Line("",13),status=Line("",13);
            readonly TextBlock startLabel=Line("Первая ячейка",13);
            readonly Button previous,next;
            int index;
            bool updating;

            static ComboBox Choice(System.Collections.IEnumerable list)
            {
                return new ComboBox {ItemsSource=list,SelectedIndex=0,Height=33,VerticalContentAlignment=VerticalAlignment.Center,
                    HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(7,3,7,3)};
            }
            public Labels(Window window,Run[] runs)
            {
                owner=window;
                cards=runs.Select(r=>new LabelCard(r)).ToArray();
                var footer=new DockPanel {Margin=new Thickness(0,14,0,0)};
                DockPanel.SetDock(footer,Dock.Bottom);
                Body.Children.Add(footer);
                var actions=new StackPanel {Orientation=Orientation.Horizontal};
                DockPanel.SetDock(actions,Dock.Right);
                actions.Children.Add(Command("Закрыть",()=>owner.Close()));
                actions.Children.Add(Command("Сохранить PDF…",Save));
                actions.Children.Add(Command("Печать…",Print,true));
                footer.Children.Add(actions);
                status.Margin=new Thickness(0,0,8,0);
                status.VerticalAlignment=VerticalAlignment.Center;
                footer.Children.Add(status);

                var header=new DockPanel {Margin=new Thickness(0,0,0,12)};
                DockPanel.SetDock(header,Dock.Top);
                Body.Children.Add(header);
                var navigation=new StackPanel {Orientation=Orientation.Horizontal};
                DockPanel.SetDock(navigation,Dock.Right);
                previous=Command("←",()=>Move(-1));
                next=Command("→",()=>Move(1));
                previous.ToolTip="Предыдущий ярлык";
                next.ToolTip="Следующий ярлык";
                navigation.Children.Add(previous);
                navigation.Children.Add(next);
                if (cards.Length>1) header.Children.Add(navigation);
                count.VerticalAlignment=VerticalAlignment.Center;
                count.FontSize=20;
                count.Margin=new Thickness(0,0,8,0);
                header.Children.Add(count);

                var settings=new StackPanel {Width=240,Margin=new Thickness(20,0,1,0)};
                DockPanel.SetDock(settings,Dock.Right);
                Body.Children.Add(settings);
                settings.Children.Add(Line("Формат бумаги",13));
                settings.Children.Add(Paper);
                settings.Children.Add(new Border {Height=11});
                settings.Children.Add(Line("Размер ярлыка",13));
                settings.Children.Add(SizeBox);
                var row=new DockPanel {Margin=new Thickness(0,12,0,0)};
                var copies=new StackPanel {Width=85,Margin=new Thickness(0,0,14,0)};
                copies.Children.Add(Line("Копий",13));
                copies.Children.Add(Copies);
                row.Children.Add(copies);
                var start=new StackPanel();
                start.Children.Add(startLabel);
                start.Children.Add(Position);
                row.Children.Add(start);
                settings.Children.Add(row);
                settings.Children.Add(new Border {Height=13});
                settings.Children.Add(plan);
                hint.Margin=new Thickness(0,11,0,0);
                settings.Children.Add(hint);

                var main=new DockPanel();
                Body.Children.Add(main);
                var extra=new StackPanel {Margin=new Thickness(0,10,0,0)};
                DockPanel.SetDock(extra,Dock.Bottom);
                extra.Children.Add(Line("Пометка на ярлыке",13));
                extra.Children.Add(Note);
                main.Children.Add(extra);
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                main.Children.Add(new Border {Background=Brushes.White,BorderBrush=Chart.Color("D9E3F2"),BorderThickness=new Thickness(1),
                    CornerRadius=new CornerRadius(12),Padding=new Thickness(13),Child=image});
                SizeBox.SelectionChanged+=(sender,e)=>Layout();
                Paper.SelectionChanged+=(sender,e)=>Layout();
                Copies.SelectionChanged+=(sender,e)=>Refresh();
                Position.SelectionChanged+=(sender,e)=>Refresh();
                Note.TextChanged+=(sender,e)=>{
                    if (updating) return;
                    cards[index].Note=Note.Text;
                    Preview();
                };
                Layout();
                Move(0);
            }
            internal LabelSheet Sheet()
            {
                return new LabelSheet(cards,(LabelSize)SizeBox.SelectedItem,Paper.SelectedIndex==1,
                    Math.Max(0,Position.SelectedIndex),(int)Copies.SelectedItem);
            }
            internal void Move(int delta)
            {
                if (index+delta<0 || index+delta>=cards.Length) return;
                index+=delta;
                previous.IsEnabled=index>0;
                next.IsEnabled=index<cards.Length-1;
                count.Text=cards.Length==1 ? "Предпросмотр ярлыка" : "Ярлык "+(index+1)+" из "+cards.Length;
                updating=true;
                Note.Text=cards[index].Note;
                updating=false;
                Refresh();
            }
            void Layout()
            {
                var size=(LabelSize)SizeBox.SelectedItem;
                bool roll=Paper.SelectedIndex==1;
                updating=true;
                Position.ItemsSource=Enumerable.Range(1,size.Capacity);
                Position.SelectedIndex=0;
                Position.IsEnabled=!roll;
                startLabel.Opacity=roll ? 0.5 : 1;
                plan.Visibility=roll?Visibility.Collapsed:Visibility.Visible;
                plan.Columns=size.Columns;
                plan.Rows=size.Capacity/size.Columns;
                plan.Height=178;
                updating=false;
                Refresh();
            }
            void Refresh()
            {
                if(updating) return;
                Preview();
                var sheet=Sheet();
                plan.Children.Clear();
                if (sheet.Roll)
                {
                    hint.Text="В свойствах принтера выберите бумагу "+sheet.Size+" и масштаб 100 %. На каждой странице будет один ярлык без рамки.";
                    return;
                }
                for(int i=0;i<sheet.PerPage;i++)
                {
                    int position=i,relative=i-sheet.Offset;
                    bool used=relative>=0 && relative<sheet.Count;
                    bool current=used && relative/sheet.Copies==index;
                    var cell=new Button {Content=(i+1).ToString(),MinHeight=0,Padding=new Thickness(0),
                        Margin=new Thickness(1),FontSize=11,ToolTip="Начать с ячейки "+(i+1),
                        Background=current ? Accent(Level.Unknown) : used ? Chart.Color("CDDCFF") : Brushes.White,
                        Foreground=current ? Brushes.White : Chart.Color("425877")};
                    cell.Click+=(sender,e)=>Position.SelectedIndex=position;
                    plan.Children.Add(cell);
                }
                hint.Text="Выберите первую свободную ячейку на листе. Печатайте в масштабе 100 % и вырезайте по рамке.";
            }
            void Preview()
            {
                var sheet=Sheet();
                using (var bitmap=cards[index].Image(sheet.Size,!sheet.Roll))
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
                    image.Source=source;
                }
                status.Foreground=Chart.Color("526887");
                status.Text="Ярлыков "+sheet.Count+"   ·   Страниц "+sheet.Pages;
                if(cards.Length>1) status.Text+="   ·   Текущий на стр. "+(1+(index*sheet.Copies+sheet.Offset)/sheet.PerPage);
            }
            void Save()
            {
                var dialog=new Microsoft.Win32.SaveFileDialog {FileName="UPSCheck-Labels-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"),
                    DefaultExt=".pdf",Filter="Ярлыки PDF|*.pdf"};
                if(dialog.ShowDialog(owner)!=true) return;
                try
                {
                    using(var buffer=new MemoryStream())
                    {
                        Sheet().Pdf(buffer);
                        File.WriteAllBytes(dialog.FileName,buffer.ToArray());
                    }
                    status.Foreground=Accent(Level.Calm);
                    status.Text="PDF сохранён";
                }
                catch(Exception e) {MessageBox.Show(owner,e.Message,"Ошибка сохранения PDF");}
            }
            void Print()
            {
                try
                {
                    if(Sheet().Print(owner))
                    {
                        status.Foreground=Accent(Level.Calm);
                        status.Text="Задание передано на печать";
                    }
                }
                catch(Exception e) {MessageBox.Show(owner,e.Message,"Проверьте параметры печати");}
            }
        }
    }
}
