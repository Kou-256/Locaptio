namespace Locaptio.Bridge;

internal interface ICaptionMicrophoneUi
{
    void Open();
    bool? Enabled { get; }
    bool? SystemAudioEnabled { get; }
    void SetSystemAudio(bool enabled);
    void Toggle();
    void Close();
}
internal static class CaptionMicrophonePolicy
{
    // Windows字幕の一つのテキストには入力元の情報がない。本人用では混合を許可しない。
    public static void Synchronize(ICaptionMicrophoneUi ui, bool desired, bool microphoneOnly = false, Action<bool, bool>? remember = null)
    {
        try
        {
            ui.Open();
            if (microphoneOnly)
            {
                if (ui.SystemAudioEnabled is not bool system || ui.Enabled is not bool mic)
                    throw new InvalidOperationException("Windows字幕の入力を分離できません。マイクはローカル認識を使用してください。");
                remember?.Invoke(mic, system);
                if (!mic)
                {
                    ui.Toggle();
                    ui.Close();
                    ui.Open();
                }
                if (ui.Enabled != true) throw new InvalidOperationException("Windows字幕のマイクが有効になりません。");
                if (ui.SystemAudioEnabled == true) ui.SetSystemAudio(false);
                if (ui.SystemAudioEnabled != false || ui.Enabled != true)
                    throw new InvalidOperationException("マイク専用に切り替えられませんでした。");
                return;
            }
            if (ui.SystemAudioEnabled == false) ui.SetSystemAudio(true);
            bool current = ui.Enabled ?? throw new InvalidOperationException("Windows側のマイク設定の状態を読み取れませんでした。");
            if (current != desired) ui.Toggle();
            // Toggle is a synchronous UIA action. Reopening the dismissed flyout
            // to read its state again repeats the visible operation. Read once,
            // toggle only when needed, and close without a second menu pass.
        }
        finally { ui.Close(); }
    }
}
