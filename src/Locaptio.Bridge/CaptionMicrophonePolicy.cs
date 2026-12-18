namespace Locaptio.Bridge;

internal interface ICaptionMicrophoneUi
{
    void Open();
    bool? Enabled { get; }
    bool? SystemAudioEnabled { get; }
    void EnableSystemAudio();
    void Toggle();
    void Close();
}
internal static class CaptionMicrophonePolicy
{
    public static void Synchronize(ICaptionMicrophoneUi ui, bool desired)
    {
        try
        {
            ui.Open();
            // PC音声はどちらの入力モードでも必要。マイクのみの場合は先にPC音声を有効化。
            if (ui.SystemAudioEnabled == false) ui.EnableSystemAudio();
            bool current = ui.Enabled ?? throw new InvalidOperationException("Windows側のマイク設定の状態を読み取れませんでした。");
            if (current != desired) ui.Toggle();
            // Toggle is a synchronous UIA action. Reopening the dismissed flyout
            // to read its state again repeats the visible operation. Read once,
            // toggle only when needed, and close without a second menu pass.
        }
        finally { ui.Close(); }
    }
}
