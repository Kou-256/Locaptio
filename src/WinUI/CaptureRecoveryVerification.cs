using Locaptio.Core;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    private const string ProbeQuestion = "あなたの研究内容を教えてください。";

    private bool QuestionSaved(int id) => AssistInterview.Journal(
        Path.Combine(root, "artifacts", $"capture-test-{id}.json"), "面接").Load()
        .Any(item => item.Question.Contains("研究内容"));

    private async Task VerifyCaptureQuestionAsync()
    {
        for (int i = 0; i < 50 && !QuestionSaved(Environment.ProcessId); i++) await Task.Delay(100);
        if (recordingStop == null || !QuestionSaved(Environment.ProcessId))
            throw new InvalidOperationException("No detected question during recording");
        if (!Environment.GetCommandLineArgs().Contains("--interrupt-capture-test")) return;
        // Only the isolated verification instance. Leave the recorder running and skip normal cleanup.
        settings.AutosaveSession = true;
        await Task.Delay(5500);
        if (VideoRecording && Environment.GetCommandLineArgs().Contains("--long-video-probe"))
        {
            // Exercise changing frames within the isolated test window.
            for (int i = 0; i < 240; i++)
            {
                SessionTitle.Text = $"復元テスト {i}  " + new string('■', i % 45);
                await Task.Delay(100);
            }
        }
        if (SessionAutosave.TryLoad(autosavePath)?.RecordingPath != recordingPath)
            throw new InvalidOperationException("No automatic checkpoint");
        Environment.Exit(73);
    }

    private async Task VerifyInterruptedCaptureAsync()
    {
        int code = 1;
        string message;
        try
        {
            int id = int.Parse(Environment.GetCommandLineArgs().Last());
            string orphan = Path.Combine(Path.GetTempPath(), $"Locaptio-verify-autosave-{id}", $"session-{id}.json");
            Directory.CreateDirectory(Path.GetDirectoryName(autosavePath)!);
            File.Copy(orphan, Path.Combine(Path.GetDirectoryName(autosavePath)!, $"session-{id}.json"));
            FindInterruptedSession();
            var snapshot = SessionAutosave.TryLoad(pendingRecoveryPath) ?? throw new InvalidDataException("Missing snapshot");
            await RestoreSessionAsync(snapshot);
            bool text = history.Any(row => row.English.Contains("研究内容"));
            bool media = restoredInterruptedPath.Length > 0 && File.Exists(restoredInterruptedPath);
            bool journal = QuestionSaved(id);
            string detail = "";
            if (media)
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(restoredInterruptedPath);
                var duration = PlaybackClock.IsVideo(restoredInterruptedPath)
                    ? (await file.Properties.GetVideoPropertiesAsync()).Duration
                    : (await file.Properties.GetMusicPropertiesAsync()).Duration;
                media = duration.TotalSeconds > 0;
                detail = $"bytes={new FileInfo(restoredInterruptedPath).Length} duration={duration.TotalSeconds:F3}s";
                if (media && PlaybackClock.IsVideo(restoredInterruptedPath))
                {
                    // MediaComposition trims fragmented MP4s to its editing range.
                    // Check the actual file with a full frame decode in the external probe.
                    var properties = await file.Properties.GetVideoPropertiesAsync();
                    media = properties.Width > 0 && properties.Height > 0;
                    detail += $" size={properties.Width}x{properties.Height}";
                }
            }
            message = $"{detail} notice={RecoveryNotice.IsOpen} text={text} media={media} question={journal} format={Path.GetExtension(snapshot.RecordingPath)}";
            if (RecoveryNotice.IsOpen && media && (Environment.GetCommandLineArgs().Contains("--silent-probe") ? snapshot.Rows.Length == 0 : text && journal)) code = 0;
        }
        catch (Exception ex) { message = ex.ToString(); }
        File.WriteAllText(Path.Combine(root, "artifacts", "capture-restart.txt"), message);
        Environment.ExitCode = code;
        await ShutdownAsync();
    }

    private async Task<bool> VerifyCaptureRestartAsync()
    {
        UpdateCommandStates();
        if (!RecordToggle.IsEnabled || !VideoToggle.IsEnabled || history.Count == 0) return false;
        int prompts = 0;
        confirmNewRecordingForVerification = () => { prompts++; return Task.FromResult(false); };
        RecordToggle.IsChecked = true;
        VideoToggleClick(VideoToggle, new Microsoft.UI.Xaml.RoutedEventArgs());
        await Task.Delay(100);
        return prompts == 2 && recordingStop == null && history.Count > 0 &&
            RecordToggle.IsEnabled && VideoToggle.IsEnabled;
    }
}
