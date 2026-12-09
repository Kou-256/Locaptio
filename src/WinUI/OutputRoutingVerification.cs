using Locaptio.Core.Audio;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    /// <summary>
    /// Self-check with sample playback levels (no real meters, audio or Windows settings): sound on headphones while the
    /// default speakers are silent raises the warning after a few seconds; it closes when the sound moves back and stays
    /// closed for a device the user dismissed.
    /// </summary>
    private async Task VerifyOutputRoutingAsync()
    {
        var log = new List<string>(); var failures = new List<string>();
        void Check(bool ok, string what) { log.Add((ok ? "ok   " : "FAIL ") + what); if (!ok) failures.Add(what); }
        string kind = settings.AudioInputKind, device = settings.AudioDeviceId, engine = settings.SpeechEngine;
        try
        {
            timer.Stop();
            settings.SpeechEngine = "windows-live"; settings.AudioInputKind = "system"; settings.AudioDeviceId = "";
            captionStop = new();
            OutputLevel speakers = new("spk", "スピーカー (サンプル)", 0, true), headphones = new("hp", "ヘッドホン (Bluetoothのサンプル)", .3f, false);
            IReadOnlyList<OutputLevel> levels = [speakers, headphones];
            outputLevelsForVerification = () => levels;
            async Task Tick(int seconds) { for (int i = 0; i < seconds; i++) { CheckOutputRouting(); await Task.Delay(30); } }
            await Tick(2);
            Check(!OutputRoutingWarning.IsOpen, "a short sound on another device does not warn");
            await Tick(1);
            Check(OutputRoutingWarning.IsOpen && OutputRoutingWarning.Title.Contains("ヘッドホン (Bluetoothのサンプル)") && OutputRoutingWarning.Message.Contains("スピーカー (サンプル)") && OutputRoutingWarning.Message.Contains("ライブキャプション"),
                "sound on headphones while the default speakers are silent warns: " + OutputRoutingWarning.Title + " / " + OutputRoutingWarning.Message);
            await Task.Delay(300); await CaptureComposedAsync(Path.Combine(root, "artifacts", "output-routing-warning.png"));
            levels = [speakers with { IsDefault = false, Peak = 0 }, headphones with { IsDefault = true }];
            await Tick(5);
            Check(!OutputRoutingWarning.IsOpen, "the warning closes when the headphones become the default output");
            levels = [speakers, headphones];
            await Tick(3);
            OutputRoutingWarning.IsOpen = false; dismissedRoutingDevice = "hp"; // as when closed with ×
            await Tick(4);
            Check(!OutputRoutingWarning.IsOpen, "a device the user dismissed is not warned about again");
            dismissedRoutingDevice = ""; captionStop.Dispose(); captionStop = null; await Tick(1);
            Check(!OutputRoutingWarning.IsOpen, "no warning while not transcribing");
            Check(OutputRouting.Misrouted([speakers with { Peak = .1f }, headphones]) is null && OutputRouting.Misrouted([speakers, headphones with { Peak = .01f }]) is null
                && OutputRouting.Misrouted([speakers, headphones])?.Id == "hp", "only a silent default with sound elsewhere counts");
            var real = OutputRouting.Read();
            log.Add("this PC: " + string.Join(" | ", real.Select(o => $"{o.Name}{(o.IsDefault ? " (既定)" : "")} {o.Peak:F3}")));
        }
        catch (Exception ex) { failures.Add("exception: " + ex); }
        finally
        {
            outputLevelsForVerification = null; captionStop?.Dispose(); captionStop = null; OutputRoutingWarning.IsOpen = false;
            settings.AudioInputKind = kind; settings.AudioDeviceId = device; settings.SpeechEngine = engine;
            Directory.CreateDirectory(Path.Combine(root, "artifacts"));
            File.WriteAllText(Path.Combine(root, "artifacts", "output-routing-verification.txt"), (failures.Count == 0 ? "PASS" : "FAIL: " + string.Join("; ", failures)) + Environment.NewLine + string.Join(Environment.NewLine, log));
            Environment.ExitCode = failures.Count == 0 ? 0 : 1;
            await ShutdownAsync();
        }
    }
}
