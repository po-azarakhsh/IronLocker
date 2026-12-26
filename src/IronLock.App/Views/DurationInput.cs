using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using static IronLock.App.Ui;

namespace IronLock.App;

// Shared by the dashboard, confirmation dialog and extension controls.
internal sealed class DurationInput : TextBox
{
    public int Seconds => LockDuration.TryParse(Text, out var seconds) ? seconds : 0;

    public DurationInput(string value, string name)
    {
        SetResourceReference(StyleProperty, typeof(TextBox));
        AutomationProperties.SetName(this, name);
        ToolTip = LockDuration.InputHint;
        Text = value;
        TextAlignment = TextAlignment.Center;
        FontSize = 16;
        FontWeight = FontWeights.SemiBold;
        FlowDirection = FlowDirection.LeftToRight;
        PreviewMouseLeftButtonDown += (_,e) =>
        {
            if (IsKeyboardFocusWithin) return;
            Focus();
            e.Handled = true;
        };
        GotKeyboardFocus += (_,_) => SelectAll();
    }

    public void SubmitOnEnter(Button button)
    {
        KeyDown += (_,e) =>
        {
            if (e.Key != Key.Enter || !button.IsEnabled) return;
            e.Handled = true;
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
    }

    public void ValidateAndPreview(Button submit, TextBlock hint, string label, Action<int>? preview = null)
    {
        void Update()
        {
            int seconds = Seconds;
            bool valid = seconds > 0;
            submit.IsEnabled = valid;
            hint.Text = valid ? label : Text.Length == 0 ? "Enter a duration" : "Try 37, 1:15, 10h or 7d";
            hint.Foreground = Brush(valid ? "Dim" : "Amber");
            preview?.Invoke(seconds);
        }
        TextChanged += (_,_) => Update();
        Update();
        SubmitOnEnter(submit);
    }
}
