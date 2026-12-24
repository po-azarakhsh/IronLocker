using System.Globalization;
using System.Windows.Media;

namespace IronLock.App;

// Each point sits at the center of the matching day's bar group. A missing
// denominator leaves a gap so that an unlocked day never looks like a 0% day.
internal sealed class ProductivityLine : FrameworkElement
{
    private TimerDay[] days=[];
    private readonly Brush ink=Ui.Brush("Amber");
    private readonly Brush rim=Ui.Brush("Base");
    public double Ceiling { get; private set; }=100;
    public static string Summary(TimerPeriod period) => period.LockMs==null ? "Lock service offline" :
        "Only days when Focus and a lock ran together count toward this rate.\n"+
        (period.MatchedDays==0?"No confirmed overlap in this period.":
            $"{period.MatchedDays} of {period.Days.Length} days   ·   Focus {TimerView.Time(period.MatchedFocusMs)} ÷ Lock {TimerView.Time(period.MatchedLockMs)}");

    public ProductivityLine() => IsHitTestVisible=false;

    public static string Percent(double? value) =>
        value.HasValue ? value.Value.ToString("0.#",CultureInfo.InvariantCulture)+"%" : "—";

    public static string LockTime(long? ms) => ms.HasValue ? TimerView.Time(ms.Value) : "—";

    public static string Details(TimerDay day) =>
        day.Date.ToString("ddd, MMM d, yyyy",CultureInfo.InvariantCulture)+
        $"\nFocus   {TimerView.Time(day.Time.FocusMs)}\nBreak   {TimerView.Time(day.Time.BreakMs)}"+
        $"\nLock time   {LockTime(day.LockMs)}\nProductivity rate   {Percent(day.ProductivityRate)}"+
        (day.LockMs==null?"  (service offline)":day.LockMs==0?"  (no lock time)":
            day.Time.FocusMs==0?"  (no Focus time)":!day.HasOverlap?"  (no confirmed overlap)":"\nDaily Focus ÷ daily lock time");

    public void Update(TimerPeriod period)
    {
        days=period.Days;
        var maximum=days.Max(d=>d.ProductivityRate)??0;
        Ceiling=Math.Max(100,Math.Ceiling(maximum/50)*50);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if(days.Length==0)return;
        var stroke=new Pen(ink,2);
        var outline=new Pen(rim,4);
        var dotOutline=new Pen(rim,1.5);
        double radius=days.Length>7?3:4;
        Point? previous=null;
        for(int i=0;i<days.Length;i++)
        {
            if(days[i].ProductivityRate is not double rate) { previous=null; continue; }
            var point=new Point(ActualWidth*(i+.5)/days.Length,ActualHeight*(1-rate/Ceiling));
            if(previous is {} start)
            {
                dc.DrawLine(outline,start,point);
                dc.DrawLine(stroke,start,point);
                dc.DrawEllipse(ink,dotOutline,start,radius,radius);
            }
            dc.DrawEllipse(ink,dotOutline,point,radius,radius);
            previous=point;
        }
    }
}
