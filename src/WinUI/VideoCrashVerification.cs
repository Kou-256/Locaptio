using Microsoft.UI.Xaml;

namespace Locaptio.WinUI;

// --verify-video-crash <seconds> <folder>: records Locaptio's own window (synthetic, no sound) into <folder>\crash.mp4
// and ends the process abruptly <seconds> after the recorder really started, as a crash would. The caller then checks
// what is left on disk and whether it can be recovered.
public sealed partial class MainWindow
{
    private async Task VerifyVideoCrashAsync()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--verify-video-crash");
        double seconds = double.Parse(args[at + 1], System.Globalization.CultureInfo.InvariantCulture);
        string folder = args[at + 2]; Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "crash.mp4");
        // Optional: a countdown, and counting the time from the click instead of from 「● 録画中」.
        int countdown = args.Length > at + 3 ? int.Parse(args[at + 3]) : 0;
        bool fromClick = args.Contains("--from-click");
        if (args.Contains("--real-countdown")) countdownStepForVerification = 1000;
        if (args.Contains("--software")) videoAttemptsToFailForVerification = 1;
        Title = "Locaptio — 録画の強制終了の検証";
        confirmReplacementForVerification = _ => Task.FromResult(true); confirmNewRecordingForVerification = () => Task.FromResult(true);
        recordingFilePickerForVerification = () => Task.FromResult<string?>(path);
        var size = AppWindow.Size;
        var target = args.Contains("--display") ? CaptureTargets.List().First(t => t.IsDisplay) : new CaptureTarget(false, "", hwnd, "Locaptio（検証）", size.Width, size.Height);
        captureChoiceForVerification = () => Task.FromResult<CaptureChoice?>(new(target, false, false, true, false, 30, "standard", countdown, false, false));
        var started = System.Diagnostics.Stopwatch.StartNew();
        VideoToggleClick(VideoToggle, new RoutedEventArgs());
        if (!fromClick) { for (int i = 0; i < 300 && RecordingLabel.Text != "● 録画中"; i++) await Task.Delay(50); started.Restart(); }
        // Something changes on screen every frame.
        var timeline = new List<string>(); string last = "";
        while (started.Elapsed.TotalSeconds < seconds)
        {
            StatusText.Text = "経過 " + started.Elapsed.TotalSeconds.ToString("F2"); await Task.Delay(33);
            long bytes = File.Exists(recordingPath) ? new FileInfo(recordingPath).Length : -1;
            string now = RecordingLabel.Text + " " + (bytes > 0 ? "data" : bytes.ToString());
            if (now != last) { timeline.Add($"{started.Elapsed.TotalSeconds:F2}s {now}"); last = now; }
        }
        File.WriteAllLines(Path.Combine(folder, "timeline.txt"), timeline);
        File.WriteAllText(Path.Combine(folder, "crash.txt"), $"label={RecordingLabel.Text}; elapsed={started.Elapsed.TotalSeconds:F2}; size={(File.Exists(path) ? new FileInfo(path).Length : -1)}");
        Environment.FailFast("Locaptio video crash verification");
    }

    /// <summary>
    /// --verify-interrupted-recording &lt;report&gt; --autosave-folder &lt;folder&gt;: the start after a crash. Reports the notice and,
    /// when a recording was recovered, opens it and checks it plays (length, size), with a screenshot.
    /// </summary>
    private async Task VerifyInterruptedRecordingAsync()
    {
        var args = Environment.GetCommandLineArgs();
        string report = args[Array.IndexOf(args, "--verify-interrupted-recording") + 1];
        var lines = new List<string>();
        try
        {
            for (int i = 0; i < 200 && !InterruptedRecordingNotice.IsOpen; i++) await Task.Delay(50);
            lines.Add("notice=" + InterruptedRecordingNotice.IsOpen + "; severity=" + InterruptedRecordingNotice.Severity);
            lines.Add("title=" + InterruptedRecordingNotice.Title);
            lines.Add("message=" + InterruptedRecordingNotice.Message);
            lines.Add("open button=" + OpenInterruptedButton.Visibility);
            await Task.Delay(300); await CaptureComposedAsync(Path.ChangeExtension(report, ".notice.png"));
            if (InterruptedRecordingNotice.IsOpen && OpenInterruptedButton.Visibility == Visibility.Visible)
            {
                string file = interruptedRecordingToOpen;
                var video = await (await Windows.Storage.StorageFile.GetFileFromPathAsync(file)).Properties.GetVideoPropertiesAsync();
                lines.Add($"video={video.Width}x{video.Height}; duration={video.Duration.TotalSeconds:F2}s; bytes={new FileInfo(file).Length}");
                // A frame from the middle of what was recovered, saved as an image.
                var composition = new Windows.Media.Editing.MediaComposition();
                composition.Clips.Add(await Windows.Media.Editing.MediaClip.CreateFromFileAsync(await Windows.Storage.StorageFile.GetFileFromPathAsync(file)));
                using (var frame = await composition.GetThumbnailAsync(video.Duration / 2, 960, 0, Windows.Media.Editing.VideoFramePrecision.NearestFrame))
                using (var saved = File.Create(Path.ChangeExtension(report, ".frame.jpg"))) await frame.AsStreamForRead().CopyToAsync(saved);
                OpenInterruptedRecordingClick(OpenInterruptedButton, new RoutedEventArgs());
                for (int i = 0; i < 100 && playbackPath != file; i++) await Task.Delay(100);
                await Task.Delay(800);
                if (playbackReader is not null) { playbackReader.CurrentTime = video.Duration / 2; await Task.Delay(600); UpdatePlaybackPosition(); }
                lines.Add($"opened={playbackPath == file}; reviewing={reviewingRecording}; playable={EnsurePlayback()}; noticeClosed={!InterruptedRecordingNotice.IsOpen}");
                await Task.Delay(500); await CaptureComposedAsync(Path.ChangeExtension(report, ".opened.png"));
            }
        }
        catch (Exception ex) { lines.Add("exception=" + ex); }
        File.WriteAllLines(report, lines);
        await ShutdownAsync();
    }
}
