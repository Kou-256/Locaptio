using Locaptio.Bridge;
using Locaptio.Core;
using Locaptio.Core.Audio;

internal static class CaptionMicrophoneChecks
{
    private sealed class Ui(bool? enabled, bool apply = true) : ICaptionMicrophoneUi
    {
        public bool? Enabled { get; private set; } = enabled;
        public bool? SystemAudioEnabled { get; set; }
        public int Toggles, Closed, Opened, SystemChanges;
        public void SetSystemAudio(bool enabled) { SystemChanges++; SystemAudioEnabled = enabled; }
        public void Open() { Opened++; }
        public void Toggle() { Toggles++; if (!apply) throw new InvalidOperationException("UIA toggle failed"); Enabled = !Enabled; }
        public void Close() => Closed++;
    }
    public static void Run()
    {
        static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        var ui = new Ui(false);
        CaptionMicrophonePolicy.Synchronize(ui, true); CaptionMicrophonePolicy.Synchronize(ui, true);
        Check(ui.Enabled == true && ui.Toggles == 1 && ui.Opened == 2, "Mixed input toggled a configured mic back off");
        CaptionMicrophonePolicy.Synchronize(ui, false); CaptionMicrophonePolicy.Synchronize(ui, false);
        Check(ui.Enabled == false && ui.Toggles == 2 && ui.Closed == 4, "PC-only did not disable mic idempotently");
        var modern = new Ui(true) { SystemAudioEnabled = false };
        CaptionMicrophonePolicy.Synchronize(modern, false);
        CaptionMicrophonePolicy.Synchronize(modern, false);
        Check(modern.SystemChanges == 1 && modern.SystemAudioEnabled == true && modern.Toggles == 1 && modern.Enabled == false, "Audio sources did not switch from microphone only to playback only");
        Check(ui.SystemChanges == 0, "Legacy settings must not assume a system audio toggle");
        CaptionMicrophonePolicy.Synchronize(modern, true, microphoneOnly: true);
        CaptionMicrophonePolicy.Synchronize(modern, true, microphoneOnly: true);
        Check(modern.Enabled == true && modern.SystemAudioEnabled == false && modern.Toggles == 2 && modern.SystemChanges == 2, "Mic isolation failed");
        var legacy = new Ui(false);
        try { CaptionMicrophonePolicy.Synchronize(legacy, true, true); throw new Exception("Mixed audio accepted"); } catch (InvalidOperationException) { }
        Check(legacy.Toggles == 0, "Legacy Windows microphone enabled without source isolation");
        var unknown = new Ui(null);
        try { CaptionMicrophonePolicy.Synchronize(unknown, true); throw new Exception("Unknown state accepted"); } catch (InvalidOperationException) { }
        Check(unknown.Toggles == 0 && unknown.Closed == 1, "Unknown mic state changed blindly");
        var failed = new Ui(false, false);
        try { CaptionMicrophonePolicy.Synchronize(failed, true); throw new Exception("Failed UIA action accepted"); } catch (InvalidOperationException) { }
        Check(failed.Closed == 1, "Failed mic change left menus open");
        Check(WindowsCaptionInputPolicy.Choices().Count == 2 && WindowsCaptionInputPolicy.Choices().All(c => WindowsCaptionInputPolicy.Supported(c.Selection)), "Windows offered unsupported inputs");
        Check(WindowsCaptionInputPolicy.Normalize(new("microphone", "old-device")).Kind == "mixed" && WindowsCaptionInputPolicy.Normalize(new("application", ProcessId: 123)).Kind == "system", "Old selections did not migrate");
        var boundary = new CaptionBaselineBoundary();
        var tracker = new WindowsCaptionTracker(true);
        Check(boundary.Begin("process-1:start-1"), "Initial connection did not establish a boundary");
        tracker.ResetBaseline("過去の文章。");
        Check(!boundary.Begin("process-1:start-1"), "Menu/UIA replacement discarded early speech");
        var early = tracker.Observe("過去の文章。録音開始直後の発話。", System.Diagnostics.Stopwatch.GetTimestamp()).Single();
        Check(early.English == "録音開始直後の発話。", "Setup-time speech was lost or old text leaked");
        tracker.ResetBaseline("過去の文章。録音開始直後の発話。");
        var newRecording = tracker.Observe("過去の文章。録音開始直後の発話。新規録音の最初。", System.Diagnostics.Stopwatch.GetTimestamp()).Single();
        Check(newRecording.English == "新規録音の最初。" && newRecording.Id > early.Id, "Recording reset lost the first new phrase or reused an ID");
        Check(boundary.Begin("process-1:start-2"), "Native process restart retained an obsolete boundary");
        Console.WriteLine("PASS: PC/mixed Windows routes; legacy input normalization; single-pass mic ON/OFF action, idempotence, unknown-state safety, failure cleanup");
    }
}
