using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using static RbiDictate.App.Native.NativeMethods;

namespace RbiDictate.App.UI;

public enum OverlayState
{
    Hidden,
    Listening,
    HandsFree,
    Working,
    Message,
}

/// <summary>
/// Small "pill" at the bottom of the screen showing mic level and status.
/// It never takes focus and lets clicks pass through, so typing stays in the user's app.
/// </summary>
public partial class OverlayWindow : Window
{
    private const int BarCount = 9;
    private static readonly Brush Red = Frozen(Color.FromRgb(0xE5, 0x48, 0x4D));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xF5, 0xA5, 0x24));
    private static readonly Brush Grey = Frozen(Color.FromRgb(0x9A, 0xA0, 0xA6));
    private static readonly Brush BarBrush = Frozen(Color.FromRgb(0xF2, 0xF2, 0xF2));

    private readonly Rectangle[] _bars = new Rectangle[BarCount];
    private readonly float[] _levels = new float[BarCount];
    private readonly System.Windows.Threading.DispatcherTimer _hideTimer = new();

    public OverlayWindow()
    {
        InitializeComponent();
        for (var i = 0; i < BarCount; i++)
        {
            _bars[i] = new Rectangle { Width = 3, Height = 3, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(1.5, 0, 1.5, 0), Fill = BarBrush, VerticalAlignment = VerticalAlignment.Center };
            Bars.Items.Add(_bars[i]);
        }
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); SetState(OverlayState.Hidden); };
        SourceInitialized += (_, _) => MakeClickThrough();
        SizeChanged += (_, _) => PlaceAtBottomCenter();
    }

    public void SetState(OverlayState state, string? text = null)
    {
        _hideTimer.Stop();
        switch (state)
        {
            case OverlayState.Hidden:
                Hide();
                return;
            case OverlayState.Listening:
                Dot.Fill = Red;
                Label.Text = text ?? "Listening";
                Bars.Visibility = Visibility.Visible;
                Array.Clear(_levels);
                RenderBars();
                break;
            case OverlayState.HandsFree:
                Dot.Fill = Red;
                Label.Text = text ?? "Hands-free · press hotkey to finish";
                Bars.Visibility = Visibility.Visible;
                break;
            case OverlayState.Working:
                Dot.Fill = Amber;
                Label.Text = text ?? "Working…";
                Bars.Visibility = Visibility.Collapsed;
                break;
            case OverlayState.Message:
                Dot.Fill = Grey;
                Label.Text = text ?? "";
                Bars.Visibility = Visibility.Collapsed;
                _hideTimer.Interval = TimeSpan.FromSeconds(2.5);
                _hideTimer.Start();
                break;
        }

        if (!IsVisible)
        {
            Show();
        }
        PlaceAtBottomCenter();
    }

    /// <summary>Pushes a new mic level (0..1) into the scrolling meter. Call on the UI thread.</summary>
    public void PushLevel(float level)
    {
        Array.Copy(_levels, 1, _levels, 0, BarCount - 1);
        _levels[^1] = level;
        RenderBars();
    }

    private void RenderBars()
    {
        for (var i = 0; i < BarCount; i++)
        {
            _bars[i].Height = 3 + _levels[i] * 22;
        }
    }

    private void PlaceAtBottomCenter()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Bottom - ActualHeight - 24;
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        style |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)style);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
