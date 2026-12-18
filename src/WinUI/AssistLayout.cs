using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    // 小さい画面では両方の最小サイズを比例縮小。ウィンドウの伸縮で保存値は変えない。
    private static double SplitShare(double share, double space, double first, double second)
    {
        double basis = Math.Max(space, first + second);
        return Math.Clamp(share, first / basis, Math.Max(first / basis, 1 - second / basis));
    }

    private void ApplyAssistSplit()
    {
        bool active = AssistPane.Visibility == Visibility.Visible;
        double left = active ? SplitShare(settings.AssistAnswerShare, AssistWorkspace.ActualWidth - AnswerGrip.Width, 300, 228) : 0;
        double upper = active && OwnPane.Visibility == Visibility.Visible ? SplitShare(settings.AssistPlaybackShare, AssistWorkspace.ActualHeight - LogGrip.Height, 88, 98) : 1;
        AssistWorkspace.ColumnDefinitions[0].Width = new GridLength(left, GridUnitType.Star);
        AssistWorkspace.ColumnDefinitions[2].Width = new GridLength(1 - left, GridUnitType.Star);
        AssistLogs.RowDefinitions[0].Height = new GridLength(upper, GridUnitType.Star);
        AssistLogs.RowDefinitions[2].Height = new GridLength(1 - upper, GridUnitType.Star);
    }

    private void AssistResizeDrag(object sender, DragDeltaEventArgs e)
    {
        if (ReferenceEquals(sender, AnswerGrip))
        {
            double width = Math.Max(1, AssistWorkspace.ActualWidth - AnswerGrip.Width);
            settings.AssistAnswerShare = SplitShare((AssistPane.ActualWidth + e.HorizontalChange) / width, width, 300, 228);
        }
        else
        {
            double height = Math.Max(1, AssistWorkspace.ActualHeight - LogGrip.Height);
            settings.AssistPlaybackShare = SplitShare((PlaybackPane.ActualHeight + e.VerticalChange) / height, height, 88, 98);
        }
        ApplyAssistSplit();
    }

    private void AssistResizeEnd(object sender, DragCompletedEventArgs e) => settings.Save();

    private void AssistResetSize(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ReferenceEquals(sender, AnswerGrip)) settings.AssistAnswerShare = .60;
        else settings.AssistPlaybackShare = .53;
        ApplyAssistSplit();
        settings.Save();
        e.Handled = true;
    }
}
