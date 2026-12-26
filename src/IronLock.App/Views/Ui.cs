using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Windows.Controls.Primitives;

namespace IronLock.App;

internal static class Ui
{
    public static Brush Brush(string key) => key.StartsWith("#") ?
        (Brush)new BrushConverter().ConvertFromString(key)! : (Brush)Application.Current.FindResource(key);

    public static T Space<T>(this T item,double l=0,double t=0,double r=0,double b=0) where T: FrameworkElement
    { item.Margin = new(l,t,r,b); return item; }

    public static TextBlock Text(string s, double size=13, string color="Ink", bool bold=false) =>
        new() { Text=s,FontSize=size,Foreground=Brush(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal };

    public static TextBlock Glyph(string glyph, double size=14, string color="Dim")
    {
        var t = Text(glyph,size,color);
        t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        t.TextWrapping = TextWrapping.NoWrap;
        return t;
    }

    public static TextBlock Label(string title) => Text(title,12,"Dim",true).Space(b:5);
    public static TextBlock H(string title) => Text(title,15.5,"Ink",true);
    public static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Row(params UIElement[] children)
    { var panel = Stack(children); panel.Orientation = Orientation.Horizontal; return panel; }

    public static WrapPanel Wrap(params UIElement[] children)
    {
        WrapPanel wrap = new();
        foreach (var child in children) wrap.Children.Add(child);
        return wrap;
    }

    public static DockPanel Pair(UIElement main,UIElement right)
    {
        DockPanel dock = new();
        DockPanel.SetDock(right,Dock.Right);
        dock.Children.Add(right);
        dock.Children.Add(main);
        return dock;
    }

    public static Grid Columns(double gap,params UIElement[] children)
    {
        var grid = new Grid();
        for (int i=0;i<children.Length;i++)
        {
            if (i>0) grid.ColumnDefinitions.Add(new(){Width=new(gap)});
            grid.ColumnDefinitions.Add(new());
            Grid.SetColumn(children[i],i*2);
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    public static Border Surface(UIElement child, double padding=15, string bg="Card", double radius=14) =>
        new() { Child=child, Background=Brush(bg), BorderBrush=Brush("Rim"),BorderThickness=new(1),
            Padding=new(padding), CornerRadius=new(radius) };
    public static Border Line() => new() { Height=1, Background=Brush("Line") };
    public static Border Tag(string text,string color="Accent") =>
        new() { Child=Text(text,11,color,true), CornerRadius=new(7),Padding=new(8,3,8,3),
            Background=Brush(color=="Accent"?"Selected":"Hover"), VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Left };

    public static Button Btn(string label,Action? action=null,bool primary=false,string? icon=null)
    {
        var button = new Button { Content=icon==null ? label : Row(Glyph(icon,13,primary?"OnPrimary":"Ink").Space(r:7),
            Text(label,12.5,primary?"OnPrimary":"Ink",true)), VerticalAlignment=VerticalAlignment.Center };
        if (primary) { button.Background=Brush("Primary"); button.Foreground=Brush("OnPrimary"); }
        if (action!=null) button.Click += (_,_) => action();
        return button;
    }

    public static Button Link(string label, Action action)
    {
        var b = Btn(label,action);
        b.Padding=new(5,3,5,3);
        b.Foreground = Brush("Accent");
        b.Background = b.BorderBrush = Brushes.Transparent;
        return b;
    }
    public static CheckBox Toggle(string title,bool value) =>
        new() { Content=title, IsChecked=value, VerticalAlignment=VerticalAlignment.Center };
    public static ComboBox Choice(IEnumerable<string> values,int selected=0)
    {
        var b = new ComboBox { ItemsSource=values.ToArray() };
        b.SelectedIndex=selected;
        return b;
    }
    public static TextBox Field(string value="",int max=128) => new() { Text=value, MaxLength=max };
    public static Grid Hint(TextBox field,string hint)
    {
        var box=new Grid();
        box.Children.Add(field);
        var placeholder=Text(hint,12,"Muted").Space(l:10);
        placeholder.IsHitTestVisible=false;
        placeholder.VerticalAlignment=VerticalAlignment.Center;
        box.Children.Add(placeholder);
        void Sync()=>placeholder.Visibility=field.Text.Length==0?Visibility.Visible:Visibility.Hidden;
        field.TextChanged+=(_,_)=>Sync();
        Sync();
        return box;
    }
    public static string Clock(int total) => $"{total/3600:D2}:{total%3600/60:D2}:{total%60:D2}";
    public static string Countdown(int total) =>
        total > 86400 ? $"{total / 86400}d {Clock(total % 86400)}" : Clock(total);
    public static string ShortTime(int s) => s>=3600 ? $"{s/3600}h {s/60%60}m" : $"{s/60}m";
    public static T Center<T>(T element) where T:FrameworkElement { element.HorizontalAlignment=HorizontalAlignment.Center; return element; }

    public static Border Logo(string preset)
    {
        var mark = new Canvas { Width=24, Height=24 };
        void Add(string data, Brush fill, Brush? stroke=null, double thickness=0)
        {
            mark.Children.Add(new System.Windows.Shapes.Path {
                Data=Geometry.Parse(data), Fill=fill, Stroke=stroke, StrokeThickness=thickness,
                StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round
            });
        }
        Brush background;
        double radius;
        switch (preset)
        {
            case "Telegram":
                background=Brush("#2AABEE"); radius=18;
                Add("M3.2,11.4 L20.6,4.2 17.4,20.2 12.2,16.4 9.4,19.1 9.6,14.8 17.6,7.6 8.1,13.3 Z", Brushes.White);
                break;
            case "X / Twitter":
                background=Brush("#222633"); radius=11;
                Add("M6.1,5.1 L17.9,18.9 M17.9,5.1 L6.1,18.9", Brushes.Transparent, Brushes.White, 2.7);
                break;
            case "YouTube Shorts":
                background=Brush("#F3364C"); radius=11;
                mark.Children.Add(new System.Windows.Shapes.Rectangle {
                    Width=18, Height=13, RadiusX=3.2, RadiusY=3.2, Fill=Brushes.White
                });
                Canvas.SetLeft(mark.Children[^1], 3);
                Canvas.SetTop(mark.Children[^1], 5.5);
                Add("M10,8.4 L16.2,12 10,15.6 Z", Brush("#F3364C"));
                break;
            case "WhatsApp":
                background=Brush("#1EBD7B"); radius=18;
                Add("M12,3.1 C7.2,3.1 3.3,6.7 3.3,11.2 C3.3,13 3.9,14.6 4.9,16 L3.8,20.4 L8.3,19.1 C9.4,19.6 10.7,19.9 12,19.9 C16.8,19.9 20.7,16.3 20.7,11.5 C20.7,6.7 16.8,3.1 12,3.1 Z", Brushes.White);
                Add("M15.7,13.5 C15.5,13.4 14.3,12.8 14.1,12.7 C13.9,12.6 13.7,12.6 13.5,12.9 C13.3,13.2 12.8,13.7 12.7,13.9 C12.5,14.1 12.4,14.1 12.1,14 C11.8,13.8 11,13.6 10.1,12.8 C9.4,12.1 8.9,11.3 8.8,11.1 C8.6,10.8 8.8,10.7 8.9,10.6 C9,10.5 9.2,10.3 9.3,10.1 C9.4,10 9.5,9.8 9.5,9.7 C9.6,9.5 9.5,9.4 9.5,9.3 C9.4,9.2 8.9,8 8.7,7.5 C8.5,7 8.3,7.1 8.2,7.1 L7.7,7.1 C7.5,7.1 7.3,7.2 7.1,7.4 C6.9,7.7 6.3,8.3 6.3,9.5 C6.3,10.7 7.1,11.8 7.3,12 C7.4,12.2 8.9,14.6 11.3,15.6 C13.3,16.5 13.7,16.4 14.2,16.3 C14.7,16.2 15.6,15.7 15.8,15.2 C16,14.6 16,14.2 15.9,14.1 C15.8,14 15.7,13.9 15.7,13.5 Z", Brush("#1EBD7B"));
                break;
            case "Instagram":
                background=new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#F58529")!,
                    (Color)ColorConverter.ConvertFromString("#DD2A7B")!, 55);
                radius=11;
                mark.Children.Add(new System.Windows.Shapes.Rectangle {
                    Width=16, Height=16, RadiusX=4.5, RadiusY=4.5, Stroke=Brushes.White, StrokeThickness=1.8, Fill=Brushes.Transparent
                });
                Canvas.SetLeft(mark.Children[^1], 4);
                Canvas.SetTop(mark.Children[^1], 4);
                mark.Children.Add(new System.Windows.Shapes.Ellipse {
                    Width=7.2, Height=7.2, Stroke=Brushes.White, StrokeThickness=1.8, Fill=Brushes.Transparent
                });
                Canvas.SetLeft(mark.Children[^1], 8.4);
                Canvas.SetTop(mark.Children[^1], 8.4);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=2.2, Height=2.2, Fill=Brushes.White });
                Canvas.SetLeft(mark.Children[^1], 15.4);
                Canvas.SetTop(mark.Children[^1], 6.4);
                break;
            case "Facebook":
                background=Brush("#1877F2"); radius=18;
                Add("M13.4,20.2 L13.4,12.6 16.1,12.6 16.5,9.4 13.4,9.4 13.4,7.7 C13.4,6.8 13.7,6.2 15.1,6.2 L16.6,6.2 16.6,3.4 C16.3,3.4 15.2,3.3 14,3.3 C11.4,3.3 9.6,4.9 9.6,7.6 L9.6,9.4 7,9.4 7,12.6 9.6,12.6 9.6,20.2 Z", Brushes.White);
                break;
            case "TikTok":
                background=Brush("#171A24"); radius=11;
                Add("M14.2,4.2 C14.6,6.6 16.2,8.1 18.4,8.4 L18.4,11.2 C16.8,11.1 15.4,10.5 14.3,9.6 L14.3,15.4 C14.3,18.3 12,20.4 9.2,20.4 C6.5,20.4 4.4,18.4 4.4,15.7 C4.4,13 6.6,11 9.3,11 C9.6,11 9.9,11 10.2,11.1 L10.2,14 C9.9,13.9 9.6,13.8 9.3,13.8 C8.2,13.8 7.3,14.6 7.3,15.7 C7.3,16.8 8.2,17.6 9.3,17.6 C10.5,17.6 11.4,16.7 11.4,15.4 L11.4,4.2 Z", Brushes.White);
                break;
            case "Reddit":
                background=Brush("#FF4500"); radius=18;
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=12.5, Height=10.2, Fill=Brushes.White });
                Canvas.SetLeft(mark.Children[^1], 5.8);
                Canvas.SetTop(mark.Children[^1], 8.2);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=3.2, Height=3.2, Fill=Brushes.White });
                Canvas.SetLeft(mark.Children[^1], 3.4);
                Canvas.SetTop(mark.Children[^1], 10.4);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=3.2, Height=3.2, Fill=Brushes.White });
                Canvas.SetLeft(mark.Children[^1], 17.4);
                Canvas.SetTop(mark.Children[^1], 10.4);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=2.1, Height=2.1, Fill=Brush("#FF4500") });
                Canvas.SetLeft(mark.Children[^1], 8.4);
                Canvas.SetTop(mark.Children[^1], 11.6);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=2.1, Height=2.1, Fill=Brush("#FF4500") });
                Canvas.SetLeft(mark.Children[^1], 13.5);
                Canvas.SetTop(mark.Children[^1], 11.6);
                Add("M12,4.2 L12,7.4", Brushes.Transparent, Brushes.White, 1.6);
                mark.Children.Add(new System.Windows.Shapes.Ellipse { Width=2.4, Height=2.4, Fill=Brushes.White });
                Canvas.SetLeft(mark.Children[^1], 10.8);
                Canvas.SetTop(mark.Children[^1], 3.2);
                break;
            case "Snapchat":
                background=Brush("#F7C900"); radius=11;
                Add("M12,3.6 C8.2,3.6 5.4,6.5 5.4,10.2 L5.4,13.4 C5.4,14.3 4.6,15 3.8,15.4 C4.8,16.4 6.2,16.8 7.2,16.6 C8.2,18.6 9.9,19.8 12,19.8 C14.1,19.8 15.8,18.6 16.8,16.6 C17.8,16.8 19.2,16.4 20.2,15.4 C19.4,15 18.6,14.3 18.6,13.4 L18.6,10.2 C18.6,6.5 15.8,3.6 12,3.6 Z", Brushes.White);
                break;
            case "LinkedIn":
                background=Brush("#0A66C2"); radius=9;
                Add("M5.2,9.2 L8.2,9.2 8.2,19.2 5.2,19.2 Z M6.7,4.4 A1.8,1.8 0 1 1 6.7,8 A1.8,1.8 0 1 1 6.7,4.4 M10.2,9.2 L13.1,9.2 13.1,10.6 C13.7,9.6 14.8,9 16.2,9 C18.6,9 19.6,10.5 19.6,13.2 L19.6,19.2 16.6,19.2 16.6,13.8 C16.6,12.5 16.2,11.6 15,11.6 C13.8,11.6 13.2,12.5 13.2,13.8 L13.2,19.2 10.2,19.2 Z", Brushes.White);
                break;
            default:
                background=Brush("#FF9900"); radius=11;
                Add("M7.2,9.2 L8.1,6.4 C8.4,5.5 9.2,5 10.1,5 L13.9,5 C14.8,5 15.6,5.5 15.9,6.4 L16.8,9.2 L18.6,9.2 C19.4,9.2 20,9.9 19.8,10.7 L18.3,18.1 C18.1,18.9 17.4,19.4 16.6,19.4 L7.4,19.4 C6.6,19.4 5.9,18.9 5.7,18.1 L4.2,10.7 C4,9.9 4.6,9.2 5.4,9.2 Z", Brushes.White);
                Add("M9.2,9.2 L9.8,6.8 L14.2,6.8 L14.8,9.2", Brushes.Transparent, Brush("#FF9900"), 1.5);
                break;
        }
        return new() {
            Child=new Viewbox { Child=mark, Width=17, Height=17 },
            Background=background, Width=28, Height=28, CornerRadius=new(Math.Min(radius, 14)),
            VerticalAlignment=VerticalAlignment.Center
        };
    }
}

internal sealed class TimerRing : FrameworkElement
{
    private readonly TextBlock time;
    private readonly Border container;
    private double progress = 1;
    private readonly bool locked;
    private readonly Color start,end;
    public TimerRing(LockSession? s, int seconds)
    {
        Width=Height=166;
        locked = s!=null;
        var primary = Ui.Brush("Primary") as LinearGradientBrush;
        var accent = (Ui.Brush("Accent") as SolidColorBrush)?.Color ?? Color.FromRgb(119,88,255);
        var defaultStart = primary?.GradientStops.FirstOrDefault()?.Color ?? accent;
        var defaultEnd = primary?.GradientStops.LastOrDefault()?.Color ?? accent;
        start = s?.Tier switch { Tier.Heavy=>Color.FromRgb(240,128,38), Tier.Frozen=>Colors.Crimson, _=>defaultStart };
        end = s?.Tier switch { Tier.Heavy=>Color.FromRgb(255,205,101), Tier.Frozen=>Colors.Coral, _=>defaultEnd };
        time = Ui.Text("",25,"Ink",true);
        time.TextWrapping = TextWrapping.NoWrap;
        time.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        var symbol = Ui.Center(Ui.Glyph(locked?"\uE72E":"\uE785",16,locked?"Amber":"Accent")).Space(b:4);
        var status = Ui.Center(Ui.Text(s == null ? "Ready to focus" : s.Tier + " lock",11,"Dim",true)).Space(t:2);
        container = new Border { Child=Ui.Stack(symbol,time,status), VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
        AddVisualChild(container);
        AddLogicalChild(container);
        Update(seconds,s?.Duration??seconds);
    }
    protected override int VisualChildrenCount=>1;
    protected override Visual GetVisualChild(int index)=>container;
    protected override Size MeasureOverride(Size availableSize) { container.Measure(availableSize);return new(166,166); }
    protected override Size ArrangeOverride(Size finalSize) { container.Arrange(new Rect(finalSize));return finalSize; }
    public void Update(int seconds,int duration)
    {
        time.Text=seconds==0 ? "--:--:--" : Ui.Countdown(seconds);
        time.FontSize=Math.Min(25,200d/time.Text.Length);
        progress=Math.Clamp((double)seconds/Math.Max(1,duration),0,1);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(83,83);
        Point At(double degrees,double radius)
        {
            double theta=(degrees-90)*Math.PI/180;
            return center + new Vector(Math.Cos(theta)*radius, Math.Sin(theta)*radius);
        }
        var halo = new RadialGradientBrush(Color.FromArgb(4,start.R,start.G,start.B),Colors.Transparent);
        halo.GradientStops.Add(new(Color.FromArgb(42,start.R,start.G,start.B),.84));
        dc.DrawEllipse(halo,null,center,83,83);
        dc.DrawEllipse(null,new Pen(Ui.Brush("Line"),6),center,71,71);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double angle=359.99*progress;
            c.BeginFigure(At(0,71),false,false);
            c.ArcTo(At(angle,71),new Size(71,71),0,angle>180,SweepDirection.Clockwise,true,false);
        }
        dc.DrawGeometry(null,new Pen(new LinearGradientBrush(start,end,20),6)
            {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},g);
        for(int i=0;i<60;i++)
            dc.DrawLine(new Pen(Ui.Brush(i%5==0?"Muted":"Line"),1.0),At(6*i,62),At(6*i,i%5==0?57:60));
        dc.DrawEllipse(Brushes.White,new Pen(new SolidColorBrush(end),2.5),At(359.99*progress,71),3.5,3.5);
    }
}
