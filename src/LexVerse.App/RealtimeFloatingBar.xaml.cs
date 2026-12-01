using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using LexVerse.Application.Realtime;

namespace LexVerse.App;

/// <summary>
/// Small always-on-top control bar shown while live translation runs, so the user can
/// hide, clear, reselect or stop without switching back to the main window.
/// </summary>
public partial class RealtimeFloatingBar : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;
    private const uint WdaExcludeFromCapture = 0x00000011;

    // Remember where the user dragged the bar for the rest of the app session.
    private static Point? _lastPosition;
    private static readonly System.Windows.Media.Brush RunningBrush = Frozen(0x3D, 0xD6, 0x8C);
    private static readonly System.Windows.Media.Brush RunningHaloBrush = Frozen(0x1F, 0x9D, 0x55);
    private static readonly System.Windows.Media.Brush StartingBrush = Frozen(0xF5, 0xB0, 0x41);
    private static readonly System.Windows.Media.Brush StartingHaloBrush = Frozen(0xB8, 0x62, 0x00);

    private static System.Windows.Media.Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private bool _vietnamese;
    private bool _overlayHidden;
    private bool _busy;

    public event EventHandler? ReselectRequested;
    public event EventHandler? ToggleOverlayRequested;
    public event EventHandler? ClearRequested;
    public event EventHandler? OpenAppRequested;
    public event EventHandler? StopRequested;
    public event EventHandler<OverlayStyle>? StyleChanged;

    private static readonly (string Id, string English, string Vietnamese, string Background, string Foreground)[] Palettes =
    [
        ("dark", "Dark", "Tối", "#18181B", "#FFFFFF"),
        ("light", "Light", "Sáng", "#FFFFFF", "#111827"),
        ("subtitle", "Subtitle", "Phụ đề", "#000000", "#FFE45C"),
        ("paper", "Paper", "Giấy", "#F6EEDC", "#3B2F1E"),
        ("blue", "Blue", "Xanh", "#1E3A5F", "#FFFFFF")
    ];

    private OverlayStyle _style = new(85, 100, "dark");
    private bool _syncingStyle;

    public RealtimeFloatingBar()
    {
        InitializeComponent();
        ApplyLabels();
        RefreshPalette();
    }

    /// <summary>Opacity %, text scale % and palette id the user picked on the bar.</summary>
    public sealed record OverlayStyle(int OpacityPercent, int FontScalePercent, string Palette);

    /// <summary>Reflects saved preferences, unless the user is dragging a slider right now.</summary>
    public void SyncStyle(OverlayStyle style)
    {
        if (OpacitySlider.IsMouseCaptureWithin || FontScaleSlider.IsMouseCaptureWithin) return;
        var paletteChanged = style.Palette != _style.Palette;
        _style = style;
        _syncingStyle = true;
        try
        {
            OpacitySlider.Value = style.OpacityPercent;
            FontScaleSlider.Value = style.FontScalePercent;
        }
        finally { _syncingStyle = false; }
        OpacityValue.Text = $"{style.OpacityPercent}%";
        FontScaleValue.Text = $"{style.FontScalePercent}%";
        if (paletteChanged) RefreshPalette();
    }

    private void RefreshPalette()
    {
        PaletteList.ItemsSource = Palettes.Select(palette => new
        {
            palette.Id,
            Label = T(palette.English, palette.Vietnamese),
            Background = palette.Background,
            Foreground = palette.Foreground,
            Ring = palette.Id == _style.Palette ? "#F4F4F5" : "#3A3A42"
        }).ToArray();
    }

    private void Style_Click(object sender, RoutedEventArgs e)
    {
        StylePanel.Visibility = StylePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        ApplyLabels();
    }

    private void StyleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncingStyle || OpacityValue is null || FontScaleValue is null) return;
        _style = _style with
        {
            OpacityPercent = (int)Math.Round(OpacitySlider.Value),
            FontScalePercent = (int)Math.Round(FontScaleSlider.Value)
        };
        OpacityValue.Text = $"{_style.OpacityPercent}%";
        FontScaleValue.Text = $"{_style.FontScalePercent}%";
        StyleChanged?.Invoke(this, _style);
    }

    private void Palette_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id } || id == _style.Palette) return;
        _style = _style with { Palette = id };
        RefreshPalette();
        StyleChanged?.Invoke(this, _style);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(handle, GwlExStyle);
        _ = SetWindowLong(handle, GwlExStyle, style | WsExToolWindow | WsExNoActivate);
        // Keep the bar out of screen captures so OCR never reads its labels.
        _ = SetWindowDisplayAffinity(handle, WdaExcludeFromCapture);
    }

    /// <summary>Places the bar at its last dragged position, or top-centre of the given work area.</summary>
    public void PlaceNear(Rect workArea)
    {
        double width = ActualWidth;
        if (width <= 0 && Content is UIElement content)
        {
            content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            width = content.DesiredSize.Width;
        }
        if (width <= 0) width = 360;
        if (_lastPosition is { } position && workArea.Contains(position))
        {
            Left = position.X;
            Top = position.Y;
            return;
        }

        Left = workArea.Left + (workArea.Width - width) / 2;
        Top = workArea.Top + 8;
    }

    public void Update(RealtimeCaptureKind? kind, string? windowName, bool running, bool overlayHidden, bool vietnamese, bool busy)
    {
        var languageChanged = _vietnamese != vietnamese;
        _vietnamese = vietnamese;
        if (languageChanged) RefreshPalette();
        _overlayHidden = overlayHidden;
        _busy = busy;
        ReselectButton.Visibility = kind == RealtimeCaptureKind.Region ? Visibility.Visible : Visibility.Collapsed;
        StatusDot.Fill = running ? RunningBrush : StartingBrush;
        StatusHalo.Fill = running ? RunningHaloBrush : StartingHaloBrush;
        StatusText.Text = running ? T("Translating", "Đang dịch") : T("Starting", "Đang bắt đầu");
        DetailText.Text = kind switch
        {
            RealtimeCaptureKind.Region => T("Region", "Theo vùng"),
            RealtimeCaptureKind.Window => string.IsNullOrWhiteSpace(windowName) ? T("App window", "Theo app") : windowName,
            RealtimeCaptureKind.FullScreen => T("Full screen", "Toàn màn hình"),
            _ => string.Empty
        };
        ReselectButton.IsEnabled = !busy;
        ClearButton.IsEnabled = !busy;
        StopButton.IsEnabled = !busy;
        ApplyLabels();
    }

    private void ApplyLabels()
    {
        SetLabel(ReselectButton, T("Select a new region", "Chọn vùng mới"));
        ToggleOverlayButton.Content = _overlayHidden ? "" : "";
        ToggleOverlayButton.Tag = _overlayHidden ? "on" : null;
        StyleButton.Tag = StylePanel.Visibility == Visibility.Visible ? "on" : null;
        StopText.Text = T("Stop", "Dừng");
        SetLabel(ToggleOverlayButton, _overlayHidden ? T("Show translation", "Hiện bản dịch") : T("Hide translation", "Ẩn bản dịch"));
        SetLabel(ClearButton, T("Clear overlay", "Xóa lớp phủ"));
        SetLabel(StyleButton, StylePanel.Visibility == Visibility.Visible
            ? T("Close overlay style", "Đóng tùy chỉnh lớp phủ")
            : T("Customize overlay", "Tùy chỉnh lớp phủ"));
        OpacityLabel.Text = T("Overlay opacity", "Độ đậm lớp phủ");
        FontScaleLabel.Text = T("Text size", "Cỡ chữ");
        PaletteLabel.Text = T("Translation colours", "Màu bản dịch");
        SetLabel(OpenAppButton, T("Open LexVerse", "Mở LexVerse"));
        SetLabel(StopButton, T("Stop live translation", "Dừng dịch"));
        SetLabel(DragHandle, T("Drag to move", "Kéo để di chuyển"));
    }

    private static void SetLabel(FrameworkElement element, string label)
    {
        element.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(element, label);
    }

    private string T(string english, string vietnamese) => _vietnamese ? vietnamese : english;

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { return; }
        _lastPosition = new Point(Left, Top);
    }

    private void Reselect_Click(object sender, RoutedEventArgs e) { if (!_busy) ReselectRequested?.Invoke(this, EventArgs.Empty); }
    private void ToggleOverlay_Click(object sender, RoutedEventArgs e) => ToggleOverlayRequested?.Invoke(this, EventArgs.Empty);
    private void Clear_Click(object sender, RoutedEventArgs e) { if (!_busy) ClearRequested?.Invoke(this, EventArgs.Empty); }
    private void OpenApp_Click(object sender, RoutedEventArgs e) => OpenAppRequested?.Invoke(this, EventArgs.Empty);
    private void Stop_Click(object sender, RoutedEventArgs e) { if (!_busy) StopRequested?.Invoke(this, EventArgs.Empty); }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
}
