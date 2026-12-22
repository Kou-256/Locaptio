using System.Windows.Automation;

namespace Locaptio.Bridge;

internal sealed class CaptionMicrophoneUi(nint handle) : ICaptionMicrophoneUi
{
    private AutomationElement? microphone, submenu;
    private readonly nint previousForeground = NativeWindow.GetForegroundWindow();
    private AutomationElement[] Roots()
    {
        var root = AutomationElement.FromHandle(handle);
        return new[] { root }.Concat(AutomationElement.RootElement.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty, root.Current.ProcessId)).Cast<AutomationElement>()).ToArray();
    }
    private static string Normalize(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '&')).ToLowerInvariant();
    private AutomationElement? FindId(string id) => Roots().Select(root => root.FindFirst(TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.AutomationIdProperty, id), new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))).FirstOrDefault(item => item is not null);
    private AutomationElement? FindMenu(params string[] names) => Roots().SelectMany(root => root.FindAll(TreeScope.Descendants,
        new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))).Cast<AutomationElement>())
        .FirstOrDefault(item => names.Any(name => Normalize(name) == Normalize(item.Current.Name)));
    private AutomationElement? FindMicrophone() => FindId("MicrophoneMenuFlyoutItem") ?? FindMenu("マイク オーディオを含める", "マイク音声を含める", "Include microphone audio");
    private AutomationElement? FindAudioSources() => FindId("AudioSourceMenuFlyoutSubItem")
        ?? FindMenu("オーディオ ソース", "音声ソース", "Audio source", "Audio sources");
    private AutomationElement? FindSubmenu() => FindAudioSources() ?? FindId("PreferencesButton")
        ?? FindMenu("設定", "基本設定", "Preferences", "Settings");
    private AutomationElement? FindSystemAudio() => FindId("SystemAudioMenuFlyoutItem") ?? FindMenu("システム オーディオを含める", "システム音声を含める", "Include system audio");
    private static void Invoke(AutomationElement item)
    {
        if (item.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) { ((ExpandCollapsePattern)expand).Expand(); return; }
        if (item.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) { ((InvokePattern)invoke).Invoke(); return; }
        throw new InvalidOperationException("Windows側のメニューを操作できませんでした。");
    }
    private static AutomationElement Wait(Func<AutomationElement?> find, bool requireEnabled = true)
    {
        long until = Environment.TickCount64 + 3000;
        do { if (find() is { } item && (!requireEnabled || item.Current.IsEnabled)) return item; Thread.Sleep(100); } while (Environment.TickCount64 < until);
        throw new InvalidOperationException("Windows字幕の「オーディオ ソース → マイク オーディオを含める」が見つかりません。歯車メニューを閉じてから再度開始してください。");
    }
    public void Open()
    {
        try { OpenMenu(); }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException)
        {
            // 起動直後や項目の切替直後はフライアウトが作り直される。読み取りだけを再試行。
            Close();
            Thread.Sleep(250);
            OpenMenu();
        }
    }
    private void OpenMenu()
    {
        if ((microphone = FindMicrophone()) is not null) return;
        // 新版にも「設定」は残るため、音声専用のサブメニューを先に探す。
        submenu = FindSubmenu();
        if (submenu is null)
        {
            var settings = Wait(() => FindId("SettingsButton"));
            Invoke(settings);
            submenu = Wait(FindSubmenu);
        }
        Invoke(submenu);
        Wait(FindMicrophone, requireEnabled: false);
    }
    private static bool? Read(AutomationElement? item) =>
        item?.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle) == true
            ? ((TogglePattern)toggle).Current.ToggleState switch { ToggleState.On => true, ToggleState.Off => false, _ => null }
            : null;
    public bool? Enabled => Read(microphone = FindMicrophone());
    public bool? SystemAudioEnabled => Read(FindSystemAudio());
    public void SetSystemAudio(bool enabled)
    {
        var item = FindSystemAudio();
        if (Read(item) == enabled) return;
        if (item is null || Read(item) is null) throw new InvalidOperationException("システム オーディオの状態を確認できません。");
        ((TogglePattern)item.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        Thread.Sleep(180);
        Open();
        if (SystemAudioEnabled != enabled) throw new InvalidOperationException("システム オーディオを切り替えられませんでした。");
    }
    public void Toggle()
    {
        if (microphone is null) throw new InvalidOperationException("Windowsのマイク設定がありません。");
        ((TogglePattern)microphone.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
    }
    public void Close()
    {
        try
        {
            if (submenu?.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand) == true) ((ExpandCollapsePattern)expand).Collapse();
            if (FindSubmenu() is not null)
            {
                var settings = AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SettingsButton"));
                // Invoke shows the flyout again; it is not a close operation.
                if (settings?.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var collapse) == true) ((ExpandCollapsePattern)collapse).Collapse();
            }
            // Escape is posted only to this Live Captions window while its known
            // settings menu is visible. Never send keys to whichever app has focus.
            for (int i = 0; i < 3 && FindId("SettingsMenuFlyout") is not null; i++)
            {
                NativeWindow.DismissMenu(handle);
                Thread.Sleep(100);
            }
            // Remove keyboard selection from Settings, then return focus only
            // if the user has not switched to an unrelated application.
            nint foreground = NativeWindow.GetForegroundWindow();
            if (foreground == previousForeground || NativeWindow.SameProcess(foreground, handle))
            {
                try { AutomationElement.FromHandle(handle).SetFocus(); }
                finally { if (previousForeground != 0 && previousForeground != handle) NativeWindow.SetForegroundWindow(previousForeground); }
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
    }
}
