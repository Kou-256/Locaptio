using Locaptio.Core.Audio;
using Microsoft.UI.Xaml;

namespace Locaptio.WinUI;

/// <summary>
/// While transcribing from Windows' default output, warns when the sound is going to another device instead
/// (e.g. Bluetooth headphones chosen in an app) and the default one is silent, so nothing can be transcribed.
/// </summary>
public sealed partial class MainWindow
{
    private int misroutedSeconds, routedSeconds;
    private bool routingCheckRunning;
    /// <summary>The device the user closed the warning for; it is not shown again for that device this session.</summary>
    private string dismissedRoutingDevice = "";
    /// <summary>Self-check: playback levels instead of the real meters.</summary>
    private Func<IReadOnlyList<OutputLevel>>? outputLevelsForVerification;

    /// <summary>Listening to the default output: Windows Live Captions, or PC audio without a chosen device.</summary>
    private bool ListensToDefaultOutput => captionStop is { IsCancellationRequested: false }
        && (UseWindowsCaptionEngine || settings.AudioInputKind is "system" or "mixed" && settings.AudioDeviceId.Length == 0);

    /// <summary>Called every second.</summary>
    private async void CheckOutputRouting()
    {
        if (routingCheckRunning) return;
        if (!ListensToDefaultOutput) { misroutedSeconds = 0; OutputRoutingWarning.IsOpen = false; return; }
        routingCheckRunning = true;
        try
        {
            var read = outputLevelsForVerification;
            var outputs = read is not null ? read() : await Task.Run(OutputRouting.Read);
            ShowOutputRouting(outputs, OutputRouting.Misrouted(outputs));
        }
        catch (Exception) { }
        finally { routingCheckRunning = false; }
    }

    private void ShowOutputRouting(IReadOnlyList<OutputLevel> outputs, OutputLevel? playing)
    {
        if (playing is null)
        {
            // Closed again once the default output has sound or the other device has been quiet for a while.
            if (++routedSeconds >= 5) { misroutedSeconds = 0; OutputRoutingWarning.IsOpen = false; }
            return;
        }
        routedSeconds = 0;
        // A few seconds in a row, so a short notification sound on another device does not raise it.
        if (++misroutedSeconds < 3 || OutputRoutingWarning.IsOpen || playing.Id == dismissedRoutingDevice) return;
        string standard = outputs.FirstOrDefault(o => o.IsDefault)?.Name ?? "既定の出力";
        string listener = UseWindowsCaptionEngine ? "Windowsライブキャプション" : "Locaptio（PC内音声）";
        OutputRoutingWarning.Title = "音が「" + playing.Name + "」から出ているため、文字起こしされません";
        OutputRoutingWarning.Message = $"{listener}はWindowsの既定の出力「{standard}」の音だけを聞いています。"
            + $"下のボタンで「{playing.Name}」を既定の出力にすると、そのまま文字起こしされます（Windowsのサウンド設定が変わります）。";
        UseOutputButton.Content = "「" + playing.Name + "」を既定の出力にする";
        OutputRoutingWarning.Tag = playing.Id;
        OutputRoutingWarning.IsOpen = true;
    }

    private void OutputRoutingClosed(Microsoft.UI.Xaml.Controls.InfoBar sender, Microsoft.UI.Xaml.Controls.InfoBarClosedEventArgs args)
    {
        if (args.Reason == Microsoft.UI.Xaml.Controls.InfoBarCloseReason.CloseButton) dismissedRoutingDevice = sender.Tag as string ?? "";
    }

    /// <summary>Self-check: records the device instead of changing Windows' default output.</summary>
    private Action<string>? setDefaultOutputForVerification;

    private void UseOutputClick(object sender, RoutedEventArgs e)
    {
        if (OutputRoutingWarning.Tag is not string id || id.Length == 0) return;
        string name = UseOutputButton.Content as string ?? "";
        try
        {
            if (setDefaultOutputForVerification is { } fake) fake(id); else DefaultOutput.Set(id);
            OutputRoutingWarning.IsOpen = false; misroutedSeconds = 0;
            Status(name.Replace("を既定の出力にする", "") + "を既定の出力にしました。この機器の音を文字起こしします。");
        }
        catch (Exception ex)
        {
            OutputRoutingWarning.Message = "既定の出力を変更できませんでした（" + ex.Message + "）。「サウンドの設定を開く」から出力を選んでください。";
        }
    }

    /// <summary>From the input list: makes the chosen device Windows' default output; the input stays "default output".</summary>
    private void SwitchDefaultOutput(AudioInputChoice choice)
    {
        string name = choice.Label.Replace("出力を切り替え: ", "");
        try
        {
            if (setDefaultOutputForVerification is { } fake) fake(choice.Selection.DeviceId); else DefaultOutput.Set(choice.Selection.DeviceId);
            OutputRoutingWarning.IsOpen = false; misroutedSeconds = 0;
            Status("「" + name + "」を既定の出力にしました。この機器の音を文字起こしします。");
        }
        catch (Exception ex) { Status("既定の出力を「" + name + "」に変更できませんでした: " + ex.Message); }
        DispatcherQueue.TryEnqueue(RefreshAudioInputs);
    }

    private async void OpenSoundSettingsClick(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound"));
}
