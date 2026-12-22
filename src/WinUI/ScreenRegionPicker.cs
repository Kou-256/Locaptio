using Locaptio.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace Locaptio.WinUI;

internal sealed class ScreenRegionPicker : Grid
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hwnd, ref Windows.Graphics.PointInt32 point);

    private CaptureRegion Pixels(Point a, Point b, CaptureTarget target)
    {
        double scale = XamlRoot.RasterizationScale;
        double X(double x) => Math.Clamp(x * scale, 0, target.Width);
        double Y(double y) => Math.Clamp(y * scale, 0, target.Height);
        return CaptureRegion.FromCorners(X(a.X), Y(a.Y), X(b.X), Y(b.Y));
    }

    internal static async Task<CaptureRegion?> PickAsync(CaptureTarget target, CaptureRegion? verificationDrag = null)
    {
        if (CaptureTargets.DisplayBounds(target.DeviceName) is not { } screen ||
            screen.Width != target.Width || screen.Height != target.Height)
            throw new InvalidOperationException("ディスプレイを選び直してください。");

        var result = new TaskCompletionSource<CaptureRegion?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var surface = new ScreenRegionPicker { Background = new SolidColorBrush(Microsoft.UI.Colors.Black), IsTabStop = true };
        surface.ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Cross);
        var box = new Border
        {
            BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.White), BorderThickness = new Thickness(3),
            Background = new SolidColorBrush(Microsoft.UI.Colors.DeepSkyBlue), Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
        };
        var hint = new TextBlock
        {
            Text = "録画する範囲をドラッグ　・　Esc または右クリックでキャンセル",
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White), FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        surface.Children.Add(box);
        surface.Children.Add(hint);
        Point? start = null;
        uint pointer = 0;
        surface.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(surface);
            if (p.Properties.IsRightButtonPressed) { result.TrySetResult(null); return; }
            if (start != null || !p.Properties.IsLeftButtonPressed || !surface.CapturePointer(e.Pointer)) return;
            start = p.Position;
            pointer = p.PointerId;
        };
        void Draw(Point a, Point b)
        {
            var raw = surface.Pixels(a, b, target);
            var r = CaptureRegion.Fit(raw, target.Width, target.Height) ?? new CaptureRegion(0, 0, target.Width, target.Height);
            double sx = 1 / surface.XamlRoot.RasterizationScale, sy = sx;
            box.Margin = new Thickness(r.X * sx, r.Y * sy, 0, 0);
            box.Width = r.Width * sx;
            box.Height = r.Height * sy;
            box.Visibility = Visibility.Visible;
            hint.Text = $"{r.Width} × {r.Height} px　・　離して確定　・　Esc でキャンセル";
        }
        void Finish(Point a, Point b)
        {
            var r = surface.Pixels(a, b, target);
            result.TrySetResult(r.Width < 4 || r.Height < 4 ? null : r);
        }
        surface.PointerMoved += (_, e) =>
        {
            if (start is { } a && pointer == e.Pointer.PointerId) Draw(a, e.GetCurrentPoint(surface).Position);
        };
        surface.PointerReleased += (_, e) =>
        {
            if (start is not { } a || pointer != e.Pointer.PointerId) return;
            start = null;
            Finish(a, e.GetCurrentPoint(surface).Position);
        };
        surface.PointerCaptureLost += (_, _) => { if (start != null) result.TrySetResult(null); };
        surface.KeyDown += (_, e) => { if (e.Key == VirtualKey.Escape) result.TrySetResult(null); };
        var overlay = new Window { Title = "Locaptio — 録画範囲を選択", Content = surface };
        bool closed = false;
        overlay.Closed += (_, _) => { closed = true; result.TrySetResult(null); };
        overlay.Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated) result.TrySetResult(null); };
        try
        {
            var presenter = (OverlappedPresenter)overlay.AppWindow.Presenter;
            presenter.IsResizable = false;
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            overlay.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(screen.Left, screen.Top, screen.Width, screen.Height));
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(overlay);
            WindowAppearance.SetOpacity(hwnd, .45);
            overlay.Activate();
            // Windows 11 may keep an invisible resize frame around a borderless window.
            overlay.AppWindow.ResizeClient(new(screen.Width, screen.Height));
            var origin = new Windows.Graphics.PointInt32();
            if (!ClientToScreen(hwnd, ref origin)) throw new InvalidOperationException("画面の位置を取得できません。");
            var pos = overlay.AppWindow.Position;
            overlay.AppWindow.Move(new(pos.X + screen.Left - origin.X, pos.Y + screen.Top - origin.Y));
            surface.Focus(FocusState.Programmatic);
            if (verificationDrag is { } test)
            {
                await Task.Delay(350);
                if (closed || surface.ActualWidth <= 0 || surface.ActualHeight <= 0) return null;
                origin = new();
                if (!ClientToScreen(hwnd, ref origin) || origin.X != screen.Left || origin.Y != screen.Top ||
                    overlay.AppWindow.ClientSize.Width != screen.Width || overlay.AppWindow.ClientSize.Height != screen.Height)
                    throw new InvalidOperationException($"選択画面の位置・サイズが一致しません ({origin.X},{origin.Y})");
                double scale = surface.XamlRoot.RasterizationScale;
                var a = new Point((test.X + test.Width) / scale, (test.Y + test.Height) / scale);
                var b = new Point(test.X / scale, test.Y / scale);
                Draw(a, b);
                await Task.Delay(200);
                Finish(a, b);
            }
            return await result.Task;
        }
        finally { if (!closed) overlay.Close(); }
    }
}
