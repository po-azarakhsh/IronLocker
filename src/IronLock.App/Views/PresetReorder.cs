using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using static IronLock.App.Ui;

namespace IronLock.App;

internal static class PresetReorder
{
    public static bool Dragging { get; private set; }

    public static void Attach(StackPanel list, IReadOnlyList<Border> items, IReadOnlyList<CheckBox> toggles, Action<string[]> save)
    {
        var rows = items.ToList();
        foreach (var row in rows)
        {
            row.RenderTransform = new TranslateTransform();
            row.Cursor = Cursors.SizeAll;
            row.CornerRadius = new(8);
        }
        list.Background = Brushes.Transparent;
        list.ClipToBounds = false;

        int from = -1, slot = -1;
        Point start = default;
        double[] tops = [], heights = [];
        bool tracking = false, moving = false, settling = false;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        TranslateTransform Shift(Border row) => (TranslateTransform)row.RenderTransform;

        void Slide(Border row, double y, int ms)
        {
            var shift = Shift(row);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            if (ms <= 0) { shift.Y = y; return; }
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease
            });
        }

        void PaintIdle()
        {
            foreach (var row in rows)
            {
                row.Opacity = 1;
                row.Background = Brushes.Transparent;
                row.Effect = null;
                Panel.SetZIndex(row, 0);
                Slide(row, 0, 0);
            }
        }

        int SlotAt(double y)
        {
            for (int i = 0; i < tops.Length; i++)
                if (y < tops[i] + heights[i] / 2) return i;
            return tops.Length;
        }

        int Dest(int gap) => Math.Clamp(gap > from ? gap - 1 : gap, 0, rows.Count - 1);

        int NewIndex(int i, int dest)
        {
            if (i == from) return dest;
            if (from < dest && i > from && i <= dest) return i - 1;
            if (dest < from && i >= dest && i < from) return i + 1;
            return i;
        }

        void OpenGap(int gap)
        {
            int dest = Dest(gap);
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == from) continue;
                Slide(rows[i], tops[NewIndex(i, dest)] - tops[i], 160);
            }
        }

        void Follow(Point now)
        {
            double y = now.Y - start.Y;
            double min = tops[0] - tops[from];
            double max = tops[^1] + heights[^1] - heights[from] - tops[from];
            Slide(rows[from], Math.Clamp(y, min, max), 0);
        }

        bool OnToggle(DependencyObject? source)
        {
            while (source != null)
            {
                if (toggles.Any(toggle => toggle == source)) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        int Hit(Point point)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                double top = rows[i].TranslatePoint(new Point(0, 0), list).Y;
                if (point.Y >= top && point.Y < top + rows[i].ActualHeight) return i;
            }
            return -1;
        }

        void BeginMove()
        {
            moving = true;
            Dragging = true;
            tops = rows.Select(row => row.TranslatePoint(new Point(0, 0), list).Y).ToArray();
            heights = rows.Select(row => row.ActualHeight).ToArray();
            slot = from;
            var row = rows[from];
            row.Background = Brush("Selected");
            row.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.4, Color = Colors.Black };
            Panel.SetZIndex(row, 10);
        }

        void Finish()
        {
            if (settling || (!tracking && !moving)) return;
            bool wasMoving = moving;
            tracking = false;
            settling = true;
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
            if (!wasMoving)
            {
                settling = false;
                from = -1;
                return;
            }
            int dest = Dest(slot < 0 ? from : slot);
            var visual = rows.Select(row => (row, y: row.TranslatePoint(new Point(0, 0), list).Y)).ToArray();
            var moved = rows[from];
            rows.RemoveAt(from);
            rows.Insert(dest, moved);
            list.Children.Clear();
            foreach (var row in rows) list.Children.Add(row);
            list.UpdateLayout();
            foreach (var (row, y) in visual)
                Slide(row, y - row.TranslatePoint(new Point(0, 0), list).Y, 0);
            foreach (var row in rows) Slide(row, 0, 180);
            save(rows.Select(row => (string)row.Tag!).ToArray());
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(190) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                PaintIdle();
                moving = false;
                settling = false;
                Dragging = false;
                from = -1;
            };
            timer.Start();
        }

        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (settling || OnToggle(e.OriginalSource as DependencyObject)) return;
            var point = e.GetPosition(list);
            from = Hit(point);
            if (from < 0) return;
            start = point;
            tracking = true;
            moving = false;
            list.CaptureMouse();
            e.Handled = true;
        };
        list.PreviewMouseMove += (_, e) =>
        {
            if (!tracking || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(list);
            if (!moving && Math.Abs(now.X - start.X) < 4 && Math.Abs(now.Y - start.Y) < 4) return;
            if (!moving) BeginMove();
            Follow(now);
            int next = SlotAt(now.Y);
            if (next != slot) { slot = next; OpenGap(slot); }
        };
        list.PreviewMouseLeftButtonUp += (_, _) => Finish();
        list.LostMouseCapture += (_, _) => Finish();

        foreach (var row in rows)
        {
            row.MouseEnter += (_, _) => { if (!moving && !settling) row.Background = Brush("Hover"); };
            row.MouseLeave += (_, _) => { if (!moving && !settling) row.Background = Brushes.Transparent; };
        }
    }
}
