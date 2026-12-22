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
            if (Environment.GetCommandLineArgs().Contains("--with-assist"))
            {
                AssistClick(this, new Microsoft.UI.Xaml.RoutedEventArgs());
                Check(assistWorker != null, "Live Assist is running");
            }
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
            Check((UseOutputButton.Content as string)?.Contains("ヘッドホン (Bluetoothのサンプル)") == true, "the button names the device");
            await Task.Delay(300); await CaptureComposedAsync(Path.Combine(root, "artifacts", "output-routing-warning.png"));
            string? switched = null; setDefaultOutputForVerification = id => switched = id;
            UseOutputClick(UseOutputButton, new()); await Task.Delay(100);
            Check(switched == "hp" && !OutputRoutingWarning.IsOpen && StatusText.Text.Contains("既定の出力にしました"), "the button makes the headphones the default output: " + switched + " / " + StatusText.Text);
            // The input list shows the connected devices; choosing one makes it the default output.
            switched = null; OutputRoutingWarning.IsOpen = false;
            RefreshAudioInputs();
            var labels = (AudioSelector.ItemsSource as System.Collections.IEnumerable)?.OfType<AudioInputChoice>().Select(c => c.Label).ToList() ?? [];
            log.Add("list: " + string.Join(" | ", labels));
            Check(labels.Count > 0 && labels[0] == "PC内音声（既定の出力: スピーカー (サンプル)）" && labels.Contains("出力を切り替え: ヘッドホン (Bluetoothのサンプル)")
                && (AudioSelector.SelectedItem as AudioInputChoice)?.Label == labels[0], "the input list names the default output and lists the other connected device");
            AudioSelector.OpenForScreenshot(); await Task.Delay(400);
            await CaptureComposedAsync(Path.Combine(root, "artifacts", "output-device-list.png"));
            AudioSelector.CloseForScreenshot(); await Task.Delay(100);
            AudioSelector.SelectedItem = ((System.Collections.IEnumerable)AudioSelector.ItemsSource!).OfType<AudioInputChoice>().First(c => c.Selection.Kind == Locaptio.Core.WindowsCaptionInputPolicy.SwitchOutput);
            levels = [speakers with { IsDefault = false, Peak = 0 }, headphones with { IsDefault = true }];
            await Task.Delay(200);
            Check(switched == "hp" && settings.AudioInputKind == "system" && settings.AudioDeviceId == "" && StatusText.Text.Contains("既定の出力にしました")
                && (AudioSelector.SelectedItem as AudioInputChoice)?.Label == "PC内音声（既定の出力: ヘッドホン (Bluetoothのサンプル)）",
                "choosing the headphones in the list makes them the default and the list follows: " + switched + " / " + (AudioSelector.SelectedItem as AudioInputChoice)?.Label);
            await Tick(5);
            Check(!OutputRoutingWarning.IsOpen, "no warning once the headphones are the default output");
            levels = [speakers, headphones];
            await Tick(3);
            OutputRoutingWarning.IsOpen = false; dismissedRoutingDevice = "hp"; // as when closed with ×
            await Tick(4);
            Check(!OutputRoutingWarning.IsOpen, "a device the user dismissed is not warned about again");
            dismissedRoutingDevice = ""; captionStop.Dispose(); captionStop = null; await Tick(1);
            Check(!OutputRoutingWarning.IsOpen, "no warning while not transcribing");
            Check(OutputRouting.Misrouted([speakers with { Peak = .1f }, headphones]) is null && OutputRouting.Misrouted([speakers, headphones with { Peak = .01f }]) is null
                && OutputRouting.Misrouted([speakers, headphones])?.Id == "hp", "only a silent default with sound elsewhere counts");
            // The real Windows call, setting the current default again so nothing changes on this PC.
            using (var enumerator = new NAudio.CoreAudioApi.MMDeviceEnumerator())
            {
                string console = enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Console).ID;
                string? current = DefaultOutput.CurrentId();
                if (current is not null && current == console) { DefaultOutput.Set(current); Check(DefaultOutput.CurrentId() == current, "Windows accepts the default-output call (re-set to the current device)"); }
                else log.Add("skip real call: console and multimedia defaults differ");
            }
            var real = OutputRouting.Read();
            log.Add("this PC: " + string.Join(" | ", real.Select(o => $"{o.Name}{(o.IsDefault ? " (既定)" : "")} {o.Peak:F3}")));
        }
        catch (Exception ex) { failures.Add("exception: " + ex); }
        finally
        {
            outputLevelsForVerification = null; setDefaultOutputForVerification = null; captionStop?.Dispose(); captionStop = null; OutputRoutingWarning.IsOpen = false;
            settings.AudioInputKind = kind; settings.AudioDeviceId = device; settings.SpeechEngine = engine;
            Directory.CreateDirectory(Path.Combine(root, "artifacts"));
            File.WriteAllText(Path.Combine(root, "artifacts", "output-routing-verification.txt"), (failures.Count == 0 ? "PASS" : "FAIL: " + string.Join("; ", failures)) + Environment.NewLine + string.Join(Environment.NewLine, log));
            Environment.ExitCode = failures.Count == 0 ? 0 : 1;
            await ShutdownAsync();
        }
    }
}
