using System.Windows;
using System.Windows.Threading;
using LexVerse.Application.Realtime;
using LexVerse.Infrastructure.Diagnostics;

namespace LexVerse.App;

public partial class MainWindow
{
    private RealtimeFloatingBar? _floatingBar;
    private bool _floatingBarBusy;
    private DispatcherTimer? _overlayStyleTimer;
    private RealtimeFloatingBar.OverlayStyle? _pendingOverlayStyle;

    /// <summary>Shows the floating bar while live translation is active and keeps its state in sync.</summary>
    private void UpdateFloatingBar()
    {
        if (_cleanupStarted)
        {
            CloseFloatingBar();
            return;
        }

        var state = _realtimeModule.Coordinator.State;
        var active = state.Status is RealtimeCoordinatorStatus.Starting or RealtimeCoordinatorStatus.Running;
        if (!active)
        {
            if (_floatingBar is { IsVisible: true }) _floatingBar.Hide();
            return;
        }

        if (_floatingBar is null)
        {
            _floatingBar = new RealtimeFloatingBar();
            _floatingBar.ReselectRequested += FloatingBar_ReselectRequested;
            _floatingBar.ToggleOverlayRequested += FloatingBar_ToggleOverlayRequested;
            _floatingBar.ClearRequested += FloatingBar_ClearRequested;
            _floatingBar.OpenAppRequested += FloatingBar_OpenAppRequested;
            _floatingBar.StopRequested += FloatingBar_StopRequested;
            _floatingBar.StyleChanged += FloatingBar_StyleChanged;
        }

        var preferences = _desktopPreferences.Current;
        _floatingBar.SyncStyle(new RealtimeFloatingBar.OverlayStyle(
            preferences.OverlayOpacityPercent,
            preferences.OverlayFontScalePercent,
            preferences.OverlayPalette ?? (preferences.UseDarkOverlayBlocks ? "dark" : "light")));

        _floatingBar.Update(
            state.CaptureKind,
            _selectedWindowName,
            state.Status == RealtimeCoordinatorStatus.Running,
            _realtimeOutput.IsOverlayHidden,
            _desktopPreferences.Current.AppLanguage == "vi",
            _floatingBarBusy || _isSelectingRegion);

        if (!_floatingBar.IsVisible)
        {
            _floatingBar.PlaceNear(SystemParameters.WorkArea);
            _floatingBar.Show();
        }
    }

    private void CloseFloatingBar()
    {
        if (_floatingBar is null) return;
        _floatingBar.ReselectRequested -= FloatingBar_ReselectRequested;
        _floatingBar.ToggleOverlayRequested -= FloatingBar_ToggleOverlayRequested;
        _floatingBar.ClearRequested -= FloatingBar_ClearRequested;
        _floatingBar.OpenAppRequested -= FloatingBar_OpenAppRequested;
        _floatingBar.StopRequested -= FloatingBar_StopRequested;
        _floatingBar.StyleChanged -= FloatingBar_StyleChanged;
        _floatingBar.Close();
        _floatingBar = null;
        _overlayStyleTimer?.Stop();
    }

    // Slider drags fire many changes; save (and so re-render) at most every 150 ms.
    private void FloatingBar_StyleChanged(object? sender, RealtimeFloatingBar.OverlayStyle style)
    {
        _pendingOverlayStyle = style;
        if (_overlayStyleTimer is null)
        {
            _overlayStyleTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(150)
            };
            _overlayStyleTimer.Tick += async (_, _) => await SaveOverlayStyleAsync();
        }

        if (!_overlayStyleTimer.IsEnabled) _overlayStyleTimer.Start();
    }

    private async Task SaveOverlayStyleAsync()
    {
        _overlayStyleTimer?.Stop();
        if (_pendingOverlayStyle is not { } style || _cleanupStarted) return;
        _pendingOverlayStyle = null;
        try
        {
            await _desktopPreferences.UpdateAsync(_desktopPreferences.Current with
            {
                OverlayOpacityPercent = style.OpacityPercent,
                OverlayFontScalePercent = style.FontScalePercent,
                OverlayPalette = style.Palette
            });
        }
        catch (Exception exception)
        {
            new LocalExceptionLog().Report("floating-bar-style", exception);
        }

        // A newer change may have arrived while saving.
        if (_pendingOverlayStyle is not null) _overlayStyleTimer?.Start();
    }

    private void FloatingBar_ReselectRequested(object? sender, EventArgs e) =>
        _ = RunFloatingBarActionAsync(async () =>
        {
            await _privacyRealtimeStopTask;
            await StartRegionRealtimeAsync();
        });

    private void FloatingBar_ClearRequested(object? sender, EventArgs e) =>
        _ = RunFloatingBarActionAsync(async () =>
        {
            await _realtimeOutput.DismissCurrentAsync();
            _status = "Realtime overlay cleared.";
        });

    private void FloatingBar_StopRequested(object? sender, EventArgs e) =>
        _ = RunFloatingBarActionAsync(StopRealtimeAsync);

    private void FloatingBar_ToggleOverlayRequested(object? sender, EventArgs e)
    {
        _realtimeOutput.SetOverlayHidden(!_realtimeOutput.IsOverlayHidden);
        UpdateFloatingBar();
    }

    private void FloatingBar_OpenAppRequested(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    /// <summary>
    /// Runs a bar action through the same gate the web UI commands use, so a click never
    /// races a start/stop issued from the main window. Clicks while busy are dropped.
    /// </summary>
    private async Task RunFloatingBarActionAsync(Func<Task> action)
    {
        if (_cleanupStarted || _floatingBarBusy) return;
        if (!await _desktopCommandGate.WaitAsync(0)) return;
        _floatingBarBusy = true;
        UpdateFloatingBar();
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            new LocalExceptionLog().Report("floating-bar", exception);
        }
        finally
        {
            _floatingBarBusy = false;
            _desktopCommandGate.Release();
            PublishDesktopSnapshot();
        }
    }
}
