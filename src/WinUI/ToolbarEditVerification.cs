using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    /// <summary>
    /// --verify-toolbar-edit: 「ボタンを選ぶ」 stays last and visible, its checklist hides and shows buttons at once, the
    /// badge counts hidden buttons, and 既定に戻す clears them. The user's own toolbar layout is restored afterwards.
    /// </summary>
    private async Task VerifyToolbarEditAsync()
    {
        var log = new List<string>(); var failures = new List<string>();
        void Check(bool ok, string what) { log.Add((ok ? "ok   " : "FAIL ") + what); if (!ok) failures.Add(what); }
        string[] savedOrder = settings.ToolbarOrder, savedHidden = settings.ToolbarHidden;
        string shots = Path.Combine(root, "artifacts"); Directory.CreateDirectory(shots);
        try
        {
            ResetToolbar(); await Task.Delay(300); MainToolbar.UpdateLayout();
            Check(MainToolbar.Children[^1] == ToolbarEditButton && ToolbarEditButton.ActualWidth > 40 && ToolbarHiddenBadge.Visibility == Visibility.Collapsed,
                "「ボタンを選ぶ」 is the last toolbar control, visible, without a badge when nothing is hidden");
            Check(!ToolbarItems.Contains(ToolbarEditButton) && !CurrentToolbarOrder().Contains(ToolbarEditButton.Name), "it is not one of the hideable items");
            await CaptureComposedAsync(Path.Combine(shots, "toolbar-edit-default.png"));

            // Open the list and untick 新規録音, as a user would.
            ToolbarEditButton.Flyout.ShowAt(ToolbarEditButton); await Task.Delay(500);
            var boxes = ((ToolbarEditFlyout.Content as StackPanel)!.Children.OfType<ScrollViewer>().First().Content as StackPanel)!.Children.OfType<CheckBox>().ToList();
            Check(boxes.Count == ToolbarItems.Length && boxes.All(b => b.IsChecked == true), $"the list has every button, all ticked ({boxes.Count})");
            Check(boxes.Where(b => !b.IsEnabled).Select(b => (string)b.Content).SequenceEqual(["開始（常に表示）", "停止（常に表示）"]), "開始 and 停止 cannot be unticked");
            var record = boxes.First(b => ((string)b.Content).StartsWith("新規録音"));
            // What the checkbox's Click handler does after the box is unticked.
            record.IsChecked = false; SetToolbarHidden("RecordToggle", true); await Task.Delay(300); MainToolbar.UpdateLayout();
            Check(MainToolbar.Hidden.Contains(RecordToggle) && Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(RecordToggle).Width == 0, "unticked 新規録音 leaves the toolbar");
            Check(ToolbarHiddenBadge.Visibility == Visibility.Visible && ToolbarHiddenCount.Text == "1" && ToolTipService.GetToolTip(ToolbarEditButton) is string tip && tip.Contains("1 個"),
                "the badge and tooltip say one button is hidden");
            Check(ToolbarEditFlyout.IsOpen, "the list stays open while choosing");
            await CaptureComposedAsync(Path.Combine(shots, "toolbar-edit-list.png"));
            // The open list does not show in the window picture; draw the list itself on the flyout's dark colour.
            if (ToolbarEditFlyout.Content is FrameworkElement list)
            {
                using var inner = await RenderElementAsync(list);
                using var onDark = new System.Drawing.Bitmap(inner.Width + 48, inner.Height + 48);
                using (var g = System.Drawing.Graphics.FromImage(onDark)) { g.Clear(System.Drawing.Color.FromArgb(44, 44, 44)); g.DrawImage(inner, 24, 24, inner.Width, inner.Height); }
                onDark.Save(Path.Combine(shots, "toolbar-edit-flyout.png"));
            }
            ToolbarEditFlyout.Hide(); await Task.Delay(300);
            await CaptureComposedAsync(Path.Combine(shots, "toolbar-edit-hidden.png"));

            // Reopen: the list reflects the hidden button; 既定に戻す shows it again.
            ToolbarEditButton.Flyout.ShowAt(ToolbarEditButton); await Task.Delay(500);
            var panel = (ToolbarEditFlyout.Content as StackPanel)!;
            var again = (panel.Children.OfType<ScrollViewer>().First().Content as StackPanel)!.Children.OfType<CheckBox>().First(b => ((string)b.Content).StartsWith("新規録音"));
            Check(again.IsChecked == false, "reopened list shows 新規録音 unticked");
            ResetToolbar(); await Task.Delay(300); MainToolbar.UpdateLayout();
            Check(MainToolbar.Hidden.Count == 0 && ToolbarHiddenBadge.Visibility == Visibility.Collapsed && RecordToggle.ActualWidth > 40, "既定に戻す brings it back and clears the badge");
            ToolbarEditFlyout.Hide();
        }
        catch (Exception ex) { failures.Add("exception: " + ex); }
        finally
        {
            settings.ToolbarOrder = savedOrder; settings.ToolbarHidden = savedHidden; settings.Save(); ApplyToolbarLayout();
            File.WriteAllText(Path.Combine(shots, "toolbar-edit-verification.txt"), (failures.Count == 0 ? "PASS" : "FAIL: " + string.Join("; ", failures)) + Environment.NewLine + string.Join(Environment.NewLine, log));
            Environment.ExitCode = failures.Count == 0 ? 0 : 1;
            await ShutdownAsync();
        }
    }
}
