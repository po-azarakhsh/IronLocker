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

    public static TextBlock Text(string s, double size=14, string color="Ink", bool bold=false) =>
        new() { Text=s,FontSize=size,Foreground=Brush(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal };

    public static TextBlock Glyph(string glyph, double size=16, string color="Dim")
    {
        var t = Text(glyph,size,color);
        t.FontFamily = new("Segoe Fluent Icons, Segoe MDL2 Assets");
        t.TextWrapping = TextWrapping.NoWrap;
        return t;
    }

    public static TextBlock Label(string title) => Text(title,13,"Dim",true).Space(b:7);
    public static TextBlock H(string title) => Text(title,18,"Ink",true);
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

    public static Border Surface(UIElement child, double padding=22, string bg="Card", double radius=18) =>
        new() { Child=child, Background=Brush(bg), BorderBrush=Brush("Rim"),BorderThickness=new(1),
            Padding=new(padding), CornerRadius=new(radius) };
    public static Border Line() => new() { Height=1, Background=Brush("Line") };
    public static Border Tag(string text,string color="Accent") =>
        new() { Child=Text(text,12,color,true), CornerRadius=new(9),Padding=new(10,5,10,5),
            Background=Brush(color=="Accent"?"Selected":"Hover"), VerticalAlignment=VerticalAlignment.Center,
            HorizontalAlignment=HorizontalAlignment.Left };

    public static Button Btn(string label,Action? action=null,bool primary=false,string? icon=null)
    {
        var button = new Button { Content=icon==null ? label : Row(Glyph(icon,15,primary?"#FFFFFF":"Ink").Space(r:9),
            Text(label,14,primary?"#FFFFFF":"Ink",true)), VerticalAlignment=VerticalAlignment.Center };
        if (primary) { button.Background=Brush("Primary"); button.Foreground=Brushes.White; }
        if (action!=null) button.Click += (_,_) => action();
        return button;
    }

    public static Button Link(string label, Action action)
    {
        var b = Btn(label,action);
        b.Padding=new(6,4,6,4);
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
    public static string Clock(int total) => $"{total/3600:D2}:{total%3600/60:D2}:{total%60:D2}";
    public static string ShortTime(int s) => s>=3600 ? $"{s/3600}h {s/60%60}m" : $"{s/60}m";
    public static T Center<T>(T element) where T:FrameworkElement { element.HorizontalAlignment=HorizontalAlignment.Center; return element; }

    public static Border Logo(string preset)
    {
        bool filled = preset is "Telegram" or "YouTube Shorts";
        bool round = preset is "Telegram" or "WhatsApp";
        var (color,geom) = preset switch
        {
            "Telegram" => ("#299EDA","M2,12 L22,4 18,21 11,16 8,19 8,15 18,8 7,14 Z"),
            "X / Twitter" => ("#222633","M3,3 L8,3 21,21 16,21 Z M3,21 L10,13 M14,10 L21,3"),
            "YouTube Shorts" => ("#F3364C","M6,3 L20,12 6,21 Z"),
            "WhatsApp" => ("#1EBD7B","M4,20 L5,16 A9,9 0 1 1 8,20 Z M8,7 Q6,12 11,15 Q16,18 17,14 L14,13 13,14 Q10,13 10,10 L11,9 Z"),
            _ => ("#CF438D","M7,3 L17,3 Q21,3 21,7 L21,17 Q21,21 17,21 L7,21 Q3,21 3,17 L3,7 Q3,3 7,3 Z M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12 M17,7 L18,7")
        };
        var logo = new System.Windows.Shapes.Path { Data=Geometry.Parse(geom),
            Stroke=Brushes.White,Fill=filled? Brushes.White:null,StrokeThickness=filled ? .7:1.65,
            StrokeLineJoin=PenLineJoin.Round,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Width=24,Height=24 };
        return new() { Child=logo,Background=preset=="Instagram" ? new LinearGradientBrush(Colors.MediumPurple,Colors.OrangeRed,55) : Brush(color),
            Width=36,Height=36,CornerRadius=new(round?18:11),VerticalAlignment=VerticalAlignment.Center };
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
        Width=Height=248;
        locked = s!=null;
        start = s?.Tier switch { Tier.Heavy=>Color.FromRgb(240,128,38), Tier.Frozen=>Colors.Crimson, _=>Color.FromRgb(119,88,255) };
        end = s?.Tier switch { Tier.Heavy=>Color.FromRgb(255,205,101), Tier.Frozen=>Colors.Coral, _=>Color.FromRgb(50,204,251) };
        time = Ui.Text("",36,"Ink",true);
        time.TextWrapping = TextWrapping.NoWrap;
        time.FontFamily = new FontFamily("Cascadia Mono, Consolas");
        var symbol = Ui.Center(Ui.Glyph(locked?"\uE72E":"\uE785",22,locked?"Amber":"Accent")).Space(b:10);
        var status = Ui.Center(Ui.Text(s == null ? "Ready to focus" : s.Tier + " lock",13,"Dim",true)).Space(t:5);
        container = new Border { Child=Ui.Stack(symbol,time,status), VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
        AddVisualChild(container);
        AddLogicalChild(container);
        Update(seconds,s?.Duration??seconds);
    }
    protected override int VisualChildrenCount=>1;
    protected override Visual GetVisualChild(int index)=>container;
    protected override Size MeasureOverride(Size availableSize) { container.Measure(availableSize);return new(248,248); }
    protected override Size ArrangeOverride(Size finalSize) { container.Arrange(new Rect(finalSize));return finalSize; }
    public void Update(int seconds,int duration)
    {
        time.Text=seconds==0 ? "--:--:--" : Ui.Clock(seconds);
        time.FontSize=Math.Min(36,288d/time.Text.Length);
        progress=Math.Clamp((double)seconds/Math.Max(1,duration),0,1);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(124,124);
        Point At(double degrees,double radius)
        {
            double theta=(degrees-90)*Math.PI/180;
            return center + new Vector(Math.Cos(theta)*radius, Math.Sin(theta)*radius);
        }
        var halo = new RadialGradientBrush(Color.FromArgb(4,start.R,start.G,start.B),Colors.Transparent);
        halo.GradientStops.Add(new(Color.FromArgb(42,start.R,start.G,start.B),.84));
        dc.DrawEllipse(halo,null,center,124,124);
        dc.DrawEllipse(null,new Pen(Ui.Brush("Line"),8),center,107,107);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            double angle=359.99*progress;
            c.BeginFigure(At(0,107),false,false);
            c.ArcTo(At(angle,107),new Size(107,107),0,angle>180,SweepDirection.Clockwise,true,false);
        }
        dc.DrawGeometry(null,new Pen(new LinearGradientBrush(start,end,20),8)
            {StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},g);
        for(int i=0;i<60;i++)
            dc.DrawLine(new Pen(Ui.Brush(i%5==0?"Muted":"Line"),1.2),At(6*i,94),At(6*i,i%5==0?87:91));
        dc.DrawEllipse(Brushes.White,new Pen(new SolidColorBrush(end),3),At(359.99*progress,107),5,5);
    }
}
