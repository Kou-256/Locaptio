using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    private Popup? completionNotice;
    private async void CompletionToast(string message, FrameworkElement? owner = null, bool warning = false)
    {
        if (closing) return;
        var anchor = owner?.XamlRoot != null ? owner : Root;
        if (anchor.XamlRoot is not { } surface) return;
        var bar = new InfoBar
        {
            IsOpen = true, IsClosable = false, Title = message, RequestedTheme = Root.RequestedTheme,
            Severity = warning ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
            Width = Math.Clamp(surface.Size.Width - 24, 1, 440)
        };
        var notice = new Popup { XamlRoot = surface, Child = bar, IsHitTestVisible = false,
            HorizontalOffset = Math.Max(0, (surface.Size.Width - bar.Width) / 2), VerticalOffset = 14 };
        try
        {
            if (completionNotice != null) completionNotice.IsOpen = false;
            completionNotice = notice;
            notice.IsOpen = true;
            await Task.Delay(3500);
            if (completionNotice == notice && anchor.XamlRoot == surface) notice.IsOpen = false;
        }
        catch (System.Runtime.InteropServices.COMException) { /* ウィンドウは閉じられた */ }
        finally { if (completionNotice == notice) completionNotice = null; }
    }
}
