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
            + $"Windowsの既定の出力を「{playing.Name}」に変えるか、再生しているアプリ（Zoomなど）の出力先を「システムと同じ」にしてください。";
        OutputRoutingWarning.Tag = playing.Id;
        OutputRoutingWarning.IsOpen = true;
    }

    private void OutputRoutingClosed(Microsoft.UI.Xaml.Controls.InfoBar sender, Microsoft.UI.Xaml.Controls.InfoBarClosedEventArgs args)
    {
        if (args.Reason == Microsoft.UI.Xaml.Controls.InfoBarCloseReason.CloseButton) dismissedRoutingDevice = sender.Tag as string ?? "";
    }

    private async void OpenSoundSettingsClick(object sender, RoutedEventArgs e) =>
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:sound"));
}
