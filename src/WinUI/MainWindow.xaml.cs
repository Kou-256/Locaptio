using System.Diagnostics;
using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using System.Text;
using System.Runtime.InteropServices;
using Locaptio.App;
using Locaptio.Core;
using Locaptio.Core.AI;
using Locaptio.Core.Audio;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics;

namespace Locaptio.WinUI;
public sealed partial class MainWindow : Window
{
    private readonly Settings settings = Settings.Load();
    private SettingsNavigation? settingsNavigation;
    private readonly TranscriptBuffer transcript = new();
    private readonly TranscriptSessionClock transcriptClock = new();
    private bool stoppingAll;
    private Func<Task>? stopWindowsCaptionsForVerification;
    private readonly SortedDictionary<long, CaptionUpdate> captions = new();
    // History contains data only; ListView realizes just the viewport's rows.
    private readonly ObservableCollection<CaptionHistoryEntry> history = new();
    private readonly List<long> historyIds = new();
    private readonly Dictionary<long, CaptionUpdate> selectedRowUpdates = new();
    private ScrollViewer? historyScroll;
    private bool followLatest = true;
    private int followPasses;
    private readonly DispatcherTimer followTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? captionStop, recordingStop;
    private Task? captionTask, recordingTask, saveTask;
    private Task? llmReady;
    private PreparedInference? prepared;
    private readonly PreparationTracker preparationTracker = new();
    private long preparationEpoch, preparationStarted;
    private bool preparationVisible;
    private string preparedKey = "";
    private LocalBackend? speech, translation;
    private LocalBackend? accurateSpeech;
    private LocalLlmBackend? llm;
    private readonly string originalMode;
    private readonly bool originalLlm;
    private readonly bool originalCorrection;
    private readonly string originalDevice;
    private readonly bool originalCpu;
    private Pipeline? pipeline;
    private WindowsCaptionSession? windowsSession;
    private SpeakerRecognitionSession? speakerSession;
    private string root = "", recordingPath = "";
    private string activeSpeechModel = "";
    private long clearedAt, recordingStarted;
    private bool closeReady, closing, saving, dialogOpen;
    private bool initialized, modeChanging;
    private bool inputChanging, refreshingAudio, updatingRecordToggle;
    private Func<Task<string?>>? recordingFilePickerForVerification;
    private Func<CancellationToken, long, Task>? captionsForVerification;
    private bool correctionChecked, windowsBridgeConnected;
    private readonly List<(CaptionUpdate Caption, long At)> translationVerificationUpdates = [];
    private readonly List<double> verifiedRenderLags = [];
    private double sttMs, translationMs, totalMs;
    private readonly nint hwnd;
    private Window? settingsWindow;
    private FeatureSwitch? settingsCorrectionToggle;
    /// <summary>The main window's look (its own palette, background and spacing over the shared settings).</summary>
    private Settings mainView = new();
    private string? originalMainPaletteForStyle;
    private bool captionRedrawQueued;
    private readonly DispatcherTimer settingsSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private CaptionWindow? captionWindow;
    private Window? modelHelpWindow;
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(nint window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
    public MainWindow()
    {
        originalMode = settings.CaptionMode; originalLlm = settings.UseLocalLlm;
        originalCorrection = settings.CorrectTranscriptWithAi;
        originalDevice = settings.InferenceDevice; originalCpu = settings.CpuOnly;
        if (Environment.GetCommandLineArgs().Contains("--verify-japanese")) settings.CaptionMode = "japanese";
        if (Environment.GetCommandLineArgs().Contains("--verify-llm")) { settings.UseLocalLlm = true; settings.CaptionMode = "translate"; }
        if (Environment.GetCommandLineArgs().Contains("--verify-correction")) settings.CorrectTranscriptWithAi = true;
        if (Environment.GetCommandLineArgs().Contains("--verify-npu")) { settings.InferenceDevice = "npu"; settings.CpuOnly = false; }
        if (Environment.GetCommandLineArgs().Contains("--verify-cuda")) { settings.InferenceDevice = "cuda"; settings.CpuOnly = false; settings.CaptionMode = "translate"; settings.UseLocalLlm = false; }
        InitializeComponent();
        Root.SizeChanged += (_, _) => { if (AssistPane.Visibility == Visibility.Visible) ArrangeSupportPanes(); };
        AssistWorkspace.SizeChanged += (_, _) => ApplyAssistSplit();
        CaptionList.SizeChanged += (_, _) =>
        {
            if (AssistPane.Visibility == Visibility.Visible && followLatest && history.Count > 0)
            { followPasses = 3; followTimer.Start(); }
        };
        if (SpokenVerification) Root.Loaded += async (_, _) => await VerifySpokenAsync();
        if (Environment.GetCommandLineArgs().Contains("--verify-live-assist"))
            Root.Loaded += (_, e) => AssistClick(this, e);
        CaptionList.ItemsSource = history; InitializeTranscriptSelection(); InitializeInlineEditing(); InitializeLiveSummary(); InitializeRecordingPlayback(); InitializeStatusDetails(); InitializeTranscriptTools(); InitializeCommandStates(); followTimer.Tick += FollowHistory; hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Locaptio.ico"));
        ExtendsContentIntoTitleBar = false; SystemBackdrop = new TransparentWindowBackdrop(retainSurface: true);
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(true, true); presenter.IsAlwaysOnTop = settings.KeepOnTop; presenter.IsMaximizable = true; presenter.IsMinimizable = true;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        double scale = GetDpiForWindow(hwnd) / 96.0;
        var size = new SizeInt32(Math.Clamp(settings.WinUiWidth > 0 ? settings.WinUiWidth : (int)(settings.Width * scale), Math.Min((int)(760 * scale), area.Width), area.Width), Math.Clamp(settings.WinUiHeight > 0 ? settings.WinUiHeight : (int)(settings.Height * scale), Math.Min((int)(360 * scale), area.Height), area.Height));
        AppWindow.MoveAndResize(new RectInt32(Math.Clamp(settings.WinUiLeft, area.X, area.X + area.Width - size.Width), Math.Clamp(settings.WinUiTop, area.Y, area.Y + area.Height - size.Height), size.Width, size.Height));
        AppWindow.Changed += (_, args) =>
        {
            if (!closing && (args.DidPositionChange || args.DidSizeChange) && presenter.State == OverlappedPresenterState.Restored) RememberBounds();
        };
        AppWindow.Closing += async (_, args) =>
        {
            if (closeReady) return;
            args.Cancel = true;
            await ShutdownAsync();
        };
        ModeSelector.OwnerWindow = this; TargetSelector.OwnerWindow = this; AudioSelector.OwnerWindow = this; RefreshModeLabels();
        settingsSaveTimer.Tick += (_, _) => { settingsSaveTimer.Stop(); settings.Save(); }; Closed += (_, _) => { if (settingsSaveTimer.IsEnabled) { settingsSaveTimer.Stop(); settings.Save(); } };
        root = FindRoot(); ModeSelector.SelectedIndex = ModeIndex(settings.CaptionMode); RefreshAudioInputs(); ApplySettings(); ApplyToolbarLayout(); InitializeToolbarCollapse(); InitializeKeepOnTop(); ShowCrashNoticeIfAny(); initialized = true; timer.Tick += (_, _) => { UpdateDiagnostics(); UpdatePreparationDisplay(); CheckOutputRouting(); }; timer.Start();
        Root.Loaded += async (_, _) =>
        {
            ApplyMainTextOpacity(Root);
            if (!Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify")) && settings.CheckUpdatesOnStartup) _ = CheckForUpdatesAsync(false);
            if (Environment.GetCommandLineArgs().Contains("--verify-winui")) await VerifyAsync();
            else if (!Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify")) && settings.PreloadCudaModels && settings.InferenceDevice == "cuda") await PreloadAsync();
            // AI features left on last time: download a missing model now rather than after Start.
            if (!Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify"))) PrepareAiInBackground(loadNow: false);
        };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-lifecycle")) await VerifyLifecycleAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-stop-options")) await VerifyStopOptionsAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-caption-idle")) await VerifyCaptionIdleAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-appearance-stress")) await VerifyAppearanceStressAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-caption-behavior")) await VerifyCaptionBehaviorAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-windows-translation")) await VerifyWindowsTranslationAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Any(a => a is "--verify-windows-live" or "--verify-windows-start")) await VerifyWindowsLiveAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-caption-style")) await VerifyCaptionStyleAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-opacity")) await VerifyOpacityAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-mixed")) await VerifyMixedInputAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-history")) await VerifyHistoryAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-windows-warning")) await VerifyWindowsWarningAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-windows-recovery")) await VerifyWindowsRecoveryAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-recording-ui")) await VerifyRecordingUiAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-output-routing")) await VerifyOutputRoutingAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-toolbar-edit")) await VerifyToolbarEditAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-recording-playback")) await VerifyRecordingPlaybackAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-session-workflow")) await VerifySessionWorkflowAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-library-view")) await VerifyLibraryViewAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-file-import")) await VerifyFileImportAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-preparation-failure")) await VerifyPreparationFailureAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-update-notification")) await VerifyUpdateNotificationAsync(); };
        Root.Loaded += (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-windows-input-view") || Environment.GetCommandLineArgs().Contains("--verify-windows-controls-view")) PrepareWindowsInputView(); };
        Root.Loaded += async (_, _) =>
        {
            if (!Environment.GetCommandLineArgs().Contains("--verify-selection-ui")) return;
            Title = "Locaptio — 範囲選択テスト";
            string mode = settings.CaptionMode; double opacity = settings.BackgroundOpacity;
            settings.CaptionMode = "japanese"; settings.BackgroundOpacity = 1; ApplySettings(); captionStop = new();
            Closed += (_, _) => { settings.CaptionMode = mode; settings.BackgroundOpacity = opacity; settings.Save(); };
            for (int i = 1; i <= 40; i++) UpdateCaption(new(i, 1, $"行{i:D2}：マウスで複数の行をまたいで選択できます。", null, true, Stopwatch.GetTimestamp(), 0, 0));
            await Task.Delay(300); PauseHistoryFollowing(); CaptionList.ScrollIntoView(history[0], ScrollIntoViewAlignment.Leading);
        };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-speakers")) await VerifySpeakersAsync(); };
        Root.Loaded += async (_, _) => { if (Environment.GetCommandLineArgs().Contains("--verify-settings-preparation")) await VerifySettingsPreparationAsync(); };
    }
    private async Task ShutdownAsync()
    {
        if (closing) return;
        closing = true; CloseAssistEditors(); assistPopup?.Close(); stopAssist?.Invoke(); ClosePlayback(); updateStop.Cancel(); timer.Stop(); toolLlm?.Dispose(); toolLlm = null; followTimer.Stop(); autosaveTimer.Stop(); captionWindow?.Close(); modelHelpWindow?.Close(); settingsWindow?.Close();
        AppWindow.Hide();
        await Task.Yield(); // Complete the native Closing callback before destroying the window.
        try
        {
            // Signal both operations immediately; inference cleanup must not delay WAV finalization.
            var shutdown = Stopwatch.StartNew();
            prepared?.Dispose(); prepared = null; liveContentCheck?.Dispose();
            await Task.WhenAll(StopAsync(), StopRecordingAsync(), FinishUpdateAsync());
            await CloseWindowsCaptionsAsync();
            if (saveTask is not null) { try { await saveTask; } catch { } }
            // A normal exit leaves no snapshot; one found at the next start therefore means a crash.
            await FinishAutosaveAsync();
            if (((OverlappedPresenter)AppWindow.Presenter).State == OverlappedPresenterState.Restored) RememberBounds();
            if (Environment.GetCommandLineArgs().Contains("--verify-lifecycle")) { settings.CaptionMode = originalMode; settings.UseLocalLlm = originalLlm; }
            restoreInputViewSettings?.Invoke(); restoreInputViewSettings = null;
            settings.Save();
            if (Environment.GetCommandLineArgs().Contains("--verify-lifecycle"))
            {
                using var wave = new NAudio.Wave.WaveFileReader(Path.Combine(root, "artifacts", "winui-shutdown.wav"));
                bool passed = lifecycleMinimized && shutdown.Elapsed.TotalSeconds < 5 && wave.TotalTime.TotalSeconds > .5;
                File.WriteAllText(Path.Combine(root, "artifacts", "winui-lifecycle-verification.txt"), $"PASS={passed}; minimized/restored={lifecycleMinimized}; cleanupMs={shutdown.Elapsed.TotalMilliseconds:F0}; WAV={wave.TotalTime.TotalSeconds:F2}s; startupClose={Environment.GetCommandLineArgs().Contains("--verify-startup-close")}");
                Environment.ExitCode = passed ? 0 : 1;
            }
        }
        finally { closeReady = true; Close(); }
    }
    private string FindRoot()
    {
        if (Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify")) && IsRuntime(Environment.CurrentDirectory)) return Environment.CurrentDirectory;
        if (IsRuntime(settings.RuntimeDirectory)) return settings.RuntimeDirectory;
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (IsRuntime(folder.FullName)) { settings.RuntimeDirectory = folder.FullName; settings.Save(); return folder.FullName; }
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Locaptio", "runtime");
        if (IsRuntime(local)) return local;
        var previous = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalCaptionTranslate", "runtime");
        return IsRuntime(previous) ? previous : "";
    }
    private static bool IsRuntime(string path) => !string.IsNullOrEmpty(path) && File.Exists(Path.Combine(path, "inference", "worker.py"));
    private string WindowsBackendDescription(TranslationRoute? route) => "Windowsライブキャプション連携（Windows側の認識結果）" + (assistInput == AssistInput.Separate ? " · PCとマイクを分離" : "") + (route is { } r ? " · " + (r.BuiltIn ? "FuguMT速報翻訳" + (settings.UseLocalLlm ? " → Qwen文脈翻訳: ON" : " · 文脈LLM翻訳: OFF") : $"翻訳: {TranslationPacks.Name(r.Source)}→{TranslationPacks.Name(r.Target)}") : "") + (settings.CorrectTranscriptWithAi ? " · 文章AI補正: ON" : " · 文章AI補正: OFF");
    private void Status(string text) => DispatcherQueue.TryEnqueue(() => { CrashReport.Note(text); if (!closing) { if (text.StartsWith("Windowsライブキャプション接続済み")) windowsBridgeConnected = true; StatusText.Text = text; if (text.StartsWith("AI確認済み") || text.StartsWith("AI文脈補正を反映")) correctionChecked = true; } });
    private void WindowsConnectionChanged(bool connected, string message)
    {
        windowsBridgeConnected = connected;
        WindowsCaptionWarning.IsOpen = !connected;
        if (connected) return;
        WindowsCaptionWarning.Message = message + " 現在の文章は保持されます。録音中の場合、録音は継続しています。";
        StatusText.Text = "Windows字幕の再接続を待っています。";
        captionWindow?.Update([]);
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        if (presenter.State == OverlappedPresenterState.Minimized) presenter.Restore();
        Activate();
    }
    private async void StartClick(object sender, RoutedEventArgs e)
    {
        if (AssistPane.Visibility == Visibility.Visible && assistWorker == null)
            resumeAssist?.Invoke();
        await StartAsync();
    }
    private void AiCorrectionChanged(object sender, RoutedEventArgs e)
    {
        SetAiCorrectionEnabled(AiCorrectionToggle.IsChecked == true);
        ApplySettings();
        PrepareAiInBackground();
    }
    /// <summary>Translation-time palettes (original / translation), default first; "custom" uses one chosen color.</summary>
    private static readonly string[] TranslationPalettes = ["white-cyan", "yellow-white", "cyan-white", "white-yellow", "white", "custom"];
    private static readonly string[] TranslationPaletteLabels = ["原文: 白／翻訳: 水色（既定）", "原文: 黄色／翻訳: 白", "原文: 水色／翻訳: 白", "原文: 白／翻訳: 黄色", "原文・翻訳とも白", "指定した文字色"];
    private void SetAiCorrectionEnabled(bool enabled)
    {
        settings.CorrectTranscriptWithAi = enabled;
        if (windowsSession is not null)
        {
            windowsSession.SetCorrectionEnabled(enabled);
            BackendText.Text = WindowsBackendDescription(Route);
        }
        else if (captionStop is not null) Status("AI補正の変更は、次回Startから反映されます。");
    }
    private async Task StartAsync(bool allowRecordingDialog = false)
    {
        if (modelPreparationStop is not null) { Status("モデル準備が完了するか、中止してから開始してください。"); return; }
        if (captionStop is not null || closing || stoppingAll || dialogOpen && !allowRecordingDialog) return; root = FindRoot();
        if (reviewingRecording && recordingStop is null)
        {
            if (!await ConfirmTranscriptReplacementAsync("新しい文字起こしを開始します。")) return;
            ClearCaptions(); reviewingRecording = false; playbackDocument = null;
            PlaybackPanel.Visibility = RecordingSearchPanel.Visibility = Visibility.Collapsed;
        }
        ClosePlayback();
        if (captionWindow is not null) captionWindow.Playback = false;
        if (root.Length == 0 && (!UseWindowsCaptionEngine || !TranscriptionOnly)) { StatusText.Text = "Settingsでモデル・推論環境のフォルダーを指定してください。"; ShowStatusDetails(pin: true); ((OverlappedPresenter)AppWindow.Presenter).Restore(); Activate(); return; }
        WindowsCaptionWarning.IsOpen = false; WindowsLanguageWarning.IsOpen = false; correctionChecked = false; captionStop = new(); transcriptClock.Start(); StartButton.IsEnabled = false; StopButton.IsEnabled = true;
        liveSummaryDismissed = false; SyncLiveSummaryPane(); PrepareAiInBackground();
        RenderCaptions();
        SessionTitle.Text = recordingStop is null ? "文字起こし（録音なし）" : "新規録音中：" + Path.GetFileName(Path.GetDirectoryName(recordingPath));
        StatusText.Text = "ローカルモデルを読み込み中…"; captionTask = RunCaptionsAsync(captionStop.Token); await Task.Yield();
    }
    private async Task RunCaptionsAsync(CancellationToken token)
    {
        BeginAssistAudio();
        using var micStop = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task micTask = Task.CompletedTask;
        resetAssist?.Invoke();
        long sessionIdOffset = historyIds.LastOrDefault();
        try
        {
            if (captionsForVerification is not null) { await captionsForVerification(token, sessionIdOffset); return; }
            bool japanese = SpeechJapanese; var route = Route is { } chosen ? TranslationPacks.Route(chosen.Source, chosen.Target, root) : null;
            if (MissingTranslationPack(root) is { } missing) { StatusText.Text = missing; ShowStatusDetails(pin: true); return; }
            bool separate = assistInput == AssistInput.Separate;
            bool mixed = assistInput == AssistInput.Mixed;
            if (separate) micTask = RunOwnSpeechAsync(micStop.Token);
            SpeakerStatusText.Visibility = settings.SpeakerDiarization ? Visibility.Visible : Visibility.Collapsed;
            if (settings.SpeakerDiarization) StartSpeakerRecognition(token);
            if (UseWindowsCaptionEngine && !separate)
            {
                WindowsMicrophoneNotice.IsOpen = false;
                prepared?.Dispose(); prepared = null; preparedKey = ""; speech = translation = accurateSpeech = null; llm = null;
                windowsBridgeConnected = false;
                using var live = new WindowsCaptionSession(AppContext.BaseDirectory, japanese, root, settings.InferenceDevice, settings.CpuOnly, LlmModelFile, Terms.TranslationGlossary(settings.TranslationGlossary), () => settings.AutoRestartWindowsCaptions, readSystemAudio: mixed ? () => WindowsCaptionRecovery.ReadSystemAudio() || ReadDefaultMicrophoneLevel() : null, correctTranscript: settings.CorrectTranscriptWithAi, autoSwitchLanguage: settings.AutoSwitchWindowsCaptionLanguage, restartSeconds: () => settings.WindowsCaptionRestartSeconds, includeMicrophone: mixed, correctionGlossary: Terms.CorrectionHint(), route: route, language: SpeechLanguage);
                windowsSession = live;
                live.OperationChanged += active => DispatcherQueue.TryEnqueue(() =>
                {
                    if (!closing && ReferenceEquals(windowsSession, live)) WindowsOperationText.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                });
                var windowsProgress = BeginPreparation(); live.PreparationChanged += windowsProgress;
                live.Caption += update => DispatcherQueue.TryEnqueue(() => { if (!token.IsCancellationRequested) UpdateCaption(update with { Id = update.Id + sessionIdOffset }); }); live.Status += Status;
                live.LanguageWarning += message => DispatcherQueue.TryEnqueue(() =>
                {
                    if (closing || token.IsCancellationRequested) return;
                    WindowsLanguageWarning.Message = message; WindowsLanguageWarning.IsOpen = message.Length > 0;
                });
                live.ConnectionChanged += (connected, message) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (!closing && !token.IsCancellationRequested) WindowsConnectionChanged(connected, message);
                });
                sttMs = translationMs = totalMs = 0;
                BackendText.Text = WindowsBackendDescription(route);
                StatusText.Text = settings.AutoSwitchWindowsCaptionLanguage ? "Windows字幕の言語を本体のモードに合わせて接続します。" : "Windowsの認識言語を本アプリのモードと合わせてください。接続前の履歴は保存しません。";
                await live.RunAsync(token); return;
            }
            bool cpu = settings.CpuOnly || settings.InferenceDevice == "cpu" || Environment.GetCommandLineArgs().Contains("--cpu");
            string model = settings.FastTranscription && !settings.RealtimeCaptions && SpeechLanguage == "en" ? (File.Exists(Path.Combine(root, "models", "speech-base", "model.bin")) ? "base" : "small") : settings.SpeechModel;
            await SpeechPreparation.EnsureAsync(root, model, route is { BuiltIn: true }, cpu ? "cpu" : settings.InferenceDevice, BeginPreparation(), token);
            var session = PrepareModels(japanese, model, cpu, route);
            await session.Ready.WaitAsync(token);
            speech = session.LiveSpeech; translation = session.Translation;
            accurateSpeech = session.Preview is not null ? session.Speech : null;
            speech.ResetSpeechContext();
            accurateSpeech?.ResetSpeechContext();
            activeSpeechModel = model;
            llm = session.Llm; llmReady = session.LlmReady;
            if (llm is not null) llm.CorrectionGlossary = Terms.CorrectionHint();
            ReadyLocalLlm? readyLlm = llm is not null && llmReady is not null ? new(llm, llmReady) : null;
            Status(settings.CorrectTranscriptWithAi ? "文脈AI補正はONです。準備後、確定した発話を補正します。" : "文脈AI補正はOFFです。設定でONにできます。");
            pipeline = new(speech, translation, route is null, route is { BuiltIn: true } && settings.UseLocalLlm ? readyLlm : null, separate ? new AudioInputSelection() : SelectedAudio(), settings.FastTranscription, settings.CorrectTranscriptWithAi ? readyLlm : null, accurateSpeech is null ? null : new ReadySpeechBackend(accurateSpeech, session.AccuracyReady), translationGlossary: Terms.TranslationGlossary(settings.TranslationGlossary), sourceLanguage: SpeechLanguage); pipeline.Status += Status; pipeline.Caption += update => DispatcherQueue.TryEnqueue(() => { if (!token.IsCancellationRequested) UpdateCaption(update with { Id = update.Id + sessionIdOffset }); });
            if (speakerSession is { } speaker) { pipeline.AudioFrameCaptured += speaker.Submit; speakerPipeline = pipeline; }
            StatusText.Text = (japanese ? "日本語" : "英語") + "音声を待っています…" + (route is { } shown ? $"（{TranslationPacks.Name(shown.Target)}に翻訳）" : ""); await Task.Run(() => pipeline.RunAsync(token), token);
        }
        catch (OperationCanceledException) { StatusText.Text = token.IsCancellationRequested ? "停止しました。" : "モデル初期化がタイムアウトしました。"; }
        catch (Exception ex) { StatusText.Text = ex.Message; ShowStatusDetails(pin: true); if (!closing && captionWindow is not null) { ((OverlappedPresenter)AppWindow.Presenter).Restore(); Activate(); } }
        finally
        {
            preparationEpoch++; preparationVisible = false; PreparationPanel.Visibility = Visibility.Collapsed;
            if (token.IsCancellationRequested && prepared is not null && (!prepared.Ready.IsCompleted || !prepared.AccuracyReady.IsCompleted || prepared.LlmReady is { IsCompleted: false }))
            {
                prepared.Dispose(); prepared = null; preparedKey = ""; preparationEpoch++; preparationVisible = false;
                PreparationPanel.Visibility = Visibility.Collapsed;
                SetTextIfChanged(PreparationText, "モデル準備を中止しました。");
            }
            await micStop.CancelAsync();
            await micTask;
            if (assistInput is AssistInput.Separate or AssistInput.Microphone) OwnStatus.Text = "停止中";
            await StopSpeakerRecognitionAsync();
            transcriptClock.Stop();
            windowsSession = null; WindowsOperationText.Visibility = Visibility.Collapsed;
            WindowsLanguageWarning.IsOpen = false;
            WindowsMicrophoneNotice.IsOpen = false;
            WindowsCaptionWarning.IsOpen = false; windowsBridgeConnected = false;
            speech = null; accurateSpeech = null; translation = null; pipeline = null; llm = null; llmReady = null;
            captionWindow?.Update([]);
            captionStop?.Dispose(); captionStop = null; ArrangeSupportPanes(); StartButton.IsEnabled = true; StopButton.IsEnabled = recordingStop is not null;
            SyncLiveSummaryPane();
        }
    }
    private PreparedInference PrepareModels(bool japanese, string model, bool cpu, TranslationRoute? route = null)
    {
        string speechPrompt = Terms.SpeechPrompt(settings.SpeechPrompt);
        string key = System.Text.Json.JsonSerializer.Serialize(new { root, japanese, language = SpeechLanguage, route, model, cpu, settings.InferenceDevice, speechPrompt, settings.FastTranscription, settings.RealtimeCaptions, settings.RealtimePreviewOnGpu, settings.RealtimePreviewModel, settings.CorrectTranscriptWithAi, settings.UseLocalLlm, LlmModelFile });
        if (prepared is null || preparedKey != key || !prepared.IsUsable)
        {
            prepared?.Dispose();
            var reportProgress = BeginPreparation();
            preparedModel = (japanese, model, speechPrompt);
            prepared = new(root, japanese, model, speechPrompt, settings.InferenceDevice, cpu, settings.FastTranscription, settings.CorrectTranscriptWithAi || route is { BuiltIn: true } && settings.UseLocalLlm, LlmModelFile, Status, realtime: settings.RealtimeCaptions, previewCpu: !settings.RealtimePreviewOnGpu, previewModel: settings.RealtimePreviewModel, progress: reportProgress, route: route, language: SpeechLanguage);
            preparedKey = key;
        }
        return prepared;
    }
    private void UpdatePreparationDisplay()
    {
        if (!preparationVisible) return;
        PreparationPanel.Visibility = Visibility.Visible;
        double percent = preparationTracker.Percent;
        PreparationBar.Value = percent;
        string text = preparationTracker.Complete ? "モデル準備完了：100%" : preparationTracker.Failed ? "モデル準備に失敗しました：" + preparationTracker.Description
            : $"準備工程 {percent:F0}% 完了／残り工程 {100 - percent:F0}% · 経過 {Stopwatch.GetElapsedTime(preparationStarted):m\\:ss}\n{preparationTracker.Description}";
        SetTextIfChanged(PreparationText, text);
        // Stopping progress updates alone leaves the last 100% panel on screen.
        // Hide only after every tracked model has finished; failures stay visible.
        if (preparationTracker.Complete) PreparationPanel.Visibility = Visibility.Collapsed;
        if (preparationTracker.Complete || preparationTracker.Failed) preparationVisible = false;
    }
    private Action<PreparationProgress> BeginPreparation()
    {
        long epoch = ++preparationEpoch; preparationTracker.Clear(); preparationStarted = Stopwatch.GetTimestamp(); preparationVisible = false;
        PreparationPanel.Visibility = Visibility.Collapsed;
        return p => DispatcherQueue.TryEnqueue(() =>
        {
            if (closing || epoch != preparationEpoch) return;
            preparationVisible = true; preparationTracker.Update(p); UpdatePreparationDisplay();
        });
    }
    private async Task PreloadAsync()
    {
        if (UseWindowsCaptionEngine) return;
        if (closing || captionStop is not null) return;
        root = FindRoot(); if (root.Length == 0) return;
        if (!File.Exists(Path.Combine(root, ".venv", ".locaptio-speech-v2"))) { Status("音声環境の初回準備・修復はStartから実行します。"); return; }
        bool japanese = SpeechJapanese; var route = Route is { } chosen ? TranslationPacks.Route(chosen.Source, chosen.Target, root) : null;
        string model = settings.FastTranscription && !settings.RealtimeCaptions && SpeechLanguage == "en" ? "base" : settings.SpeechModel;
        if (!File.Exists(Path.Combine(root, "models", "speech-" + model, "model.bin"))) { Status("選択モデルは未準備です。Startで自動ダウンロードします（初回のみ）。"); return; }
        if (MissingTranslationPack(root) is { } missing) { Status(missing); return; }
        try
        {
            Status("モデルを準備中…（音声の取得は開始しません）");
            await PrepareModels(japanese, model, settings.CpuOnly || settings.InferenceDevice == "cpu", route).Ready;
            if (!closing && captionStop is null) Status("モデル準備完了。Start／字幕ですぐに聞き取りを開始できます。");
        }
        catch (Exception ex) { if (!closing) Status("モデル準備失敗: " + ex.Message); }
    }
    private async void StopClick(object sender, RoutedEventArgs e)
    {
        try { await StopAllAsync(); }
        catch (Exception ex) { Status("停止処理の確認が必要です: " + ex.Message); ShowStatusDetails(pin: true); }
    }
    private async Task StopAllAsync()
    {
        if (stoppingAll) return;
        stoppingAll = true; StopButton.IsEnabled = StartButton.IsEnabled = false;
        try
        {
            // Finish cancellation before closing Windows, so recovery cannot reopen it.
            try { await Task.WhenAll(StopAsync(), StopRecordingAsync()); }
            finally
            {
                captionWindow?.Close();
                await CloseWindowsCaptionsAsync();
            }
            StatusText.Text = "停止しました。録音・Windowsライブキャプション・字幕を閉じました。";
        }
        finally { stoppingAll = false; StopButton.IsEnabled = false; StartButton.IsEnabled = !closing; UpdateCommandStates(); }
    }
    private async Task StopAsync()
    {
        StopButton.IsEnabled = false;
        transcriptClock.Stop();
        var stop = captionStop; var task = captionTask;
        if (stop is not null) await stop.CancelAsync();
        if (task is not null) await task;
        captionWindow?.Update([]);
        StopButton.IsEnabled = recordingStop is not null;
    }
    private Task CloseWindowsCaptionsAsync() => stopWindowsCaptionsForVerification is not null
        ? stopWindowsCaptionsForVerification()
        : Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify")) ? Task.CompletedTask
        : WindowsCaptionWindow.CloseCurrentAsync(CancellationToken.None);
    private void UpdateCaption(CaptionUpdate update, bool speakerRefresh = false)
    {
        if (update.Started < clearedAt || captionStop?.IsCancellationRequested != false || closing) return;
        // Remember the recognizer's own wording, then apply the user's registered spellings.
        edits.Observe(update);
        if (!string.IsNullOrEmpty(update.English)) update = update with { English = Terms.Apply(update.English) };
        if (speakerSession is { } speaker)
        {
            var match = speaker.Timeline.Find(update);
            if (match.Observed) update = update with { SpeakerId = match.Id, SpeakerConfidence = match.Confidence };
            else if (historyIds.BinarySearch(update.Id) is int index && index >= 0 && history[index].Caption.SpeakerId > 0)
                update = update with { SpeakerId = history[index].Caption.SpeakerId, SpeakerConfidence = history[index].Caption.SpeakerConfidence };
        }
        if (Environment.GetCommandLineArgs().Contains("--verify-windows-translation")) translationVerificationUpdates.Add((update, Stopwatch.GetTimestamp()));
        if (recordingStop is not null && recordingTranscript?.Observe(update) == true)
        {
            recordingTranscript.Annotate(update.Id, update.Started, edits.Original(update.Id) is { } original && original != update.English ? original : null, edits.IsEdited(update.Id));
            indexDirty = true;
        }
        transcript.Update(update); SaveButton.IsEnabled = transcript.Count > 0 && !saving; sessionDirty = true;
        if (captions.TryGetValue(update.Id, out var old) && update.Revision < old.Revision) return;
        if (!speakerRefresh) RouteAssistCaption(update);
        UpdateHistory(update);
        if (string.IsNullOrWhiteSpace(update.English)) captions.Remove(update.Id); else captions[update.Id] = update;
        while (captions.Count > settings.CaptionRows) captions.Remove(captions.Keys.First()); sttMs = update.SttMs;
        if (update.Japanese is not null) translationMs = update.TranslationMs;
        if (!update.SourceCorrected && update.AudioThrough > 0) totalMs = Stopwatch.GetElapsedTime(update.AudioThrough).TotalMilliseconds;
        captionWindow?.Update(captions.Values);
        if (Environment.GetCommandLineArgs().Contains("--verify-realtime") && !update.SourceCorrected && update.AudioThrough > 0 && !string.IsNullOrWhiteSpace(update.English)) verifiedRenderLags.Add(Stopwatch.GetElapsedTime(update.AudioThrough).TotalMilliseconds);
    }
    private async Task MonitorWindowsSpeakersAsync(SpeakerRecognitionSession session, Task worker, AudioInputSelection input, CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var source = new LoopbackSource(input);
        async Task CaptureAsync()
        {
            var capture = source.RunAsync(stop.Token);
            try { await foreach (var frame in source.Frames.ReadAllAsync(stop.Token)) session.Submit(frame); }
            finally { stop.Cancel(); try { await capture; } catch (OperationCanceledException) when (stop.IsCancellationRequested) { } }
        }
        var capturing = Task.Run(CaptureAsync);
        try { await Task.WhenAny(worker, capturing); }
        finally
        {
            stop.Cancel();
            try { await capturing; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { Status("話者識別用の音声を取得できません: " + ex.Message); }
        }
    }
    private void RefreshSpeakerAssignments()
    {
        if (speakerSession is null) return;
        foreach (var row in history.TakeLast(64).ToArray())
        {
            var match = speakerSession.Timeline.Find(row.Caption);
            if (match.Observed && match.Id != row.Caption.SpeakerId)
                UpdateCaption(row.Caption with { SpeakerId = match.Id, SpeakerConfidence = match.Confidence }, speakerRefresh: true);
        }
    }
    private static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (Descendant<T>(child) is { } nested) return nested;
        }
        return null;
    }
    private void PauseHistoryFollowing()
    {
        followLatest = false; followPasses = 0; followTimer.Stop();
        ResumeHistoryButton.Visibility = history.Count > 0 && !LatestHistoryIsVisible() ? Visibility.Visible : Visibility.Collapsed;
    }
    private void ResumeHistoryClick(object sender, RoutedEventArgs e)
    {
        followLatest = true; ResumeHistoryButton.Visibility = Visibility.Collapsed;
        followPasses = 3; followTimer.Start();
    }
    private void CaptionListLoaded(object sender, RoutedEventArgs e)
    {
        if (historyScroll is not null) return;
        historyScroll = Descendant<ScrollViewer>(CaptionList);
        if (historyScroll is null) return;
        // Stop pending follow passes during input; decide from the settled viewport.
        void BeginScroll()
        {
            followLatest = false; followPasses = 0; followTimer.Stop();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateHistoryFollowingFromViewport);
        }
        CaptionList.AddHandler(UIElement.PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => BeginScroll()), true);
        CaptionList.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler((_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.End) { ResumeHistoryClick(this, new RoutedEventArgs()); args.Handled = true; }
            else if (args.Key is Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Down or Windows.System.VirtualKey.PageUp or Windows.System.VirtualKey.PageDown or Windows.System.VirtualKey.Home or Windows.System.VirtualKey.Space) BeginScroll();
        }), true);
        historyScroll.DirectManipulationStarted += (_, _) => BeginScroll();
        historyScroll.ViewChanged += (_, args) =>
        {
            if (!args.IsIntermediate && !draggingText && followPasses == 0) UpdateHistoryFollowingFromViewport();
        };
        void ConnectScrollBars(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Microsoft.UI.Xaml.Controls.Primitives.ScrollBar bar && bar.Orientation == Orientation.Vertical)
                    bar.Scroll += (_, _) => BeginScroll();
                ConnectScrollBars(child);
            }
        }
        ConnectScrollBars(historyScroll);
    }
    private void UpdateHistoryFollowingFromViewport()
    {
        if (historyScroll is null || draggingText) return;
        bool latestVisible = LatestHistoryIsVisible();
        followLatest = latestVisible && textSelection is not { IsEmpty: false };
        ResumeHistoryButton.Visibility = latestVisible || history.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    private bool LatestHistoryIsVisible()
    {
        if (historyScroll is null) return true;
        bool latestVisible = history.Count == 0;
        if (history.Count > 0 && CaptionList.ContainerFromIndex(history.Count - 1) is ListViewItem item)
        {
            var top = item.TransformToVisual(historyScroll).TransformPoint(new Windows.Foundation.Point());
            latestVisible = top.Y < historyScroll.ViewportHeight && top.Y + item.ActualHeight > 0;
        }
        return latestVisible;
    }
    private void FollowHistory(object? sender, object e)
    {
        if (!followLatest || historyScroll is null || closing || followPasses <= 0) { followTimer.Stop(); return; }
        // The first pass realizes the last row; subsequent passes use its actual
        // measured height instead of the virtualization panel's estimate.
        if (followPasses == 3 && history.Count > 0 && CaptionList.ContainerFromIndex(history.Count - 1) is null) CaptionList.ScrollIntoView(history[^1]);
        else if (historyScroll.ScrollableHeight - historyScroll.VerticalOffset > 1) historyScroll.ChangeView(null, historyScroll.ScrollableHeight, null, true);
        if (--followPasses == 0) followTimer.Stop();
    }
    private void UpdateHistory(CaptionUpdate update)
    {
        int index = historyIds.BinarySearch(update.Id);
        if (index >= 0)
        {
            if (history[index].Caption.Revision > update.Revision) return;
            if (HistoryRowHasSelection(index))
            {
                // Recognition/correction continues, but do not replace selected
                // text until the user clears the selection or scrolls it away.
                if (!selectedRowUpdates.TryGetValue(update.Id, out var pending) || pending.Revision <= update.Revision)
                    selectedRowUpdates[update.Id] = update;
                return;
            }
            if (string.IsNullOrWhiteSpace(update.English)) { history.RemoveAt(index); historyIds.RemoveAt(index); }
            else
            {
                if (!history[index].Update(update)) return;
                if (CaptionList.ContainerFromIndex(index) is ListViewItem item && item.ContentTemplateRoot is Grid row)
                    StyleHistoryRow(row, update);
            }
        }
        else if (!string.IsNullOrWhiteSpace(update.English))
        {
            index = ~index; historyIds.Insert(index, update.Id); history.Insert(index, new(update));
        }
        if (followLatest) { followPasses = 3; followTimer.Start(); }
    }
    private bool HistoryRowHasSelection(int index) => textSelection?.Contains(history[index].Id) == true
        || CaptionList.ContainerFromIndex(index) is ListViewItem item
        && item.ContentTemplateRoot is Grid row && row.Children.OfType<TextBlock>().Any(text => text.SelectedText.Length > 0);
    private void CaptionSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock text && text.SelectedText.Length > 0) PauseHistoryFollowing();
        else DispatcherQueue.TryEnqueue(FlushSelectedRowUpdates);
    }
    private void CaptionTextUnloaded(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(FlushSelectedRowUpdates);
    private void FlushSelectedRowUpdates()
    {
        if (closing) return;
        foreach (var (id, update) in selectedRowUpdates.ToArray())
        {
            int index = historyIds.BinarySearch(id);
            if (index >= 0 && HistoryRowHasSelection(index)) continue;
            selectedRowUpdates.Remove(id);
            if (index >= 0) UpdateHistory(update);
        }
    }
    private void CaptionContainerChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!args.InRecycleQueue && args.Item is CaptionHistoryEntry entry && args.ItemContainer.ContentTemplateRoot is Grid row)
            StyleHistoryRow(row, entry.Caption);
    }
    private void StyleHistoryRow(Grid row, CaptionUpdate caption)
    {
        // "Transcription only": a reviewed recording without a translation, or the current mode without a target.
        bool japanese = playbackDocument is not null && captionStop is null ? string.IsNullOrWhiteSpace(caption.Japanese) : TranscriptionOnly;
        var look = mainView;
        row.Margin = new Thickness(0, 0, 0, look.CaptionLineGap);
        row.ColumnDefinitions[0].Width = japanese || settings.English ? new(1, GridUnitType.Star) : new(0);
        row.ColumnDefinitions[1].Width = !japanese && settings.Japanese ? new(1, GridUnitType.Star) : new(0);
        var en = (TextBlock)row.Children[0]; var ja = (TextBlock)row.Children[1];
        if (en.ContextFlyout != transcriptSelectionMenu) en.ContextFlyout = transcriptSelectionMenu;
        if (ja.ContextFlyout != transcriptSelectionMenu) ja.ContextFlyout = transcriptSelectionMenu;
        en.SelectionFlyout = ja.SelectionFlyout = null;
        en.Opacity = ja.Opacity = settings.TextOpacity;
        en.FontSize = ja.FontSize = settings.FontSize;
        en.LineHeight = ja.LineHeight = settings.FontSize * look.CaptionLineHeight;
        en.LineStackingStrategy = ja.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        en.Visibility = japanese || settings.English ? Visibility.Visible : Visibility.Collapsed;
        ja.Visibility = !japanese && settings.Japanese ? Visibility.Visible : Visibility.Collapsed;
        en.Foreground = !settings.CaptionCorrectedSameColor && caption.SourceCorrected ? CaptionWindow.CorrectedBrush(settings) : CaptionWindow.RoleBrush(look, japanese, false);
        ja.Foreground = !settings.CaptionCorrectedSameColor && (caption.SourceCorrected || caption.TranslationRefined) ? CaptionWindow.CorrectedBrush(settings) : CaptionWindow.OrdinaryBrush(look, true);
        if (settings.SpeakerDiarization && caption.SpeakerId > 0) en.Foreground = ja.Foreground = CaptionWindow.SpeakerBrush(settings, caption.SpeakerId);
        ToolTipService.SetToolTip(en, caption.SpeakerId > 0 ? $"話者{caption.SpeakerId}（音声から推定）" : caption.SourceCorrected ? "高精度モデルまたはAIで更新した文字起こし" : null);
        ToolTipService.SetToolTip(ja, caption.TranslationRefined ? "ローカルLLMによる翻訳" : null);
        StyleRowMarks(row, caption);
        ApplyTextSelection(row);
    }
    private Grid[] RealizedCaptionRows => CaptionList.ItemsPanelRoot is Panel panel
        ? panel.Children.OfType<ListViewItem>().Select(c => c.ContentTemplateRoot).OfType<Grid>().ToArray() : [];
    private void RenderCaptions()
    {
        bool review = reviewingRecording && captionStop is null && playbackDocument is not null;
        bool japanese = review ? !playbackDocument!.Phrases.Any(p => p.Language != "ja" || !string.IsNullOrWhiteSpace(p.Translation)) : TranscriptionOnly;
        var headerRoute = Route;
        EnglishHeader.Text = review ? "文字起こし" : SpeechLanguage == "en" ? "English" : LanguageName(SpeechLanguage);
        JapaneseHeader.Text = review ? "翻訳" : headerRoute is { } target ? LanguageName(target.Target) : "";
        Header.ColumnDefinitions[0].Width = japanese || settings.English ? new(1, GridUnitType.Star) : new(0);
        Header.ColumnDefinitions[1].Width = !japanese && settings.Japanese ? new(1, GridUnitType.Star) : new(0);
        EnglishHeader.Visibility = japanese || settings.English ? Visibility.Visible : Visibility.Collapsed;
        JapaneseHeader.Visibility = !japanese && settings.Japanese ? Visibility.Visible : Visibility.Collapsed;
        // Appearance changes touch only realized rows, not the full session history.
        foreach (var row in RealizedCaptionRows)
            if (row.DataContext is CaptionHistoryEntry entry) StyleHistoryRow(row, entry.Caption);
        Header.Visibility = Visibility.Visible;
        if (PlaybackCaptions) UpdatePlaybackCaptions(true); else captionWindow?.Update(captions.Values);
    }
    private void ClearCaptions()
    {
        transcriptClock.Reset(captionStop is { IsCancellationRequested: false });
        textSelection = null; releasedSelectionText = ""; draggingText = false; selectionScrollTimer.Stop();
        resetAssist?.Invoke();
        ownLines.Clear(); SaveOwn.IsEnabled = false; OwnText.Text = lastPlayback = "";
        clearedAt = Stopwatch.GetTimestamp(); captions.Clear(); transcript.Clear(); selectedRowUpdates.Clear(); ClearTranscriptTools();
        followTimer.Stop(); followPasses = 0; history.Clear(); historyIds.Clear(); followLatest = true; ResumeHistoryButton.Visibility = Visibility.Collapsed;
        RenderCaptions(); SaveButton.IsEnabled = false;
    }
    private void CaptionClick(object sender, RoutedEventArgs e)
    {
        if (closing) return;
        if (captionWindow is not null) { captionWindow.Close(); return; }
        // Replaying a saved recording: captions follow playback, and the main window stays open for its controls.
        bool replay = reviewingRecording && playbackDocument is not null && captionStop is null && recordingStop is null;
        captionWindow = new CaptionWindow(settings) { Playback = replay };
        captionWindow.Closed += (_, _) => { captionWindow = null; if (!closing) { CaptionButtonText.Text = "字幕"; RenderCaptions(); ((OverlappedPresenter)AppWindow.Presenter).Restore(); Activate(); } };
        CaptionButtonText.Text = "字幕を閉じる"; captionWindow.Activate(); playbackCaptionIndex = -2; RenderCaptions(); captionWindow.HideIfIdle();
        if (replay) { Status("録音の再生位置に合わせて字幕を表示します。「再生」を押すか、文章をクリックしてください。"); return; }
        if (AssistPane.Visibility != Visibility.Visible) ((OverlappedPresenter)AppWindow.Presenter).Minimize();
        if (captionStop is null && !Environment.GetCommandLineArgs().Any(a => a.StartsWith("--verify"))) _ = StartAsync();
    }
    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (saving || transcript.Count == 0 || dialogOpen) return;
        dialogOpen = true;
        try { await SaveTranscriptFileAsync(); }
        finally { dialogOpen = false; }
    }
    private async Task<bool> SaveTranscriptFileAsync()
    {
        try
        {
            bool japanese = TranscriptionOnly;
            ContentDialogResult result = ContentDialogResult.Secondary;
            if (!japanese)
            {
                var choice = new ContentDialog { XamlRoot = Root.XamlRoot, Title = "保存するテキスト", PrimaryButtonText = $"{LanguageName(SpeechLanguage)}と{LanguageName(Route?.Target ?? "ja")}", SecondaryButtonText = $"{LanguageName(SpeechLanguage)}のみ", CloseButtonText = "キャンセル", RequestedTheme = ElementTheme.Dark };
                result = await choice.ShowAsync(); if (result == ContentDialogResult.None) return false;
            }
            var file = await MakeSavePicker("文字起こしを保存", ".txt", settings.TextSaveDirectory).PickSaveFileAsync(); if (file is null || closing) return false;
            string text = ExportTranscriptForSave(result == ContentDialogResult.Primary); saving = true; SaveButton.IsEnabled = false;
            saveTask = File.WriteAllTextAsync(file.Path, text, new UTF8Encoding(true)); await saveTask; StatusText.Text = "テキストを保存しました: " + file.Path;
            return true;
        }
        catch (Exception ex) { StatusText.Text = "保存に失敗しました: " + ex.Message; return false; }
        finally { saving = false; SaveButton.IsEnabled = transcript.Count > 0; }
    }
    private Func<string, Task<bool>>? confirmReplacementForVerification;
    private async Task<bool> ConfirmTranscriptReplacementAsync(string reason)
    {
        if (confirmReplacementForVerification is not null) return await confirmReplacementForVerification(reason);
        if (history.Count == 0) return true;
        bool previousDialog = dialogOpen; dialogOpen = true;
        try
        {
            var confirmation = new ContentDialog
            {
                XamlRoot = Root.XamlRoot, Title = "現在のテキストを保存しますか？",
                Content = reason + " 表示中のテキストは置き換わります。保存済みのファイルは削除しません。",
                PrimaryButtonText = "保存して続行", SecondaryButtonText = "保存せず続行", CloseButtonText = "キャンセル",
                DefaultButton = ContentDialogButton.Close, RequestedTheme = ElementTheme.Dark
            };
            var result = await confirmation.ShowAsync();
            if (result == ContentDialogResult.None || closing) return false;
            return result == ContentDialogResult.Secondary || await SaveTranscriptFileAsync();
        }
        finally { dialogOpen = previousDialog; }
    }
    private string ExportTranscriptForSave(bool includeJapanese) => TranscriptExport.Format(
        transcript.Export(includeJapanese) + BookmarkExport(), transcript.Count, DateTimeOffset.Now, transcriptClock.Elapsed,
        settings.ExportSavedAt, settings.ExportDuration, settings.ExportLineCount);
    private FileSavePicker MakeSavePicker(string title, string extension, string directory)
    {
        var picker = new FileSavePicker(AppWindow.Id) { Title = title, SuggestedFileName = extension == ".txt" ? TranscriptExport.FileName(settings.TextFileNamePattern, DateTimeOffset.Now) : DateTime.Now.ToString("yyyyMMdd") + "_" + extension };
        picker.FileTypeChoices.Add(extension == ".txt" ? "テキスト" : extension.TrimStart('.').ToUpperInvariant() + "音声", new List<string> { extension });
        if (Directory.Exists(directory)) picker.SuggestedFolder = directory; return picker;
    }
    private void SetRecordingChecked(bool value)
    {
        updatingRecordToggle = true; RecordToggle.IsChecked = value; updatingRecordToggle = false;
    }
    private void CopyTranscriptClick(object sender, RoutedEventArgs e)
    {
        string text = transcript.Export(!TranscriptionOnly);
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            StatusText.Text = "全文をコピーしました。";
        }
        catch (Exception ex) { StatusText.Text = "コピーできません: " + ex.Message; ShowStatusDetails(pin: true); }
    }
    private Func<Task<bool>>? confirmNewRecordingForVerification;
    private async Task<bool> ConfirmNewRecordingAsync(string action = "新規録音")
    {
        continuation = null;
        // A saved recording is open: it can be continued in the same file instead of a new one.
        string? continuable = ContinuableRecording(action == "新規録画");
        if (continuable is not null && continueRecordingForVerification is not null)
        {
            if (continueRecordingForVerification()) { keepExistingText = true; BeginContinuation(continuable); return true; }
            continuable = null;
        }
        if (history.Count == 0 && continuable is null) { keepExistingText = false; return true; }
        if (confirmNewRecordingForVerification is not null) { keepExistingText = settings.ExistingTextOnRecording == "keep"; return await confirmNewRecordingForVerification(); }
        return await ChooseExistingTextAsync(action, continuable);
    }
    private async void RecordChanged(object sender, RoutedEventArgs e)
    {
        if (updatingRecordToggle || closing || !initialized) return;
        if (RecordToggle.IsChecked != true) { await StopAllAsync(); return; }
        if (CaptureBusy || VideoRecording) { SetRecordingChecked(recordingStop != null && !VideoRecording); return; }
        dialogOpen = true;
        RecordToggle.IsEnabled = false; StartButton.IsEnabled = false; ModeSelector.IsEnabled = false; AudioSelector.IsEnabled = false;
        try
        {
            bool confirmedExistingText = history.Count > 0;
            if (!await ConfirmNewRecordingAsync() || closing) { SetRecordingChecked(false); return; }
            if (continuation is { } continued)
            {
                // The new part records next to the recording and is appended to it when recording stops.
                bool keepConnection = windowsSession is not null && captionStop is { IsCancellationRequested: false };
                if (UseWindowsCaptionEngine && captionsForVerification is null)
                {
                    WindowsOperationText.Visibility = Visibility.Visible;
                    try { await new WindowsCaptionWindow().EnsureStartedAsync(captionStop?.Token ?? CancellationToken.None); }
                    finally { WindowsOperationText.Visibility = Visibility.Collapsed; }
                }
                if (!keepConnection) await StopAsync();
                PrepareTextForNewRecording();
                StartRecording(continued.Part);
                if (!keepConnection) await StartAsync(allowRecordingDialog: true);
                SessionTitle.Text = "続きを録音中：" + Path.GetFileName(Path.GetDirectoryName(continued.Target)) + " / " + Path.GetFileName(continued.Target);
                return;
            }
            string directory = string.IsNullOrWhiteSpace(settings.RecordingSaveDirectory)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Locaptio")
                : settings.RecordingSaveDirectory;
            Directory.CreateDirectory(directory);
            string? path;
            if (recordingFilePickerForVerification is not null) path = await recordingFilePickerForVerification();
            else
            {
                var file = await MakeSavePicker("新規録音：名前を指定（専用フォルダーを作成）", "." + settings.RecordingFormat, directory).PickSaveFileAsync();
                path = file?.Path;
            }
            if (string.IsNullOrWhiteSpace(path) || closing) { SetRecordingChecked(false); return; }
            // Speech can arrive while the filename picker is open. Do not clear
            // those new words unless the user has also approved clearing text.
            if (!confirmedExistingText && !await ConfirmNewRecordingAsync()) { SetRecordingChecked(false); return; }
            bool keepWindowsConnection = windowsSession is not null && captionStop is { IsCancellationRequested: false };
            if (UseWindowsCaptionEngine && captionsForVerification is null)
            {
                WindowsOperationText.Visibility = Visibility.Visible;
                try { await new WindowsCaptionWindow().EnsureStartedAsync(captionStop?.Token ?? CancellationToken.None); }
                finally { WindowsOperationText.Visibility = Visibility.Collapsed; }
            }
            if (!keepWindowsConnection) await StopAsync();
            string saveDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            path = RecordingLibrary.CreateSessionPath(path);
            PrepareTextForNewRecording();
            settings.RecordingSaveDirectory = saveDirectory; settings.Save();
            StartRecording(path);
            if (!keepWindowsConnection) await StartAsync(allowRecordingDialog: true);
            if (keepWindowsConnection) SessionTitle.Text = "新規録音中：" + Path.GetFileName(Path.GetDirectoryName(path));
        }
        catch (Exception ex) { if (recordingStop is null) continuation = null; SetRecordingChecked(recordingStop is not null); StatusText.Text = "録音を開始できません: " + ex.Message; ShowStatusDetails(pin: true); }
        finally
        {
            dialogOpen = false; RecordToggle.IsEnabled = !closing;
            StartButton.IsEnabled = !closing && captionStop is null;
            ModeSelector.IsEnabled = AudioSelector.IsEnabled = !closing && !inputChanging && !modeChanging;
        }
    }
    // Windows captions use their own PC/microphone capture, never our mixed PCM stream.
    private bool UseWindowsCaptionEngine => settings.SpeechEngine == "windows-live" && WindowsCaptionInputPolicy.Supported(SelectedAudio());
    private static bool ReadDefaultMicrophoneLevel()
    {
        using var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator();
        using var microphone = devices.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Multimedia);
        return microphone.AudioMeterInformation.MasterPeakValue >= .004f;
    }
    private AudioInputSelection SelectedAudio() => new(settings.AudioInputKind, settings.AudioDeviceId, settings.AudioProcessId, settings.AudioProcessStarted);
    private void WindowsEngineClick(object sender, RoutedEventArgs e)
    {
        // 録音や文字起こしの途中で入力経路を切り替えない。
        if (captionStop != null || recordingStop != null || inputChanging || modeChanging || settingsWindow != null)
        {
            WindowsEngineMenu.IsChecked = settings.SpeechEngine == "windows-live";
            return;
        }
        settings.SpeechEngine = WindowsEngineMenu.IsChecked ? "windows-live" : "whisper";
        RefreshAudioInputs();
        ApplySettings();
        settings.Save();
        Status(WindowsEngineMenu.IsChecked ? "Windows ライブキャプション連携を選択しました" : "Whisper を選択しました");
    }

    private void RefreshAudioInputs()
    {
        refreshingAudio = true;
        try
        {
            bool windows = settings.SpeechEngine == "windows-live";
            WindowsEngineMenu.IsChecked = windows;
            if (windows)
            {
                var normalized = WindowsCaptionInputPolicy.Normalize(SelectedAudio());
                settings.AudioInputKind = normalized.Kind; settings.AudioDeviceId = ""; settings.AudioProcessId = 0; settings.AudioProcessStarted = 0;
            }
            var choices = windows ? WindowsCaptionInputPolicy.Choices(outputLevelsForVerification?.Invoke() ?? OutputRouting.Read()) : AudioInputCatalog.List(); var selection = SelectedAudio();
            var selected = choices.FirstOrDefault(c => c.Selection == selection);
            if (selected is null) { selected = new("前回の入力（再選択が必要）", selection); choices.Add(selected); }
            AudioSelector.ItemsSource = choices; AudioSelector.SelectedItem = selected;
        }
        catch (Exception ex) { StatusText.Text = "音声入力を一覧できません: " + ex.Message; }
        finally { refreshingAudio = false; }
    }
    private void AudioMenuOpened(object? sender, EventArgs e) { if (!inputChanging) RefreshAudioInputs(); }
    private async void AudioChanged(object? sender, EventArgs e)
    {
        if (!initialized || refreshingAudio || inputChanging || closing || AudioSelector.SelectedItem is not AudioInputChoice choice || choice.Selection == SelectedAudio()) return;
        if (choice.Selection.Kind == WindowsCaptionInputPolicy.SwitchOutput) { SwitchDefaultOutput(choice); return; }
        inputChanging = true; AudioSelector.IsEnabled = false; ModeSelector.IsEnabled = false; StartButton.IsEnabled = false; RecordToggle.IsEnabled = false;
        // A video keeps recording its own audio; only an audio recording is split by an input change.
        bool restart = captionStop is not null, recording = recordingStop is not null && videoChoice is null;
        string recordingFolder = Path.GetDirectoryName(recordingPath) ?? settings.RecordingSaveDirectory;
        try
        {
            if (windowsSession is { } existing && assistInput != AssistInput.Separate && AssistPane.Visibility != Visibility.Visible && settings.SpeechEngine == "windows-live" && WindowsCaptionInputPolicy.Supported(choice.Selection))
            {
                int? originalBridge = existing.BridgeProcessId; int languageChecks = existing.LanguageChecks;
                if (recording) await StopRecordingAsync();
                assistInput = choice.Selection.Kind == "mixed" ? AssistInput.Mixed : AssistInput.Playback;
                lastPlayback = "";
                await existing.SetMicrophoneAsync(choice.Selection.Kind == "mixed");
                settings.AudioInputKind = choice.Selection.Kind; settings.AudioDeviceId = "";
                settings.AudioProcessId = 0; settings.AudioProcessStarted = 0; settings.Save();
                if (recording)
                {
                    existing.ResetTranscript();
                    StartRecording(Path.Combine(recordingFolder, $"Locaptio-{DateTime.Now:yyyyMMdd-HHmmss-fff}.{settings.RecordingFormat}"));
                }
                StatusText.Text = "音声入力を切り替えました。字幕の接続・言語・履歴は維持しています。";
                if (Environment.GetCommandLineArgs().Contains("--verify-windows-input-view"))
                    File.AppendAllText(Path.Combine(root,"artifacts","windows-input-live-verification.txt"), $"mic={choice.Selection.Kind == "mixed"}; sameBridge={originalBridge == existing.BridgeProcessId}; languageChecksBefore={languageChecks}; after={existing.LanguageChecks}\n");
                return;
            }
            prepared?.Dispose(); prepared = null;
            await Task.WhenAll(StopAsync(), recording ? StopRecordingAsync() : Task.CompletedTask);
            settings.AudioInputKind = choice.Selection.Kind; settings.AudioDeviceId = choice.Selection.DeviceId;
            settings.AudioProcessId = choice.Selection.ProcessId; settings.AudioProcessStarted = choice.Selection.ProcessStarted;
            settings.Save();
            if (recording) StartRecording(Path.Combine(recordingFolder, $"Locaptio-{DateTime.Now:yyyyMMdd-HHmmss-fff}.{settings.RecordingFormat}"));
            if (restart) await StartAsync(); else StatusText.Text = "音声入力を切り替えました。";
        }
        catch (Exception ex) { StatusText.Text = "音声入力を切り替えられません: " + ex.Message; }
        finally { inputChanging = false; AudioSelector.IsEnabled = true; ModeSelector.IsEnabled = true; RecordToggle.IsEnabled = true; StartButton.IsEnabled = captionStop is null; }
    }
    private void StartRecording(string path)
    {
        recordingStop = new(); recordingPath = path; recordingStarted = Stopwatch.GetTimestamp();
        BeginRecordingIndex(path);
        SetRecordingChecked(true); RecordToggleText.Text = "録音中"; SessionTitle.Text = "新規録音中：" + Path.GetFileName(Path.GetDirectoryName(path)); StopButton.IsEnabled = true; RecordingText.Text = path; RecordingIndicator.Visibility = Visibility.Visible; UpdateDiagnostics(); recordingTask = RecordAsync(path, recordingStop.Token);
        BeginLiveContentCheck(path);
        liveSummaryDismissed = false; SyncLiveSummaryPane(); PrepareAiInBackground();
    }
    private async Task RecordAsync(string path, CancellationToken token)
    {
        var recorder = new AudioRecording(SelectedAudio()); recorder.Status += Status;
        MarkRecordingInProgress(path);
        try { await Task.Run(() => recorder.RunAsync(path, token)); StatusText.Text = "録音を保存しました: " + path; }
        catch (Exception ex) { StatusText.Text = "録音に失敗しました: " + ex.Message; ShowStatusDetails(pin: true); }
        finally
        {
            finalizingRecording = true;
            RecordToggle.IsEnabled = VideoToggle.IsEnabled = false;
            recordingStop?.Dispose(); recordingStop = null;
            try { SyncLiveSummaryPane(); await FinishRecordingIndexAsync(path); }
            catch (Exception ex) { Status("録音の保存処理を完了できませんでした：" + ex.Message); ShowStatusDetails(pin: true); }
            finally { ClearRecordingInProgress(); ResetCaptureControls(); }
        }
    }
    private async Task StopRecordingAsync()
    {
        var stop = recordingStop; var task = recordingTask;
        try
        {
            if (stop is not null) await stop.CancelAsync();
            if (task is not null) await task;
        }
        finally
        {
            if (recordingTask == task) recordingTask = null;
            UpdateCommandStates();
        }
    }
    private void UpdateDiagnostics()
    {
        // A video recording's clock excludes paused time and starts when the first frame is written.
        if (recordingStop is not null) SetTextIfChanged(RecordingClock, videoChoice is not null && recordingTranscript is not null
            ? TimeSpan.FromSeconds(recordingTranscript.Offset(Stopwatch.GetTimestamp())).ToString(@"hh\:mm\:ss") : $"{Stopwatch.GetElapsedTime(recordingStarted):hh\\:mm\\:ss}");
        if (speech is not null)
        {
            string backend = $"Speech: {speech.Backend} · Model: {(speech.Model == "—" ? activeSpeechModel : speech.Model)}" + (translation is not null ? $" · Translate: {translation.Backend}" : " · 日本語文字起こし");
            if (accurateSpeech is not null) backend += " · 高精度更新: " + accurateSpeech.Model + " / " + accurateSpeech.Backend;
            backend += settings.CorrectTranscriptWithAi ? " · AI補正: ON" : " · AI補正: OFF";
            if (llm is not null) backend += " · ローカルAI: " + (llmReady?.IsFaulted == true ? "準備失敗" : llm.Backend);
            if (assistInput == AssistInput.Separate) backend += " · PCとマイクを分離";
            else if (settings.AudioInputKind == "mixed") backend += " · PC＋マイク同時入力（Whisper）";
            SetTextIfChanged(BackendText, backend);
        }
        if (!settings.Diagnostics) return;
        if (UseWindowsCaptionEngine && assistInput != AssistInput.Separate) { SetTextIfChanged(MetricsText, "認識はWindows側で実行・連携間隔100ms（音声認識自体の遅延は測定不可）"); return; }
        SetTextIfChanged(MetricsText, $"Audio: {pipeline?.BufferedAudioMs ?? 0}ms · dropped: {pipeline?.DroppedAudio ?? 0} · STT: {sttMs:F0}ms · Translate: {translationMs:F0}ms · 速報の遅延（最新音声から）: {totalMs:F0}ms\nEP: {translation?.AvailableProviders ?? "—"}");
    }
    private static void SetTextIfChanged(TextBlock block, string value) { if (block.Text != value) block.Text = value; }
    private void ApplyMainTextOpacity(DependencyObject parent)
    {
        if (parent is TextBlock text) text.Opacity = settings.TextOpacity;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) ApplyMainTextOpacity(VisualTreeHelper.GetChild(parent, i));
    }
    private void ApplySettings()
    {
        if (settings.SpeakerColors is not { Length: 8 }) settings.SpeakerColors = new Settings().SpeakerColors;
        // One switch for the local AI: 「AI補正」 also turns on the context translation (they share one model).
        settings.UseLocalLlm = settings.CorrectTranscriptWithAi;
        AiCorrectionToggle.IsChecked = settings.CorrectTranscriptWithAi; SpeakerMenuItem.IsChecked = settings.SpeakerDiarization; LiveSummaryMenuItem.IsChecked = settings.LiveSummary; LiveSummaryToggle.IsChecked = settings.LiveSummary;
        if (settingsCorrectionToggle is not null) settingsCorrectionToggle.IsChecked = settings.CorrectTranscriptWithAi;
        settings.CaptionLineGap = Math.Clamp(settings.CaptionLineGap, 0, 30);
        settings.CaptionLineHeight = Math.Clamp(settings.CaptionLineHeight, 1.05, 1.8);
        settings.CaptionMode = CaptionModes.Normalize(settings.CaptionMode, settings.EnglishTranslationTarget, settings.JapaneseTranslationTarget);
        if (TranslationPacks.Languages.All(l => l.Code != settings.EnglishTranslationTarget) || settings.EnglishTranslationTarget == "en") settings.EnglishTranslationTarget = "ja";
        if (TranslationPacks.Languages.All(l => l.Code != settings.JapaneseTranslationTarget) || settings.JapaneseTranslationTarget == "ja") settings.JapaneseTranslationTarget = "en";
        if (initialized) RefreshModeLabels();
        if (settings.SpeechModel is not ("tiny" or "base" or "small" or "medium" or "large-v3-turbo")) settings.SpeechModel = "large-v3-turbo";
        if (settings.InferenceDevice is not ("gpu" or "cuda" or "npu" or "cpu")) settings.InferenceDevice = "gpu";
        if (settings.CaptionLayout is not ("english-top" or "japanese-top" or "side-by-side")) settings.CaptionLayout = "english-top";
        if (settings.CaptionPalette is not ("white-cyan" or "yellow-white" or "white-yellow" or "white" or "cyan-white" or "custom")) settings.CaptionPalette = "white-cyan";
        if (settings.CaptionBackground is not ("dark" or "black" or "light" or "live")) settings.CaptionBackground = "live";
        if (settings.MainBackground is not ("dark" or "black" or "light" or "live")) settings.MainBackground = "live";
        if (Array.IndexOf(TranslationPalettes, settings.MainPalette) < 0) settings.MainPalette = "white-cyan";
        settings.MainLineGap = Math.Clamp(settings.MainLineGap, 0, 30); settings.MainLineHeight = Math.Clamp(settings.MainLineHeight, 1.05, 1.8);
        if (settings.CaptionAlignment is not ("left" or "center" or "right")) settings.CaptionAlignment = "center";
        settings.CaptionEnglishSize = Math.Clamp(settings.CaptionEnglishSize, 14, 64); settings.CaptionJapaneseSize = Math.Clamp(settings.CaptionJapaneseSize, 14, 64);
        settings.CaptionHideSeconds = Math.Clamp(settings.CaptionHideSeconds, 1, 20); settings.CaptionOpacity = Math.Clamp(settings.CaptionOpacity, 0, 1); settings.CaptionTextOpacity = Math.Clamp(settings.CaptionTextOpacity, 0, 1); settings.CaptionRows = Math.Clamp(settings.CaptionRows, 1, 10); settings.CaptionMaxLines = Math.Clamp(settings.CaptionMaxLines, 1, 20); settings.WindowsCaptionRestartSeconds = Math.Clamp(settings.WindowsCaptionRestartSeconds, 10, 1800);
        if (settings.RecordingFormat is not ("wav" or "mp3" or "m4a")) settings.RecordingFormat = "wav";
        if (settings.ContentCheck is not ("during" or "after" or "off")) settings.ContentCheck = "during";
        if (settings.ExistingTextOnRecording is not ("ask" or "keep" or "clear")) settings.ExistingTextOnRecording = "ask";
        if (Array.IndexOf(QualityKeys, settings.VideoQuality) < 0) settings.VideoQuality = "best";
        if (Array.IndexOf(CountdownChoices, settings.VideoCountdownSeconds) < 0) settings.VideoCountdownSeconds = 3;
        if (settings.MenuBarTheme is not ("white" or "matching")) settings.MenuBarTheme = "white";
        mainView = settings.MainView();
        Root.Background = CaptionWindow.BackgroundBrush(mainView, settings.BackgroundOpacity);
        WindowAppearance.SetTheme(Root, mainView.CaptionBackground == "light" ? ElementTheme.Light : ElementTheme.Dark);
        if (settingsWindow?.Content is Grid settingsRoot) { settingsRoot.Background = CaptionWindow.SurfaceBrush(mainView); WindowAppearance.SetTheme(settingsRoot, Root.RequestedTheme); }
        SummaryPane.Background = CaptionWindow.SurfaceBrush(mainView);
        if (summaryWindow?.Content is Grid summaryHost) summaryHost.Background = CaptionWindow.SurfaceBrush(mainView);
        if (string.IsNullOrWhiteSpace(settings.BookmarkLabels)) settings.BookmarkLabels = new Settings().BookmarkLabels;
        RefreshBookmarkLabels();
        bool matchingMenu = settings.MenuBarTheme == "matching";
        WindowAppearance.SetTheme(HeaderMenu, matchingMenu ? Root.RequestedTheme : ElementTheme.Light);
        HeaderMenu.Background = matchingMenu ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 245, 247, 250));
        settings.FontSize = Math.Clamp(settings.FontSize, 14, 40); settings.BackgroundOpacity = Math.Clamp(settings.BackgroundOpacity, 0, 1); settings.TextOpacity = Math.Clamp(settings.TextOpacity, 0, 1);
        if (!settings.English && !settings.Japanese) settings.Japanese = true;
        WindowAppearance.SetOpacity(hwnd, 1); ApplyMainTextOpacity(Root); WindowAppearance.SetBorder(hwnd, settings.CaptionBorderColor);
        MetricsText.Visibility = settings.Diagnostics ? Visibility.Visible : Visibility.Collapsed;
        while (captions.Count > settings.CaptionRows) captions.Remove(captions.Keys.First()); RenderCaptions();
        // The caption window redraws only when its text changes; a new look must show at once. A slider drag calls
        // this many times a second, so the redraw runs once per UI turn and the file is written after a short pause.
        if (!captionRedrawQueued && captionWindow is not null)
        {
            captionRedrawQueued = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => { captionRedrawQueued = false; if (!closing) captionWindow?.ApplyAppearance(); });
        }
        settingsSaveTimer.Stop(); settingsSaveTimer.Start();
    }
    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        if (closing) return;
        if (settingsWindow is not null)
        {
            var presenter = (OverlappedPresenter)settingsWindow.AppWindow.Presenter;
            if (presenter.State == OverlappedPresenterState.Minimized) presenter.Restore();
            settingsWindow.Activate(); return;
        }
        try
        {
            var window = new Window { Title = "Locaptio — 設定" };
            settingsWindow = window;
            window.Closed += (_, _) => { settingsWindow = null; settingsNavigation = null; settingsCorrectionToggle = null; };
            // WinUI overlays its vertical scrollbar on the viewport; reserve a gutter inside the content.
            var sections = new StackPanel { Spacing = 10, Padding = new Thickness(0, 0, 32, 0) };
            StackPanel content = null!;
            void Section(string title, string description)
            {
                content = new StackPanel { Spacing = 12, Padding = new Thickness(4, 8, 4, 12) };
                content.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
                var group = new StackPanel { Tag = title, Spacing = 16, Visibility = Visibility.Collapsed };
                group.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                group.Children.Add(content);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(group, title);
                sections.Children.Add(group);
            }
            Section("本体の表示", "メニューバー、文字サイズ、背景・文字の透明度を変更します。");
            content.Children.Add(new TextBlock { Text = "メニューバーの色" });
            var menuTheme = new DownwardSelector
            {
                OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = new[] { "白", "字幕画面と同じ背景色" }, SelectedIndex = settings.MenuBarTheme == "matching" ? 1 : 0
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(menuTheme, "メニューバーの色");
            menuTheme.SelectionChanged += (_, _) => { settings.MenuBarTheme = menuTheme.SelectedIndex == 1 ? "matching" : "white"; ApplySettings(); };
            content.Children.Add(menuTheme);
            void Slider(string label, double min, double max, double value, Action<double> set)
            {
                var caption = new TextBlock { Text = $"{label}: {value:F0}" }; content.Children.Add(caption);
                var control = new Slider { Minimum = min, Maximum = max, Value = value, StepFrequency = 1 };
                control.ValueChanged += (_, _) => { set(control.Value); caption.Text = $"{label}: {control.Value:F0}"; ApplySettings(); }; content.Children.Add(control);
            }
            // A feature that takes effect when flipped: a switch (checkboxes are for picking items from a list).
            FeatureSwitch Toggle(string label, bool value, Action<bool> set)
            {
                var control = new FeatureSwitch { Header = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsOn = value, OnContent = "オン", OffContent = "オフ" };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
                control.Click += (_, _) => { set(control.IsOn); ApplySettings(); }; content.Children.Add(control);
                return control;
            }
            Slider("フォントサイズ", 14, 40, settings.FontSize, v => settings.FontSize = v); Slider("本体：背景の透過率 (%)", 0, 100, (1 - settings.BackgroundOpacity) * 100, v => settings.BackgroundOpacity = 1 - v / 100); Slider("本体：文字の不透明度 (%)", 0, 100, settings.TextOpacity * 100, v => settings.TextOpacity = v / 100); content.Children.Add(new TextBlock { Text = "本体の履歴：全行を表示（行数制限なし）", TextWrapping = TextWrapping.Wrap });
            Toggle("文章をダブルクリックで直接編集し、選択して Delete キーで削除する", settings.DirectTextEditing, v => settings.DirectTextEditing = v);
            content.Children.Add(new TextBlock { Text = "本体の文字と背景（字幕ウィンドウとは別に設定）", Margin = new Thickness(0, 8, 0, 0) });
            Choice("本体：翻訳時の文字色", TranslationPaletteLabels, Math.Max(0, Array.IndexOf(TranslationPalettes, settings.MainPalette)), i => settings.MainPalette = TranslationPalettes[i]);
            Choice("本体：文字起こしのみのときの文字色", ["白（既定）", "水色", "黄色"], settings.MainTranscriptColor switch { "cyan" => 1, "yellow" => 2, _ => 0 }, i => settings.MainTranscriptColor = i switch { 1 => "cyan", 2 => "yellow", _ => "white" });
            Choice("本体の背景", ["従来の暗い背景", "黒", "白（文字は濃色）", "指定した背景色"], settings.MainBackground == "live" ? 3 : settings.MainBackground == "black" ? 1 : settings.MainBackground == "light" ? 2 : 0, i => settings.MainBackground = i == 1 ? "black" : i == 2 ? "light" : i == 3 ? "live" : "dark");
            ColorSetting("本体の背景色（「指定した背景色」のとき）", settings.MainSurfaceColor, v => { settings.MainSurfaceColor = v; settings.MainBackground = "live"; });
            ColorSetting("本体：「指定した文字色」の色", settings.MainTextColor, v => { settings.MainTextColor = v; settings.MainPalette = "custom"; });
            Slider("本体：行と行の間隔", 0, 30, settings.MainLineGap, v => settings.MainLineGap = v);
            Slider("本体：折り返し行の高さ (%)", 105, 180, settings.MainLineHeight * 100, v => settings.MainLineHeight = v / 100);
            AddKeepOnTopSettings(content, Choice);
            AddToolbarSettings(content);
            content.Children.Add(new TextBlock { Text = "ダブルクリックした発話がその場で入力欄になります（Enterで確定、Escで取り消し）。文字を選んで Delete／BackSpace キーを押すと、その文字だけを削除します。どちらも Ctrl+Z で元に戻せます。OFFのときは右クリック→「この発話を編集…」か F2 で編集します。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            DownwardSelector Choice(string title, string[] labels, int index, Action<int> set)
            {
                content.Children.Add(new TextBlock { Text = title });
                var control = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = labels, SelectedIndex = index };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, title);
                control.SelectionChanged += (_, _) => { set(control.SelectedIndex); ApplySettings(); }; content.Children.Add(control); return control;
            }
            Section("字幕の見た目", "字幕の位置、色、行間、表示時間を変更します。");
            Choice("翻訳時の字幕の配置", ["上に原文・下に翻訳", "上に翻訳・下に原文", "左に原文・右に翻訳"], settings.CaptionLayout == "japanese-top" ? 1 : settings.CaptionLayout == "side-by-side" ? 2 : 0, i => settings.CaptionLayout = i == 1 ? "japanese-top" : i == 2 ? "side-by-side" : "english-top");
            Slider("原文の文字サイズ（翻訳時）", 14, 64, settings.CaptionEnglishSize, v => settings.CaptionEnglishSize = v);
            Slider("翻訳・文字起こしの文字サイズ", 14, 64, settings.CaptionJapaneseSize, v => settings.CaptionJapaneseSize = v);
            Slider("字幕の行と行の間隔", 0, 30, settings.CaptionLineGap, v => settings.CaptionLineGap = v);
            Slider("折り返し行の高さ (%)", 105, 180, settings.CaptionLineHeight * 100, v => settings.CaptionLineHeight = v / 100);
            Toggle("補正済みの字幕も通常と同じ文字色にする", settings.CaptionCorrectedSameColor, v => settings.CaptionCorrectedSameColor = v);
            DownwardSelector? textPaletteSelector = null, surfaceSelector = null, transcriptColorSelector = null;
            void ColorSetting(string label, string value, Action<string> set)
            {
                var input = new TextBox { Header = label + "（#RRGGBB）", Text = value };
                var picker = new ColorPicker { Color = Windows.UI.Color.FromArgb(255, (byte)(CaptionWindow.ParseColor(value, 0xFFFFFF) >> 16), (byte)(CaptionWindow.ParseColor(value, 0xFFFFFF) >> 8), (byte)CaptionWindow.ParseColor(value, 0xFFFFFF)), IsAlphaEnabled = false, IsMoreButtonVisible = false };
                // ColorPicker can publish its initial value after the expander's
                // TextBoxes have already changed. Ignore that delayed initialization.
                bool pickerReady = false;
                picker.Loaded += (_, _) => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    uint rgb = CaptionWindow.ParseColor(input.Text, 0xFFFFFF);
                    picker.Color = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                    pickerReady = true;
                });
                picker.ColorChanged += (_, args) => { if (pickerReady) input.Text = $"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}"; };
                input.TextChanged += (_, _) => { string hex = input.Text.Trim().TrimStart('#'); if (hex.Length == 6 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint rgb)) { set("#" + hex.ToUpperInvariant()); picker.Color = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); ApplySettings(); } };
                content.Children.Add(input); content.Children.Add(new Expander { Header = label + "を選択", Content = picker, HorizontalAlignment = HorizontalAlignment.Stretch });
            }
            ColorSetting("通常の文字色", settings.CaptionTextColor, v => { settings.CaptionTextColor = v; settings.CaptionPalette = "custom"; if (textPaletteSelector is not null) textPaletteSelector.SelectedIndex = Array.IndexOf(TranslationPalettes, "custom"); });
            ColorSetting("字幕の背景色", settings.CaptionSurfaceColor, v => { settings.CaptionSurfaceColor = v; settings.CaptionBackground = "live"; if (surfaceSelector is not null) surfaceSelector.SelectedIndex = 3; });
            ColorSetting("字幕とウィンドウの枠色", settings.CaptionBorderColor, v => settings.CaptionBorderColor = v);
            var correctedColor = new TextBox { Header = "補正済みの文字色（#RRGGBB）", Text = settings.CaptionCorrectedColor, PlaceholderText = "#70E1C4" };
            var colorPicker = new ColorPicker { Color = CaptionWindow.CorrectedBrush(settings).Color, IsAlphaEnabled = false, IsMoreButtonVisible = false };
            colorPicker.ColorChanged += (_, args) => { settings.CaptionCorrectedColor = $"#{args.NewColor.R:X2}{args.NewColor.G:X2}{args.NewColor.B:X2}"; correctedColor.Text = settings.CaptionCorrectedColor; ApplySettings(); };
            correctedColor.TextChanged += (_, _) =>
            {
                string hex = correctedColor.Text.Trim().TrimStart('#');
                if (hex.Length == 6 && uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
                {
                    settings.CaptionCorrectedColor = "#" + hex.ToUpperInvariant(); colorPicker.Color = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); ApplySettings();
                }
            };
            content.Children.Add(correctedColor); content.Children.Add(new Expander { Header = "色を選択", Content = colorPicker, HorizontalAlignment = HorizontalAlignment.Stretch });
            Slider("字幕：背景の透過率 (%)", 0, 100, (1 - settings.CaptionOpacity) * 100, v => settings.CaptionOpacity = 1 - v / 100);
            Slider("字幕の幅・折り返し位置", 240, 1800, settings.CaptionWrapWidth, v => settings.CaptionWrapWidth = v);
            Slider("字幕：文字の不透明度 (%)", 0, 100, settings.CaptionTextOpacity * 100, v => settings.CaptionTextOpacity = v / 100);
            Slider("字幕の最大表示行数", 1, 20, settings.CaptionMaxLines, v => settings.CaptionMaxLines = (int)v);
            Toggle("1文ずつ分けて表示（文の区切りごとに吹き出しを分ける）", settings.CaptionSplitSentences, v => settings.CaptionSplitSentences = v);
            Toggle("最新の1文（発話）だけを表示", settings.CaptionSentenceMode, v => settings.CaptionSentenceMode = v);
            content.Children.Add(new TextBlock { Text = "行数を超える古い発話は非表示にします。1つの発話が長い場合は最新の部分を表示し、本体には全文を残します。", TextWrapping = TextWrapping.Wrap });
            Slider("字幕に表示する発話数", 1, 10, settings.CaptionRows, v => settings.CaptionRows = (int)v);
            Slider("字幕を消すまでの秒数（認識更新が止まった後）", 1, 20, settings.CaptionHideSeconds, v => settings.CaptionHideSeconds = v);
            textPaletteSelector = Choice("翻訳時の文字色", TranslationPaletteLabels, Math.Max(0, Array.IndexOf(TranslationPalettes, settings.CaptionPalette)), i => settings.CaptionPalette = TranslationPalettes[i]);
            transcriptColorSelector = Choice("文字起こしのみのときの文字色", ["白（既定）", "水色", "黄色"], settings.CaptionTranscriptColor switch { "cyan" => 1, "yellow" => 2, _ => 0 }, i => { settings.CaptionTranscriptColor = i switch { 1 => "cyan", 2 => "yellow", _ => "white" }; if (settings.CaptionPalette == "custom") { settings.CaptionPalette = "white-cyan"; if (textPaletteSelector is not null) textPaletteSelector.SelectedIndex = 0; } });
            content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8, Text = "色は言語ではなく役割で決まります。翻訳するときは「原文（話した言葉）」と「翻訳」、翻訳しないときは「文字起こしのみ」の色を使います。「指定した文字色」はすべてに同じ色を使います。" });
            surfaceSelector = Choice("字幕の背景", ["従来の暗い背景", "黒", "白（文字は濃色）", "ライブキャプション風／指定した背景色"], settings.CaptionBackground == "live" ? 3 : settings.CaptionBackground == "black" ? 1 : settings.CaptionBackground == "light" ? 2 : 0, i => settings.CaptionBackground = i == 3 ? "live" : i == 1 ? "black" : i == 2 ? "light" : "dark");
            Choice("字幕の文字揃え", ["中央", "左", "右"], settings.CaptionAlignment == "left" ? 1 : settings.CaptionAlignment == "right" ? 2 : 0, i => settings.CaptionAlignment = i == 1 ? "left" : i == 2 ? "right" : "center");
            Toggle("字幕の文字を太くする", settings.CaptionBold, v => settings.CaptionBold = v);
            var en = new CheckBox { Content = "原文を表示（翻訳時）", IsChecked = settings.English }; var ja = new CheckBox { Content = "翻訳を表示", IsChecked = settings.Japanese };
            en.Click += (_, _) => { settings.English = en.IsChecked == true; if (!settings.English && !settings.Japanese) { settings.Japanese = true; ja.IsChecked = true; } ApplySettings(); };
            ja.Click += (_, _) => { settings.Japanese = ja.IsChecked == true; if (!settings.English && !settings.Japanese) { settings.English = true; en.IsChecked = true; } ApplySettings(); };
            content.Children.Add(en); content.Children.Add(ja);
            Section("音声認識・Windows連携", "認識エンジン、GPU/NPU、モデルと高速認識を設定します。準備状況は本体の進捗バーで確認できます。");
            Choice("音声認識エンジン（次回Startから）", ["Whisper（アプリ単独で認識）", "Windowsライブキャプション連携（Windowsも起動）"], settings.SpeechEngine == "windows-live" ? 1 : 0, i => { settings.SpeechEngine = i == 1 ? "windows-live" : "whisper"; RefreshAudioInputs(); });
            Toggle("PC音声があるのにWindows字幕の更新が止まったら自動復旧", settings.AutoRestartWindowsCaptions, v => settings.AutoRestartWindowsCaptions = v);
            Slider("Windows字幕の自動復旧までの秒数（既定180秒＝3分）", 10, 1800, settings.WindowsCaptionRestartSeconds, v => settings.WindowsCaptionRestartSeconds = (int)v);
            Toggle("本体のモードにWindows字幕の言語を自動で合わせる（次回Startから）", settings.AutoSwitchWindowsCaptionLanguage, v => settings.AutoSwitchWindowsCaptionLanguage = v);
            content.Children.Add(new TextBlock { Text = "英日翻訳では英語（米国）、日本語文字起こしでは日本語（日本）へWindows側の言語を切り替えます。初期値はON。Windowsの画面操作を自動化するため、言語選択画面が一時的に表示されます。言語ファイルの初回準備はWindows側で完了してください。Windows更新などで切り替えに失敗した場合は警告を表示します。画面を開かずに認識する場合はWhisper＋GPU/AMD NPUを選びます。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "自動復旧は既定でON、待ち時間は3分です。無音だけでは再起動しません。Windows字幕と連携用プロセスを再起動し、ウィンドウを再表示します。再試行は60秒以上空け、10分で3回まで。PCの音量で判定するため、音楽などでも作動する場合はOFFにしてください。録音と保存済みの文章は保持します。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "Windows連携の入力はPC内音声、PC内音声＋マイクの2種類です。Startと入力切替時に、Windows側の「オーディオ ソース」（旧版は「設定」）でマイクのオン・オフを切り替えます。Live AssistではPCとマイクをまとめてWindows字幕で認識し、両方の質問に反応します。マイク単独・指定アプリ・指定機器はWhisperを明示的に選択したときに使えます。Windows連携からWhisperへ自動では切り替えません。認識デバイスはWindows側に従います。Windows更新などでマイクの状態を確認できない場合は、診断を表示して停止します。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "音声認識に使うデバイス（Whisper／次回Startから）" });
            var device = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "GPU自動（使えない場合はCPU）", "NVIDIA GPU（CUDA）", "AMD XDNA 2 NPU", "CPU" }, SelectedIndex = settings.CpuOnly || settings.InferenceDevice == "cpu" ? 3 : settings.InferenceDevice == "npu" ? 2 : settings.InferenceDevice == "cuda" ? 1 : 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(device, "音声認識デバイス");
            device.SelectionChanged += (_, _) => { settings.InferenceDevice = device.SelectedIndex == 1 ? "cuda" : device.SelectedIndex == 2 ? "npu" : device.SelectedIndex == 3 ? "cpu" : "gpu"; settings.CpuOnly = device.SelectedIndex == 3; settings.Save(); }; content.Children.Add(device);
            content.Children.Add(new TextBlock { Text = "AMD NPUは専用Whisper-smallを使います。翻訳・AI補正はGPU/CPUです。NPUを使えない場合は理由を表示します。", TextWrapping = TextWrapping.Wrap });
            Toggle("起動時にCUDAモデルを先読み（音声取得なし）", settings.PreloadCudaModels, v => settings.PreloadCudaModels = v);
            var preloadButton = new Button { Content = "現在のモデルを今すぐ準備" }; preloadButton.Click += async (_, _) => await PreloadAsync(); content.Children.Add(preloadButton);
            Toggle("高速文字起こし（次回Startから）", settings.FastTranscription, v => settings.FastTranscription = v);
            Toggle("リアルタイム速報（軽いモデルで先に表示し、選択モデルで後から精度を改善）", settings.RealtimeCaptions, v => settings.RealtimeCaptions = v);
            Choice("速報モデル（次回Startから）", ["base：速度と聞き取りのバランス", "tiny：最速優先（途中字幕の誤りが増えます）"], settings.RealtimePreviewModel == "tiny" ? 1 : 0, i => settings.RealtimePreviewModel = i == 1 ? "tiny" : "base");
            Toggle("速報もGPUで実行（通常はOFF：CPUで速報／GPUで高精度更新）", settings.RealtimePreviewOnGpu, v => settings.RealtimePreviewOnGpu = v);
            content.Children.Add(new TextBlock { Text = "高速ON・GPU/CUDA設定で使用します。標準はCPUのbaseです。速度優先なら速報モデルをtinyに変更できますが、途中字幕の誤りが増えます。GPUの選択モデルで後から精度を改善します。速報もGPUにすると高精度処理と競合する場合があります。音声取り込みを止めず、途中字幕は最新の音声へ更新します。NPU／CPU専用設定では従来の認識経路を使います。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "音声認識モデル（日本語／英語の高速OFF・GPU/CPU）" });
            var modelHelp = new Button { Content = "モデルのヘルプ" }; modelHelp.Click += ModelHelpClick; content.Children.Add(modelHelp);
            string[] modelIds = ["tiny", "base", "small", "medium", "large-v3-turbo"];
            var models = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "tiny（最軽量）", "base（速度優先）", "small（速度と精度のバランス）", "medium（精度優先・負荷大）", "large-v3-turbo（GPU向け高速モデル）" }, SelectedIndex = Array.IndexOf(modelIds, settings.SpeechModel) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(models, "音声認識モデル");
            models.SelectionChanged += (_, _) => { if (models.SelectedIndex >= 0) { settings.SpeechModel = modelIds[models.SelectedIndex]; settings.Save(); } }; content.Children.Add(models);
            AddModelDownloads(content, window);
            content.Children.Add(new TextBlock { Text = "専門用語・固有名詞（認識のヒント）" });
            var prompt = new TextBox { Text = settings.SpeechPrompt, MaxLength = 500, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = "例: WASAPI, DirectML, ニューラルネットワーク" };
            prompt.TextChanged += (_, _) => { settings.SpeechPrompt = prompt.Text; settings.Save(); }; content.Children.Add(prompt);
            content.Children.Add(new TextBlock { Text = "large-v3-turboはGPU向け、smallはCPUでも使える精度優先モデル、base/tinyは速度優先です。未準備のモデルはscripts/setup-speech.ps1 -Model モデル名で追加できます。", TextWrapping = TextWrapping.Wrap });
            Section("AI文字補正", "原文を先に表示し、ローカルAIで後から文脈を補正します。");
            settingsCorrectionToggle = Toggle("AI補正：文字起こしの補正と、英語→日本語翻訳の文脈仕上げ（Windows連携は即時／Whisperは次回Start）", settings.CorrectTranscriptWithAi, SetAiCorrectionEnabled);
            content.Children.Add(new TextBlock { Text = "Windows字幕連携でも日本語・英語の認識原文を先に表示し、確定した発話を直前の最大8発話とともにローカルLLMで補正します。ON/OFFは連携中も即時反映。OFFにすると補正待ちと未反映の結果を破棄し、反映済みの文章は保持します。Windows側の字幕表示自体は変更しません。補正にはLLM環境・モデルの準備が必要です。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "高速でも日本語は選択したモデルを使用します（CPUではsmall）。最初は約400ms分の音声から簡易認識し、確定時は精度を優先します。英語の高速モードはbaseを使います。AI補正は補正済みの直前最大8発話を参照。日本語の補正では文脈を推論するため、数秒〜十数秒後に反映される場合があります。先行字幕はその間も表示します。数字が変わる補正は拒否し、補正後も既定では通常と同じ文字色です。色を変える場合は「補正済みの字幕も通常と同じ文字色にする」をOFFにします。保存テキストに補正ラベルは付けません。", TextWrapping = TextWrapping.Wrap });
            Toggle("録音・文字起こし中に、数分ごとの発話のまとまりをローカルAIで要約する（ライブ要約。長くなると古い部分をまとめ直します）", settings.LiveSummary, v => SetLiveSummary(v));
            Choice("ライブ要約の頻度（この時間ごとに要約）", LiveSummaryMinuteChoices.Select(m => $"約{m:0.#}分ごと").ToArray(), Math.Max(0, Array.IndexOf(LiveSummaryMinuteChoices, settings.LiveSummaryMinutes)), i => settings.LiveSummaryMinutes = LiveSummaryMinuteChoices[i]);
            Choice("1回に要約する量（この文字数がたまったら、時間を待たずに要約）", LiveSummaryCharChoices.Select(c => $"約{c}文字").ToArray(), Math.Max(0, Array.IndexOf(LiveSummaryCharChoices, settings.LiveSummaryChars)), i => settings.LiveSummaryChars = LiveSummaryCharChoices[i]);
            Choice("ライブ要約の長さ", ["短め（各項目2つまで）", "標準（各項目4つまで）", "詳しめ（制限なし）"], settings.LiveSummaryDetail switch { "short" => 0, "detailed" => 2, _ => 1 }, i => settings.LiveSummaryDetail = i switch { 0 => "short", 2 => "detailed", _ => "normal" });
            content.Children.Add(new TextBlock { Text = "1文ずつの補正ではなく、上で選んだ間隔・文字数ごとの発話をまとめて、要点・決定事項・TODOを右の要約欄に追加していきます。時刻を押すとその発話へ移動します。AI補正と同時に使うとローカルAIの処理が増えます。ローカルAIのモデルが未準備のときは動作しません。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            Toggle("AIが補正した箇所に色を付け、「AI」印から補正前の文章を確認・元に戻せるようにする", settings.ShowAiChanges, v => { settings.ShowAiChanges = v; RefreshRowMarks(); foreach (var row in RealizedCaptionRows) ApplyTextSelection(row); });
            content.Children.Add(new TextBlock { Text = "補正で変わった文字を紫色で示し、行の右に「AI」印を付けます。印にカーソルを合わせると補正前の文章と変更点が表示され、「補正前に戻す」で元に戻せます。AIが話した語を消したり、話していない語を足したりした補正は採用せず、原文のままにします。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            AddTermDictionarySettings(Section, () => content, window);
            Section("話者識別・色分け", "声から話者を区別し、本体・字幕・保存テキストへ反映します。");
            Toggle("音声から話者を識別し、話者ごとに色分け（文字起こし中もすぐ切り替わります。初回は話者識別モデルを自動で準備）", settings.SpeakerDiarization, v => SetSpeakerDiarization(v));
            content.Children.Add(new TextBlock { Text = "初回は話者識別モデル（数十MB）を自動で準備します。音声をローカルCPUで解析し、セッションごとに話者1〜8として区別します。字幕を先に表示し、約1〜2秒分の音声で判別した色を後から反映します。本体・独立字幕・保存テキストに対応。話者色は補正色より優先します。氏名の特定や、複数話者の声の分離は行いません。短い相づち・同時発話・雑音・声質の似た人は誤判定する場合があります。判別できない部分は通常色です。Windows連携は選択したPC音声と字幕を時刻から近似対応するため、Windows側の入力が違う場合や大きな認識遅延がある場合は正しく対応しません。1つの字幕に複数人が含まれる場合は主な話者の色になります。", TextWrapping = TextWrapping.Wrap });
            Slider("話者の一致しきい値（高いほど別の話者に分かれやすい／次回Startから）", 30, 85, settings.SpeakerThreshold * 100, v => settings.SpeakerThreshold = v / 100);
            for (int speakerIndex = 0; speakerIndex < 8; speakerIndex++)
            {
                int index = speakerIndex;
                var color = new TextBox { Header = $"話者{index + 1}の文字色（#RRGGBB）", Text = settings.SpeakerColors[index] };
                color.TextChanged += (_, _) => { settings.SpeakerColors[index] = color.Text; ApplySettings(); };
                content.Children.Add(color);
            }
            Section("翻訳・ローカルLLM", "英日翻訳の文脈、専門用語、LLMモデルを設定します。");
            content.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .8, Text = "ローカルLLMによる文脈を踏まえた翻訳の仕上げ（英語→日本語）は、「AI補正」をONにすると一緒にONになります（Windows字幕連携は即時、Whisperは次回Startから）。" });
            content.Children.Add(new TextBlock { Text = "英文表示と独立してAI翻訳します。Windows連携では、途中の英文にも文脈LLMを使い、速報訳・文脈訳の準備ができたものから表示します。確定文は全文を再確認して更新します。文章のAI補正は上の設定で独立してON/OFFできます。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "翻訳の用語メモ（次回Startから）" });
            var terminology = new TextBox { Text = settings.TranslationGlossary, MaxLength = 1000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = "例: 32-bit float = 32ビット浮動小数点、subject = 被写体（撮影の話題）" };
            terminology.TextChanged += (_, _) => { settings.TranslationGlossary = terminology.Text; settings.Save(); }; content.Children.Add(terminology);
            AddLlmModelSettings(content, window);
            AddTranslationSettings(content, window);
            void Folder(string label, string value, Action<string> set, bool runtime = false)
            {
                content.Children.Add(new TextBlock { Text = label }); var path = new TextBox { Text = value, IsReadOnly = true }; content.Children.Add(path);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; var browse = new Button { Content = "フォルダーを選択…" };
                browse.Click += async (_, _) =>
                {
                    try
                    {
                        var picker = new FolderPicker(window.AppWindow.Id); if (Directory.Exists(path.Text)) picker.SuggestedFolder = path.Text;
                        var folder = await picker.PickSingleFolderAsync(); if (folder is null) return;
                        if (runtime && !IsRuntime(folder.Path)) { StatusText.Text = "inference/worker.pyがあるセットアップ済みフォルダーを選んでください。"; return; }
                        path.Text = folder.Path; set(folder.Path); settings.Save();
                    }
                    catch (Exception ex) { StatusText.Text = ex.Message; }
                };
                var reset = new Button { Content = "指定を解除" }; reset.Click += (_, _) => { path.Text = ""; set(""); settings.Save(); };
                buttons.Children.Add(browse); buttons.Children.Add(reset); content.Children.Add(buttons);
            }
            Section("保存先・録音", "録音形式、テキストと録音の保存先、モデルのフォルダーを指定します。");
            content.Children.Add(new TextBlock { Text = "録音ファイル形式（次の録音から）" });
            var format = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "WAV（無圧縮）", "MP3", "M4A（AAC）" }, SelectedIndex = settings.RecordingFormat == "mp3" ? 1 : settings.RecordingFormat == "m4a" ? 2 : 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(format, "録音ファイル形式");
            format.SelectionChanged += (_, _) => { settings.RecordingFormat = format.SelectedIndex == 1 ? "mp3" : format.SelectedIndex == 2 ? "m4a" : "wav"; settings.Save(); }; content.Children.Add(format);
            content.Children.Add(new TextBlock { Text = "録音・録画開始時のテキスト（保存済みの録音・録画を表示中は毎回確認）" });
            var existingText = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "毎回確認する", "引き継いで、続きに記録する", "クリアする（保存するか確認）" }, SelectedIndex = settings.ExistingTextOnRecording == "keep" ? 1 : settings.ExistingTextOnRecording == "clear" ? 2 : 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(existingText, "録音・録画開始時の表示中のテキスト");
            existingText.SelectionChanged += (_, _) => { settings.ExistingTextOnRecording = existingText.SelectedIndex == 1 ? "keep" : existingText.SelectedIndex == 2 ? "clear" : "ask"; settings.Save(); };
            content.Children.Add(existingText);
            content.Children.Add(new TextBlock { Text = "録画（前回の録画で選んだ値を引き継ぎます。ここでも変更できます）", Margin = new Thickness(0, 8, 0, 0) });
            var videoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            int[] rates = [15, 30, 60];
            var videoRate = new DownwardSelector { OwnerWindow = window, MinWidth = 150, ItemsSource = new[] { "15 fps", "30 fps", "60 fps" }, SelectedIndex = Math.Max(0, Array.IndexOf(rates, settings.VideoFramerate)) };
            var videoQuality = new DownwardSelector { OwnerWindow = window, MinWidth = 170, ItemsSource = QualityLabels, SelectedIndex = Math.Max(0, Array.IndexOf(QualityKeys, settings.VideoQuality)) };
            var videoCountdown = new DownwardSelector { OwnerWindow = window, MinWidth = 170, ItemsSource = CountdownLabels.Select(l => "カウントダウン：" + l).ToArray(), SelectedIndex = Math.Max(0, Array.IndexOf(CountdownChoices, settings.VideoCountdownSeconds)) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(videoRate, "録画のフレームレート");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(videoQuality, "録画の画質");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(videoCountdown, "録画開始前のカウントダウン秒数");
            videoRate.SelectionChanged += (_, _) => { settings.VideoFramerate = rates[Math.Max(0, videoRate.SelectedIndex)]; settings.Save(); };
            videoQuality.SelectionChanged += (_, _) => { settings.VideoQuality = QualityKeys[Math.Max(0, videoQuality.SelectedIndex)]; settings.Save(); };
            videoCountdown.SelectionChanged += (_, _) => { settings.VideoCountdownSeconds = CountdownChoices[Math.Max(0, videoCountdown.SelectedIndex)]; settings.VideoCountdown = settings.VideoCountdownSeconds > 0; settings.Save(); };
            videoRow.Children.Add(videoRate); videoRow.Children.Add(videoQuality); videoRow.Children.Add(videoCountdown);
            content.Children.Add(videoRow);
            content.Children.Add(new TextBlock { Text = "再生ハイライトの単位" });
            var highlightMode = new DownwardSelector { OwnerWindow = window, ItemsSource = new[] { "発話全体", "単語ごと", "1文字ずつ" }, SelectedIndex = settings.PlaybackHighlightMode == "phrase" ? 0 : settings.PlaybackHighlightMode == "character" ? 2 : 1 };
            highlightMode.SelectionChanged += (_, _) => { settings.PlaybackHighlightMode = highlightMode.SelectedIndex == 0 ? "phrase" : highlightMode.SelectedIndex == 2 ? "character" : "word"; settings.Save(); highlightedPlaybackPhrase = null; UpdatePlaybackPosition(); };
            content.Children.Add(highlightMode);
            content.Children.Add(new TextBlock { Text = "録音した音声と文章の照合" });
            var contentCheck = new DownwardSelector { OwnerWindow = window, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "録音中に少しずつ照合する（推奨）", "録音を停止してから照合する", "照合しない" }, SelectedIndex = settings.ContentCheck == "after" ? 1 : settings.ContentCheck == "off" ? 2 : 0 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(contentCheck, "録音した音声と文章の照合");
            contentCheck.SelectionChanged += (_, _) => { settings.ContentCheck = contentCheck.SelectedIndex == 1 ? "after" : contentCheck.SelectedIndex == 2 ? "off" : "during"; settings.Save(); };
            content.Children.Add(contentCheck);
            content.Children.Add(new TextBlock { Text = "録音の音声を設定の音声認識モデル（Whisper）で聞き取り、本体の文章と1文字ずつ照合します。一致した発話には実際に話された位置の単語時刻を付け、再生中のハイライトと文字クリックの位置を音声に合わせます。音声と一致しない部分が多い発話には、行の右に印（！）を付けます。文章は変更しません。\n「録音中に少しずつ照合」は、Windows字幕で文字起こししながら録音しているとき、録音済みの部分を裏で順に照合するので、停止後は最後の数秒だけで終わります（その間PCの負荷が増えます）。Whisperで文字起こし中・録画・字幕なしの録音は停止後に照合します。モデルが未準備のときは照合しません（「同期を改善」から準備できます）。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            content.Children.Add(new TextBlock { Text = "Whisperで新しく読み込む音声は単語時刻を使用します。文字ごとの時刻や、単語時刻のない録音・Windows字幕・AIで修正した文・訳文は推定です。日本語の単語区切りはモデルにより異なります。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            Toggle("未保存の文字起こしを自動保存し、異常終了しても次回起動時に復元できるようにする", settings.AutosaveSession, v => settings.AutosaveSession = v);
            content.Children.Add(new TextBlock { Text = "5秒ごとに、表示中の文章・修正・ブックマーク・録音ファイルの場所をPC内に保存します。音声そのものは複製しません。正常に終了したとき、文章をクリアしたとき、録音を保存し終えたときに自動保存データは削除します。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            AddBookmarkTypeSettings(content);
            Toggle("録音を停止したら、ローカルAIで要点・決定事項・TODOを自動作成", settings.SummarizeAfterRecording, v => settings.SummarizeAfterRecording = v);
            content.Children.Add(new TextBlock { Text = "要約は「書き出し・AI → AIで要約」からいつでも作成できます。ローカルLLM（初回のみ数GBを取得）を使い、文章は外部へ送信しません。要約は短い文章の抜き出しで、誤りを含むことがあります。各項目の時刻から根拠の発話を確認してください。", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
            Folder("テキストの保存先", settings.TextSaveDirectory, v => settings.TextSaveDirectory = v); Folder("録音の保存先", settings.RecordingSaveDirectory, v => settings.RecordingSaveDirectory = v); Folder("モデル・推論環境", settings.RuntimeDirectory, v => settings.RuntimeDirectory = v, true);
            Toggle("テキストに保存日時を記載", settings.ExportSavedAt, v => settings.ExportSavedAt = v);
            Toggle("テキストにセッション時間を記載（準備・無音含む）", settings.ExportDuration, v => settings.ExportDuration = v);
            Toggle("テキストに本文行数・発話数を記載", settings.ExportLineCount, v => settings.ExportLineCount = v);
            var filePattern = new TextBox { Header = "テキスト保存時の初期ファイル名", Text = settings.TextFileNamePattern };
            var filePreview = new TextBlock { Text = "例: " + TranscriptExport.FileName(settings.TextFileNamePattern, DateTimeOffset.Now) };
            filePattern.TextChanged += (_, _) => { settings.TextFileNamePattern = filePattern.Text; filePreview.Text = "例: " + TranscriptExport.FileName(filePattern.Text, DateTimeOffset.Now); settings.Save(); };
            content.Children.Add(filePattern); content.Children.Add(filePreview);
            content.Children.Add(new TextBlock { Text = "既定: {yyyy}{MM}{dd}_ → 年月日_。{HH}時・{mm}分・{ss}秒や任意の文字も使えます。保存画面でも変更できます。本文行数は画面上の折り返し・空行を数えません。", TextWrapping = TextWrapping.Wrap });
            Section("アプリの更新", "公式GitHubの公開版を確認します。音声や文字起こしは送信しません。");
            content.Children.Add(new TextBlock { Text = "現在のバージョン: " + CurrentAppVersion, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            Toggle("起動時にアップデートを確認（次回起動から）", settings.CheckUpdatesOnStartup, v => settings.CheckUpdatesOnStartup = v);
            content.Children.Add(new TextBlock { Text = "起動時は更新の有無だけを確認します。更新ファイルは「ダウンロード」を押すまで取得しません。", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = "新版はLocaptio/updatesに保存し、SHA-256を確認します。インストール前に許可のポップアップを表示し、「インストールする」を選んだ場合だけ録音を停止してSetupを開きます。「後で」なら作業を継続します。インストール先はSetupで変更できます。", TextWrapping = TextWrapping.Wrap });
            var checkUpdates = new Button { Content = "アプリの更新を確認" };
            var settingsUpdateNotice = new InfoBar { IsOpen = false, IsClosable = true, Severity = InfoBarSeverity.Informational };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(settingsUpdateNotice, "設定内の更新確認結果");
            checkUpdates.Click += async (_, _) =>
            {
                checkUpdates.IsEnabled = false;
                try { await CheckForUpdatesAsync(true, settingsUpdateNotice); }
                finally { checkUpdates.IsEnabled = true; }
            };
            content.Children.Add(checkUpdates); content.Children.Add(settingsUpdateNotice);
            Section("Live Assist", "回答の生成方法、小窓の表示、資料と接続先を設定します。");
            var assistSlot = new StackPanel { MaxWidth = 740 };
            content.Children.Add(assistSlot);
            var assistButton = AssistButton("Live Assist を開く");
            assistButton.Click += (_, e) => { window.Close(); AssistClick(this, e); };
            content.Children.Insert(1, assistButton);
            Section("診断", "問題が起きたときの処理時間や実行デバイスを表示します。");
            Toggle("診断情報を表示", settings.Diagnostics, v => settings.Diagnostics = v);
            content.Children.Add(new TextBlock { Text = "設定は自動で記憶します。保存・録音は操作したときだけ行います。", TextWrapping = TextWrapping.Wrap });
            settingsNavigation = new SettingsNavigation(sections, Root.RequestedTheme, CaptionWindow.SurfaceBrush(mainView));
            BindAssistSettings(window, settingsNavigation, assistSlot);
            window.Content = settingsNavigation.Root;
            window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Locaptio.ico"));
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(window)) / 96.0;
            int width = Math.Min((int)(1040 * scale), area.Width - 32), height = Math.Min((int)(900 * scale), area.Height - 32);
            window.AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
            ((OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop = settings.KeepOnTop;
            window.Activate();
        }
        catch (Exception ex) { settingsWindow?.Close(); settingsWindow = null; StatusText.Text = ex.Message; }
    }
    private async void CloseClick(object sender, RoutedEventArgs e) => await ShutdownAsync();
    private void ModelHelpClick(object sender, RoutedEventArgs e)
    {
        if (closing) return;
        if (modelHelpWindow is not null) { ((OverlappedPresenter)modelHelpWindow.AppWindow.Presenter).Restore(); modelHelpWindow.Activate(); return; }
        var window = new Window { Title = "Locaptio — モデルのヘルプ" };
        modelHelpWindow = window; window.Closed += (_, _) => modelHelpWindow = null;
        var content = new StackPanel { Spacing = 16, Padding = new Thickness(28) };
        void Explain(string title, string body)
        {
            content.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, FontSize = 16 });
        }
        Explain("モデルの選び方", "音声認識モデルは音声を文字へ変換します。翻訳や文章のAI補正は別のモデルが担当します。精度や速度は話者、雑音、PC、設定によって変わります。");
        Explain("CAMPPlus + Silero VAD：音声 → 話者ごとの色", "CAMPPlusは声の特徴を数値にし、Silero VADは人の発話を検出します。ローカルCPUで動作し、認識と並行してセッション内の最大8話者を区別します。氏名の特定や、複数人の声の分離は行いません。既定でONで、初回は自動で準備します。文字起こし中も「聞き取り」メニューや設定でON/OFFできます。色と一致しきい値は設定で変更できます。Windows連携の時刻対応は近似です。短い発話・同時発話・声質が似た人などは誤判定することがあります。日本語の精度は未評価です。");
        Explain("Whisper：音声 → 英語／日本語の文字", "tiny：最軽量。速度や少ないメモリを優先する場合。\nbase：軽量。高速文字起こしの標準モデル。\nsmall：速度と精度のバランス。CPU利用時にも候補。\nmedium：より大きなモデル。処理時間とメモリが増えるため余裕のあるPC向け。\nlarge-v3-turbo：large-v3を高速化したモデル。CUDA GPUで精度と速度を両立したい場合の候補。日本語訳はこのモデル自身ではなく下の翻訳モデルが生成します。");
        Explain("Windowsライブキャプション連携", "設定の「音声認識エンジン」で選ぶと、Windowsのライブキャプションが認識した文字を取り込みます。Windowsが公開している字幕の文字情報を100ms間隔で読み取ります。モデル単体の再配布ではありません。本体・独立字幕・テキスト保存に反映し、連携前の履歴は取り込みません。\n入力と認識言語はWindows側に従います。日本語文字起こしではWindowsの認識言語を日本語、英日翻訳では英語にしてください。Windows側の字幕も開いておく必要があり、ウィンドウを閉じると再接続待ちになります。取り込んだ認識文のAI補正は設定でON/OFFできます。英日翻訳はFuguMTで速報を出し、ローカルLLMがONなら直前4発話と用語メモを使い、後から自然な日本語へ更新します。\n認識GPU/NPUを本アプリから指定する方式ではありません。マイクやアプリ別音声を本アプリで選択したい場合はWhisperを使ってください。「PC内音声＋マイク」の同時入力では、自動的にWhisperを使って混合音声を認識します。英日翻訳は従来のローカル翻訳モデルを使うため、その翻訳処理の時間は別途かかります。");
        Explain("Windowsのライブキャプションとの違い", "Windowsは端末内に組み込まれたコンパクトなAzure AI Speechモデルで字幕を生成します。このアプリはWhisperで蓄積音声を繰り返し認識するため、モデル計算と音声の蓄積に待ち時間が生じます。速報では軽いtiny/baseを別プロセスで使い、高精度認識やAI補正を待たずに表示します。同じ速度を保証するものではありません。Windowsの既定色はOSテーマでも変わるため、本アプリの既定色は添付例に近い白と濃いグレーです。参考: https://support.microsoft.com/en-us/accessibility/windows/use-live-captions-to-better-understand-audio");
        Explain("速報と高精度更新", "高速ON＋リアルタイム速報ON：CPUのbase（標準）またはtinyで先に表示し、GPU/CUDAの選択モデルで後から更新します。tinyは速い一方、途中字幕の誤りが増えます。確定処理と速報を別プロセスで並行実行します。速報もGPUへ切り替えられますが、GPUの混雑で遅くなる場合があります。\n速報OFF：日本語は選択モデル、英語の高速ONはbaseを使用します。\nAMD NPU：専用Whisper-small ONNXを使用します。\nCPU専用：large-v3-turboは準備済みsmallへ切り替わる場合があります。\n実際のモデルとデバイスは本体に表示します。");
        Explain("開始までの待ち時間", "CUDAの先読みをONにすると、起動直後にダウンロード済みのモデルをGPUへ読み込みます。音声取得はStart／字幕を押すまで始まりません。準備完了後はモデルを再利用します。停止時に処理を中断した場合や設定変更時は再準備が必要です。初回のGPU初期化時間は残ります。");
        Explain("FuguMT：英語の文字 → 日本語訳", "ニューラル機械翻訳のAIモデルです。通常の英日翻訳と途中の速報訳を担当します。GPU自動ではDirectML、NVIDIA GPU（CUDA）ではCTranslate2のCUDA経路、CPUではCPU推論を使います。");
        Explain("Qwen3 GGUF：後からAIで補正・翻訳", "ローカルLLMです。文脈を使う文章補正と確定文の翻訳に使います。Windows連携の英日翻訳でも使用し、直前の4発話と用語メモから専門用語・多義語の意味を判断します。音声を直接認識するモデルではありません。準備には追加のメモリが必要で、補正や翻訳が遅れて更新されることがあります。GPU経路はVulkanで、WhisperのCUDA選択とは独立しています。");
        Explain("NVIDIA GPU（CUDA）", "対応するNVIDIA GPU・ドライバーとCUDA 12／cuDNN 9の推論ライブラリが必要です。本アプリの準備用スクリプトはscripts/setup-cuda.ps1です。CUDAを明示選択した場合、利用できなければ理由を表示します。CPUへ自動で切り替えたい場合はGPU自動を選んでください。");
        content.Children.Add(new HyperlinkButton { Content = "Whisperの公式モデル説明", NavigateUri = new Uri("https://github.com/openai/whisper") });
        content.Children.Add(new HyperlinkButton { Content = "faster-whisperの公式GPU要件", NavigateUri = new Uri("https://github.com/SYSTRAN/faster-whisper") });
        window.Content = new ScrollViewer { Content = content, RequestedTheme = Root.RequestedTheme, Background = CaptionWindow.SurfaceBrush(mainView), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        double scale = GetDpiForWindow(hwnd) / 96.0;
        int width = Math.Min((int)(760 * scale), work.Width - 32), height = Math.Min((int)(850 * scale), work.Height - 32);
        window.AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Locaptio.ico"));
        ((OverlappedPresenter)window.AppWindow.Presenter).IsAlwaysOnTop = settings.KeepOnTop; window.Activate();
    }
    private async void AboutClick(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || closing) return;
        dialogOpen = true;
        try
        {
            await new ContentDialog
            {
                Title = "Locaptio", XamlRoot = Root.XamlRoot, RequestedTheme = ElementTheme.Dark,
                Content = "完全ローカルの音声文字起こし・英日翻訳アプリです。\n\n上部のタイトルバーをドラッグして移動、ダブルクリックで最大化・元に戻せます。設定メニューから音声認識デバイス、AI補正、保存先などを変更できます。",
                CloseButtonText = "閉じる"
            }.ShowAsync();
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { dialogOpen = false; }
    }
    private void RememberBounds()
    {
        settings.WinUiLeft = AppWindow.Position.X; settings.WinUiTop = AppWindow.Position.Y;
        settings.WinUiWidth = AppWindow.Size.Width; settings.WinUiHeight = AppWindow.Size.Height;
    }
    private async Task VerifyWindowsTranslationAsync()
    {
        string engine = settings.SpeechEngine, kind = settings.AudioInputKind, mode = settings.CaptionMode;
        bool useLlm = settings.UseLocalLlm, passed = false;
        try
        {
            settings.SpeechEngine = "windows-live"; settings.AudioInputKind = "system"; settings.CaptionMode = "translate"; settings.UseLocalLlm = true; ApplySettings();
            CaptionClick(this, new RoutedEventArgs()); ((OverlappedPresenter)AppWindow.Presenter).Restore(); await StartAsync();
            // Initialization messages can replace the connection status; wait for the bridge process instead.
            for (int i=0;i<200 && !windowsBridgeConnected && captionStop is not null;i++) await Task.Delay(100);
            if (!windowsBridgeConnected || captionStop is null) throw new Exception(StatusText.Text);
            using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(root, "artifacts", "test-translation.wav"));
            using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); long playback = Stopwatch.GetTimestamp(); output.Play();
            await Task.Delay(reader.TotalTime + TimeSpan.FromSeconds(10));
            string text = transcript.Export(true); var rendered = translationVerificationUpdates.ToArray();
            double First(Func<CaptionUpdate,bool> predicate) => rendered.Where(c=>predicate(c.Caption)).Select(c=>(c.At-playback)*1000.0/Stopwatch.Frequency).DefaultIfEmpty(-1).Min();
            bool Fixture(CaptionUpdate c) => c.English.StartsWith("If", StringComparison.OrdinalIgnoreCase) || c.English.Contains("videographer", StringComparison.OrdinalIgnoreCase);
            double firstSource = First(c=>Fixture(c)), firstTranslation = First(c=>Fixture(c) && !string.IsNullOrWhiteSpace(c.Japanese)), firstQuality = First(c=>Fixture(c) && c.TranslationRefined);
            bool terms = !text.Contains("必要") && captions.Values.Where(c=>c.English.Contains("subject",StringComparison.OrdinalIgnoreCase)).All(c=>c.Japanese is not null && System.Text.RegularExpressions.Regex.IsMatch(c.Japanese,"声|音")) && text.Contains("latitude", StringComparison.OrdinalIgnoreCase) && !text.Contains("緯度") && !text.Contains("被験者") && !text.Contains("浮き輪") && !System.Text.RegularExpressions.Regex.IsMatch(text, @"[这们吗为说让从过时]|的(?:时候|時候)");
            passed = terms && firstSource >= 0 && firstSource < 3000 && firstTranslation > 0 && firstTranslation < 5000 && firstQuality > 0 && CaptionList.Visibility == Visibility.Visible && captions.Values.Any(c=>c.TranslationRefined);
            await File.WriteAllTextAsync(Path.Combine(root,"artifacts","windows-translation-transcript.txt"),text,new UTF8Encoding(true));
            await File.WriteAllTextAsync(Path.Combine(root,"artifacts","windows-translation-events.json"),System.Text.Json.JsonSerializer.Serialize(rendered.Select(c=>new { c.Caption.Id,c.Caption.Revision,c.Caption.English,c.Caption.Japanese,c.Caption.Final,c.Caption.TranslationRefined, playbackMs=(c.At-playback)*1000.0/Stopwatch.Frequency })));
            var stopping = Stopwatch.StartNew(); await StopAsync();
            File.WriteAllText(Path.Combine(root,"artifacts","windows-translation-verification.txt"),$"PASS={passed}; firstEnglish={firstSource:F0}ms; firstJapanese={firstTranslation:F0}ms; firstContextTranslation={firstQuality:F0}ms; sourceRevisions={rendered.Select(c=>(c.Caption.Id,c.Caption.Revision)).Distinct().Count()}; contextualUpdates={rendered.Count(c=>c.Caption.TranslationRefined)}; terms={terms}; stop={stopping.Elapsed.TotalMilliseconds:F0}ms; status={StatusText.Text}");
        }
        catch(Exception ex) { File.WriteAllText(Path.Combine(root,"artifacts","windows-translation-verification.txt"),"PASS=False; "+ex); }
        finally { settings.SpeechEngine = engine; settings.AudioInputKind = kind; settings.CaptionMode = mode; settings.UseLocalLlm = useLlm; settings.Save(); Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync(); }
    }
    private async Task VerifyWindowsLiveAsync()
    {
        string engine = settings.SpeechEngine, kind = settings.AudioInputKind, mode = settings.CaptionMode;
        bool passed = false;
        try
        {
            bool split = Environment.GetCommandLineArgs().Contains("--with-assist") && Environment.GetCommandLineArgs().Contains("--verify-windows-start");
            settings.SpeechEngine = "windows-live"; settings.AudioInputKind = split ? "mixed" : "system"; settings.CaptionMode = "japanese"; ApplySettings();
            if (split) AssistClick(this, new RoutedEventArgs());
            if (Environment.GetCommandLineArgs().Contains("--verify-windows-start"))
            {
                var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(StartButton);
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)peer.GetPattern(
                    Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
                await Task.Delay(350);
                bool Connected() => split
                    ? assistInput == AssistInput.Mixed && windowsBridgeConnected && pipeline == null && windowsSession?.BridgeProcessId != null && OwnPane.Visibility == Visibility.Collapsed
                    : windowsBridgeConnected && windowsSession?.BridgeProcessId != null;
                for (int i = 0; i < 600 && !Connected() && captionStop != null; i++) await Task.Delay(100);
                await Task.Delay(800);
                if (!Connected() || captionStop == null || !StopButton.IsEnabled)
                    throw new Exception(StatusText.Text);
                await StopAsync();
                passed = StartButton.IsEnabled;
                File.WriteAllText(Path.Combine(root, "artifacts", "windows-live-verification.txt"), $"PASS={passed}; mixed={split}; Start button, Windows audio source setup, connected, stop and ready");
                return;
            }
            CaptionClick(this, new RoutedEventArgs()); ((OverlappedPresenter)AppWindow.Presenter).Restore();
            await StartAsync();
            for (int i = 0; i < 100 && !StatusText.Text.Contains("接続済み") && captionStop is not null; i++) await Task.Delay(100);
            if (!StatusText.Text.Contains("接続済み")) throw new Exception("Bridge not connected: " + StatusText.Text);
            if (transcript.Count != 0) throw new Exception("Imported Windows caption history before connection");
            using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(root, "artifacts", "test-ja-continuous.wav"));
            using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); var playback = Stopwatch.StartNew(); output.Play();
            double first = -1;
            while (playback.Elapsed < reader.TotalTime + TimeSpan.FromSeconds(2))
            {
                if (first < 0 && transcript.Count > 0) first = playback.Elapsed.TotalMilliseconds;
                await Task.Delay(50);
            }
            var text = transcript.Export(true);
            passed = text.Contains("音声認識") && history.Count > 0 && CaptionList.Visibility == Visibility.Visible && captionWindow?.RenderedPositions().Length > 0 && captionWindow.HasNoNativeFrame();
            await File.WriteAllTextAsync(Path.Combine(root, "artifacts", "windows-live-transcript.txt"), text, new UTF8Encoding(true));
            var stop = Stopwatch.StartNew(); await StopAsync();
            File.WriteAllText(Path.Combine(root, "artifacts", "windows-live-verification.txt"), $"PASS={passed}; first={first:F0}ms; stop={stop.Elapsed.TotalMilliseconds:F0}ms; rows={transcript.Count}; mainAndPopout=True; previousHistoryExcluded=True; bridgeWindowsRecognition=True");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(root, "artifacts", "windows-live-verification.txt"), "PASS=False; " + ex); }
        finally { settings.SpeechEngine = engine; settings.AudioInputKind = kind; settings.CaptionMode = mode; settings.Save(); Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync(); }
    }
    private async Task VerifyCaptionStyleAsync()
    {
        string mode = settings.CaptionMode, color = settings.CaptionCorrectedColor, layout = settings.CaptionLayout;
        string originalText = settings.CaptionTextColor, originalSurface = settings.CaptionSurfaceColor, originalPalette = settings.CaptionPalette, originalBackground = settings.CaptionBackground;
        double gap = settings.CaptionLineGap; bool english = settings.English, japanese = settings.Japanese, sameColor = settings.CaptionCorrectedSameColor;
        bool passed = false;
        try
        {
            settings.CaptionMode = "translate"; settings.CaptionLayout = "english-top"; settings.English = settings.Japanese = true;
            originalMainPaletteForStyle = settings.MainPalette; settings.MainPalette = "white";
            settings.CaptionLineGap = 2; settings.CaptionPalette = "white"; settings.CaptionSplitSentences = false; ApplySettings();
            CaptionClick(CaptionButton, new RoutedEventArgs());
            var sample = new CaptionUpdate(1, 1, "Captions appear around the text.", null, false, Stopwatch.GetTimestamp(), 0, 0);
            captionWindow!.Update([sample]);
            captionWindow.Update([sample with { Japanese = "字幕は文字の周囲だけを囲みます。" }]);
            await Task.Delay(500);
            var compact = captionWindow.RenderedPositions(); double compactGap = compact[1].Y - compact[0].Y;
            bool clipped = captionWindow.HasTextOnlyShape();
            string shapeDebug = captionWindow.ShapeDiagnostic();
            settings.CaptionLineGap = 20; captionWindow.ApplyAppearance(); await Task.Delay(100);
            var expanded = captionWindow.RenderedPositions(); bool spacing = expanded[1].Y - expanded[0].Y > compactGap + 15;
            settings.CaptionLineGap = 2; settings.CaptionCorrectedColor = "#C990FF"; settings.CaptionCorrectedSameColor = false;
            captionWindow.Update([sample with { Revision = 2, SourceCorrected = true, English = "Context corrected this caption.", Japanese = "文脈を見て補正した字幕です。" }]);
            await Task.Delay(150);
            bool colored = captionWindow.UsesCorrectionColor();
            settings.CaptionCorrectedSameColor = true; captionWindow.ApplyAppearance();
            bool ordinary = captionWindow.UsesOrdinaryColors();
            bool defaultSame = new Settings().CaptionCorrectedSameColor;
            captions[sample.Id] = sample with { SourceCorrected = true, Japanese = "本体にも表示します。" }; UpdateHistory(captions[sample.Id]); RenderCaptions();
            ((OverlappedPresenter)AppWindow.Presenter).Restore(); await Task.Delay(100);
            var mainTexts = RealizedCaptionRows.SelectMany(g => g.Children.OfType<TextBlock>()).Where(t => t.Visibility == Visibility.Visible).ToArray();
            bool mirrored = captionWindow.RenderedPositions().All(p => mainTexts.Any(t => t.Text == p.Text)) && mainTexts.Length == 2 && CaptionList.Visibility == Visibility.Visible && Header.Visibility == Visibility.Visible
                && mainTexts.All(t => ((Microsoft.UI.Xaml.Media.SolidColorBrush)t.Foreground).Color == CaptionWindow.OrdinaryBrush(settings.MainView(), false).Color);
            bool liveDefaults = CaptionWindow.SurfaceBrush(new Settings()).Color == Windows.UI.Color.FromArgb(255, 54, 54, 54) && CaptionWindow.OrdinaryBrush(new Settings(), false).Color == Windows.UI.Color.FromArgb(255, 255, 255, 255) && CaptionWindow.OrdinaryBrush(new Settings(), true).Color == Windows.UI.Color.FromArgb(255, 0x7D, 0xE3, 0xFF);
            SettingsClick(this, new RoutedEventArgs()); await Task.Delay(200);
            var navigation = settingsNavigation!;
            navigation.Select("字幕の見た目"); await Task.Delay(300);
            var settingItems = navigation.Categories.SelectMany(title => navigation.Page(title).Children).ToArray();
            var normalInput = settingItems.OfType<TextBox>().First(t => (string)t.Header == "通常の文字色（#RRGGBB）");
            var surfaceInput = settingItems.OfType<TextBox>().Single(t => (string)t.Header == "字幕の背景色（#RRGGBB）");
            var mainBackgroundBefore = ((Microsoft.UI.Xaml.Media.SolidColorBrush)Root.Background).Color;
            normalInput.StartBringIntoView(); await Task.Delay(150); normalInput.ApplyTemplate(); surfaceInput.ApplyTemplate();
            normalInput.Text = "#AADDEE"; await Task.Delay(100);
            surfaceInput.StartBringIntoView(); await Task.Delay(200); surfaceInput.ApplyTemplate();
            surfaceInput.Text = "#444444"; await Task.Delay(150);
            string colorDebug = $"palette={settings.CaptionPalette}, text={settings.CaptionTextColor}, surface={settings.CaptionSurfaceColor}, bg={((Microsoft.UI.Xaml.Media.SolidColorBrush)Root.Background).Color}, ordinary={captionWindow.UsesOrdinaryColors()} [{captionWindow.ColorDiagnostic()}]";
            bool customColors = settings.CaptionPalette == "custom" && settings.CaptionTextColor == "#AADDEE" && settings.CaptionSurfaceColor == "#444444" && captionWindow.UsesOrdinaryColors()
                // The caption window's background no longer changes the main window (it has its own in 本体の表示).
                && ((Microsoft.UI.Xaml.Media.SolidColorBrush)Root.Background).Color == mainBackgroundBefore;
            var paletteSelector = settingItems.OfType<DownwardSelector>().Single(c => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c) == "翻訳時の文字色");
            colorDebug += $"; selector={paletteSelector.SelectedIndex}"; customColors &= paletteSelector.SelectedIndex == Array.IndexOf(TranslationPalettes, "custom");
            paletteSelector.SelectedIndex = Array.IndexOf(TranslationPalettes, "white"); await Task.Delay(100); customColors &= settings.CaptionPalette == "white" && captionWindow.UsesOrdinaryColors(); colorDebug += $"; preset={settings.CaptionPalette}, ordinary={captionWindow.UsesOrdinaryColors()} [{captionWindow.ColorDiagnostic()}]";
            settings.CaptionTextColor = originalText; settings.CaptionSurfaceColor = originalSurface; settings.CaptionPalette = originalPalette; settings.CaptionBackground = originalBackground; ApplySettings(); settingsWindow?.Close();
            bool noMarker = captionWindow.RenderedPositions().All(t => !t.Text.Contains("AI補正"));
            await captionWindow.CaptureAsync(Path.Combine(root, "artifacts", "caption-text-bubbles.png"));
            bool noNativeFrame = captionWindow.HasNoNativeFrame();
            var captionSize = captionWindow.AppWindow.Size;
            captionWindow.AppWindow.Resize(new SizeInt32(Math.Max(360, captionSize.Width / 2), captionSize.Height));
            var longText = sample with { Revision = 3, English = string.Join(" ", Enumerable.Repeat("Thank you very much for coming today.", 12)), Japanese = string.Concat(Enumerable.Repeat("本日はお越しいただき、ありがとうございます。", 12)) };
            captionWindow.Update([longText]); await Task.Delay(150);
            bool wrappedClipped = captionWindow.HasTextOnlyShape() && captionWindow.HasNoNativeFrame();
            captionWindow.AppWindow.Hide();
            captionWindow.Update([sample with { Id = 2, Revision = 1 }]); await Task.Delay(100);
            bool shownWithoutFrame = captionWindow.AppWindow.IsVisible && captionWindow.HasNoNativeFrame() && captionWindow.HasTextOnlyShape();
            captionWindow.AppWindow.Resize(captionSize);
            passed = clipped && spacing && colored && ordinary && defaultSame && mirrored && liveDefaults && customColors && noMarker && noNativeFrame && wrappedClipped && shownWithoutFrame;
            File.WriteAllText(Path.Combine(root, "artifacts", "caption-style-verification.txt"), $"PASS={passed}; textOnlyRegion={clipped} ({shapeDebug}); adjustableGap={spacing}; customCorrectionColor={colored}; sameColor={ordinary}; defaultSame={defaultSame}; mainAndPopout={mirrored}{(mirrored ? "" : $" [popout={string.Join("|", captionWindow.RenderedPositions().Select(p => p.Text))}; main={string.Join("|", mainTexts.Select(t => t.Text + "@" + ((Microsoft.UI.Xaml.Media.SolidColorBrush)t.Foreground).Color))}; mainOrdinary={CaptionWindow.OrdinaryBrush(settings.MainView(), false).Color}; list={CaptionList.Visibility}; header={Header.Visibility}]")}; liveDefaults={liveDefaults}; colorSettings={customColors} ({colorDebug}); noAIMarker={noMarker}; noNativeFrame={noNativeFrame}; opaqueComposition={WindowAppearance.IsOpaque(hwnd)}; neutralBorder={settings.CaptionBorderColor}; longTextClipped={wrappedClipped}; redisplayWithoutFrame={shownWithoutFrame}");
            if (Environment.GetCommandLineArgs().Contains("--preview-caption-frame"))
            {
                for (int i = 0; i < 45; i++)
                {
                    captionWindow.Update([sample with { Revision = 10 + i, English = "Thank you very much for coming today." }]);
                    captionWindow.Update([sample with { Revision = 10 + i, English = "Thank you very much for coming today.", Japanese = "本日はお越しいただき、ありがとうございます。" }]);
                    await Task.Delay(1000);
                }
            }
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(root, "artifacts", "caption-style-verification.txt"), ex.ToString()); }
        finally { settings.MainPalette = originalMainPaletteForStyle ?? settings.MainPalette; settings.CaptionSplitSentences = new Settings().CaptionSplitSentences; settings.CaptionTextColor = originalText; settings.CaptionSurfaceColor = originalSurface; settings.CaptionPalette = originalPalette; settings.CaptionBackground = originalBackground; settings.CaptionCorrectedSameColor = sameColor; settings.CaptionMode = mode; settings.CaptionCorrectedColor = color; settings.CaptionLineGap = gap; settings.CaptionLayout = layout; settings.English = english; settings.Japanese = japanese; settings.Save(); Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync(); }
    }
    private async Task VerifyWindowsRecoveryAsync()
    {
        bool passed = false;
        try
        {
            // Real OS-window recovery + bridge connection; simulated energy means
            // no fixture sound is played and no audio is recorded by this check.
            captionStop = new(); recordingStop = new();
            var recording = recordingStop;
            UpdateCaption(new CaptionUpdate(1, 1, "復旧前の文章を保持", null, true, Stopwatch.GetTimestamp(), 0, 0));
            string before = transcript.Export(true);
            var messages = new List<string>();
            var connected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var live = new WindowsCaptionSession(AppContext.BaseDirectory, true, root, "cpu", true, autoRecovery: () => true, readSystemAudio: () => true, verifyBlockedBridge: true, restartSeconds: () => 20);
            live.ConnectionChanged += (ready, text) => { WindowsConnectionChanged(ready, text); if (ready) connected.TrySetResult(); };
            live.Status += messages.Add;
            var elapsed = Stopwatch.StartNew();
            var running = live.RunAsync(captionStop.Token);
            try { await connected.Task.WaitAsync(TimeSpan.FromSeconds(45)); }
            finally { captionStop.Cancel(); try { await running; } catch (OperationCanceledException) { } }
            bool visible = messages.Any(s => s.Contains("ウィンドウを再表示しました"));
            bool replaceBridge = connected.Task.IsCompletedSuccessfully && elapsed.Elapsed.TotalSeconds >= 20;
            bool preserved = transcript.Export(true) == before && history.Count == 1 && ReferenceEquals(recordingStop, recording) && !recording.IsCancellationRequested;
            passed = visible && replaceBridge && connected.Task.IsCompletedSuccessfully && preserved && !WindowsCaptionWarning.IsOpen;
            File.WriteAllText(Path.Combine(root, "artifacts", "windows-recovery-verification.txt"), $"PASS={passed}; windowVisible={visible}; replaceBlockedBridge={replaceBridge}; actualBridgeReconnected={connected.Task.IsCompletedSuccessfully}; historyAndRecordingStatePreserved={preserved}; warningCleared={!WindowsCaptionWarning.IsOpen}; elapsed={elapsed.Elapsed.TotalSeconds:F1}s");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(root, "artifacts", "windows-recovery-verification.txt"), ex.ToString()); }
        finally
        {
            captionStop?.Dispose(); captionStop = null; recordingStop?.Dispose(); recordingStop = null;
            Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync();
        }
    }
    private async Task VerifyWindowsWarningAsync()
    {
        bool passed = false;
        try
        {
            // Exercise the notification without closing the user's Windows app,
            // starting inference, or capturing audio.
            captionStop = new(); recordingStop = new();
            var recording = recordingStop;
            UpdateCaption(new CaptionUpdate(1, 1, "保持する文章", null, true, Stopwatch.GetTimestamp(), 0, 0));
            string before = transcript.Export(true);
            WindowsConnectionChanged(true, "");
            var presenter = (OverlappedPresenter)AppWindow.Presenter;
            presenter.Minimize(); await Task.Delay(150);
            WindowsConnectionChanged(false, "Windowsライブキャプションが閉じられました。");
            await Task.Delay(150);
            bool warned = WindowsCaptionWarning.IsOpen && !windowsBridgeConnected && WindowsCaptionWarning.Message.Contains("閉じられました");
            bool restored = presenter.State != OverlappedPresenterState.Minimized;
            Status("翻訳の状態更新"); await Task.Delay(100);
            bool persistent = WindowsCaptionWarning.IsOpen;
            bool preserved = transcript.Export(true) == before && history.Count == 1 && ReferenceEquals(recordingStop, recording) && !recording.IsCancellationRequested;
            WindowsConnectionChanged(true, "");
            bool reconnected = !WindowsCaptionWarning.IsOpen && windowsBridgeConnected;
            passed = warned && restored && persistent && preserved && reconnected;
            File.WriteAllText(Path.Combine(root, "artifacts", "windows-warning-verification.txt"), $"PASS={passed}; warning={warned}; restored={restored}; persistent={persistent}; historyAndRecordingPreserved={preserved}; reconnected={reconnected}");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(root, "artifacts", "windows-warning-verification.txt"), ex.ToString()); }
        finally
        {
            captionStop?.Dispose(); captionStop = null;
            recordingStop?.Dispose(); recordingStop = null;
            Environment.ExitCode = passed ? 0 : 1;
            await ShutdownAsync();
        }
    }
    private async Task VerifyCaptionIdleAsync()
    {
        double original = settings.CaptionHideSeconds;
        bool passed = false;
        try
        {
            settings.CaptionHideSeconds = 1;
            CaptionClick(CaptionButton, new RoutedEventArgs()); await Task.Delay(100);
            bool idleHidden = !captionWindow!.AppWindow.IsVisible;
            bool minimized = ((OverlappedPresenter)AppWindow.Presenter).State == OverlappedPresenterState.Minimized;
            var first = new CaptionUpdate(1, 1, "Test speech", null, false, Stopwatch.GetTimestamp(), 0, 0);
            captionWindow.Update([first]); await Task.Delay(100); bool speechShown = captionWindow.AppWindow.IsVisible;
            await Task.Delay(1400); bool silenceHidden = !captionWindow.AppWindow.IsVisible;
            captionWindow.Update([first with { Japanese = "テスト" }]); bool lateTranslationHidden = !captionWindow.AppWindow.IsVisible;
            captionWindow.Update([first with { Revision = 2, English = "Corrected speech", SourceCorrected = true }]); bool lateCorrectionHidden = !captionWindow.AppWindow.IsVisible;
            captionWindow.Update([first with { Id = 2, English = "Next speech" }]); await Task.Delay(100); bool resumed = captionWindow.AppWindow.IsVisible;
            bool translatedSpeechVisible = true;
            for (int i=2;i<8;i++)
            {
                captionWindow.Update([first with { Id=2, Revision=i, English="Next speech " + new string('x',i), Japanese="次の発話" }]);
                await Task.Delay(350); translatedSpeechVisible &= captionWindow.AppWindow.IsVisible;
            }
            passed = idleHidden && minimized && speechShown && silenceHidden && lateTranslationHidden && lateCorrectionHidden && resumed && translatedSpeechVisible;
            File.WriteAllText(Path.Combine(root, "artifacts", "caption-idle-verification.txt"), $"PASS={passed}; idleHidden={idleHidden}; minimized={minimized}; speechShown={speechShown}; silenceHidden={silenceHidden}; lateTranslationHidden={lateTranslationHidden}; lateCorrectionHidden={lateCorrectionHidden}; resumed={resumed}; translatedSpeechVisible={translatedSpeechVisible}");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(root, "artifacts", "caption-idle-verification.txt"), ex.ToString()); }
        finally { settings.CaptionHideSeconds = original; settings.Save(); Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync(); }
    }
    private void MinimizeClick(object sender, RoutedEventArgs e)
    {
        if (((OverlappedPresenter)AppWindow.Presenter).State == OverlappedPresenterState.Restored) RememberBounds();
        ((OverlappedPresenter)AppWindow.Presenter).Minimize();
    }
    private bool lifecycleMinimized;
    private async Task VerifyLifecycleAsync()
    {
        MinimizeClick(this, new RoutedEventArgs()); await Task.Delay(100);
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        lifecycleMinimized = presenter.State == OverlappedPresenterState.Minimized;
        presenter.Restore(); await Task.Delay(100);
        lifecycleMinimized &= presenter.State == OverlappedPresenterState.Restored;
        var restoredSize = AppWindow.Size;
        presenter.Maximize(); await Task.Delay(100);
        lifecycleMinimized &= presenter.State == OverlappedPresenterState.Maximized;
        presenter.Restore(); await Task.Delay(100);
        lifecycleMinimized &= presenter.State == OverlappedPresenterState.Restored && AppWindow.Size.Width == restoredSize.Width && AppWindow.Size.Height == restoredSize.Height;
        Directory.CreateDirectory(Path.Combine(root, "artifacts"));
        StartRecording(Path.Combine(root, "artifacts", "winui-shutdown.wav")); await StartAsync();
        if (Environment.GetCommandLineArgs().Contains("--verify-startup-close")) await Task.Delay(1000);
        else
        {
            for (int i = 0; i < 720 && pipeline is null && captionStop is not null; i++) await Task.Delay(250);
            if (pipeline is null) lifecycleMinimized = false;
            using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(root, "artifacts", TranscriptionOnly && SpeechJapanese ? "test-ja.wav" : "test.wav"));
            using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); output.Play(); await Task.Delay(2200);
        }
        if (Environment.GetCommandLineArgs().Contains("--verify-minimized-close")) { MinimizeClick(this, new RoutedEventArgs()); await Task.Delay(100); }
        if (Environment.GetCommandLineArgs().Contains("--verify-system-close")) PostMessageW(hwnd, 0x0010, 0, 0);
        else await ShutdownAsync();
    }
    private async void ModeChanged(object? sender, EventArgs e)
    {
        if (!initialized || modeChanging || closing || dialogOpen) return;
        string mode = SelectedMode();
        if (mode == CaptionModes.Normalize(settings.CaptionMode, settings.EnglishTranslationTarget, settings.JapaneseTranslationTarget)) return;
        modeChanging = true; ModeSelector.IsEnabled = TargetSelector.IsEnabled = false; StartButton.IsEnabled = false;
        try
        {
            if (!await ConfirmTranscriptReplacementAsync("文字起こしモードを切り替えます。"))
            { modeChanging = false; RefreshModeLabels(); return; }
            bool restart = captionStop is not null; await StopAsync();
            settings.CaptionMode = mode;
            ClearCaptions(); ApplySettings(); BackendText.Text = "";
            if (restart) await StartAsync(); else StatusText.Text = "モードを切り替えました。Startで開始します。";
        }
        finally { modeChanging = false; ModeSelector.IsEnabled = TargetSelector.IsEnabled = true; StartButton.IsEnabled = captionStop is null; }
    }
    private async Task VerifyAsync()
    {
        bool passed = false; string artifacts = Path.Combine(root, "artifacts"); Directory.CreateDirectory(artifacts);
        string originalLayout = settings.CaptionLayout; bool originalEnglish = settings.English, originalJapanese = settings.Japanese;
        var originalInput = SelectedAudio();
        try
        {
            if (Environment.GetCommandLineArgs().Contains("--verify-realtime"))
            {
                settings.AudioInputKind = "application"; settings.AudioDeviceId = ""; settings.AudioProcessId = Environment.ProcessId; settings.AudioProcessStarted = Process.GetCurrentProcess().StartTime.ToUniversalTime().Ticks;
                CaptionClick(CaptionButton, new RoutedEventArgs());
            }
            if (Environment.GetCommandLineArgs().Contains("--verify-popout")) { settings.English = true; settings.Japanese = true; CaptionClick(CaptionButton, new RoutedEventArgs()); }
            StartRecording(Path.Combine(artifacts, "winui-recording.wav")); await StartAsync();
            for (int i = 0; i < 720 && pipeline is null && captionStop is not null; i++) await Task.Delay(250);
            bool immediate = false;
            if (pipeline is not null)
            {
                using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(artifacts, Environment.GetCommandLineArgs().Contains("--verify-realtime") ? "test-ja-continuous.wav" : TranscriptionOnly && SpeechJapanese ? "test-ja.wav" : "test.wav")); using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); output.Play();
                for (int i = 0; i < 150 && transcript.Count == 0; i++) await Task.Delay(100);
                immediate = transcript.Count > 0;
                if (Environment.GetCommandLineArgs().Contains("--verify-realtime")) await Task.Delay(reader.TotalTime + TimeSpan.FromSeconds(6));
                else if (Environment.GetCommandLineArgs().Contains("--verify-correction"))
                    for (int i = 0; i < 900 && !correctionChecked; i++) await Task.Delay(100);
                else await Task.Delay(settings.UseLocalLlm ? 30000 : 18000);
            }
            string backend = BackendText.Text; string status = StatusText.Text; await File.WriteAllTextAsync(Path.Combine(artifacts, "winui-transcript.txt"), transcript.Export(true), new UTF8Encoding(true));
            passed = transcript.Export(true).Contains("テスト") && ((OverlappedPresenter)AppWindow.Presenter).IsAlwaysOnTop && history.Count == transcript.Count;
            if (TranscriptionOnly && SpeechJapanese) passed &= translation is null && captions.Values.All(c => c.SourceLanguage == "ja") && Header.ColumnDefinitions[1].Width.Value == 0 && !transcript.Export(true).Contains("English:");
            if (Environment.GetCommandLineArgs().Contains("--verify-llm")) passed &= captions.Values.Any(c => c.TranslationRefined);
            if (Environment.GetCommandLineArgs().Contains("--verify-correction")) passed &= immediate && correctionChecked && !transcript.Export(true).Contains("［AI補正］");
            if (Environment.GetCommandLineArgs().Contains("--verify-npu")) passed &= speech?.Backend.Contains("NPU") == true;
            if (Environment.GetCommandLineArgs().Contains("--verify-cuda")) passed &= (accurateSpeech ?? speech)?.Backend == "CUDA GPU" && translation?.Backend == "CUDA GPU";
            if (Environment.GetCommandLineArgs().Contains("--verify-realtime"))
            {
                var sorted = verifiedRenderLags.Order().ToArray();
                double p95 = sorted.Length == 0 ? double.PositiveInfinity : sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * .95))];
                passed &= immediate && sorted.Length >= 10 && p95 < 2500 && accurateSpeech?.Backend == "CUDA GPU" && speech?.Model == settings.RealtimePreviewModel && captionWindow?.HasNoNativeFrame() == true;
                await captionWindow!.CaptureAsync(Path.Combine(artifacts, "realtime-captions.png"));
                File.WriteAllText(Path.Combine(artifacts, "winui-realtime-verification.txt"), $"PASS={passed}; renderedUpdates={sorted.Length}; renderedLagP95={p95:F0}ms; live={speech?.Backend}/{speech?.Model}; accuracy={accurateSpeech?.Backend}/{accurateSpeech?.Model}; noNativeFrame={captionWindow.HasNoNativeFrame()}; mainAndPopout={CaptionList.Visibility == Visibility.Visible && history.Count > 0}");
            }
            if (Environment.GetCommandLineArgs().Contains("--verify-popout"))
            {
                var last = captions.Values.Last();
                settings.CaptionLayout = "english-top"; ApplySettings(); await Task.Delay(100);
                var positions = captionWindow!.RenderedPositions();
                var en = positions.Last(p => p.Text.StartsWith(last.English)); var ja = positions.Last(p => p.Text == last.Japanese);
                passed &= en.Y < ja.Y && Header.Visibility == Visibility.Visible && history.Count > 0;
                await captionWindow.CaptureAsync(Path.Combine(artifacts, "caption-popout.png"));
                settings.CaptionLayout = "japanese-top"; ApplySettings(); await Task.Delay(100);
                positions = captionWindow.RenderedPositions();
                passed &= positions.Last(p => p.Text.StartsWith(last.English)).Y > positions.Last(p => p.Text == last.Japanese).Y;
                settings.CaptionLayout = "side-by-side"; ApplySettings(); await Task.Delay(100);
                positions = captionWindow.RenderedPositions(); en = positions.Last(p => p.Text.StartsWith(last.English)); ja = positions.Last(p => p.Text == last.Japanese);
                passed &= en.X < ja.X && Math.Abs(en.Y - ja.Y) < 2;
                CaptionClick(CaptionButton, new RoutedEventArgs()); passed &= captionWindow is null && Header.Visibility == Visibility.Visible;
                CaptionClick(CaptionButton, new RoutedEventArgs());
                File.WriteAllText(Path.Combine(artifacts, "caption-popout-verification.txt"), $"PASS={passed}; English above Japanese / reverse / side-by-side; detach/reattach; speech={speech?.Backend}; translation={translation?.Backend}");
            }
            if (Environment.GetCommandLineArgs().Contains("--verify-device-switch"))
            {
                await File.WriteAllTextAsync(Path.Combine(artifacts, "winui-npu-transcript.txt"), transcript.Export(true));
                var recordingBefore = recordingStop; await StopAsync(); settings.InferenceDevice = "gpu"; settings.CpuOnly = false; await StartAsync();
                for (int i = 0; i < 720 && pipeline is null && captionStop is not null; i++) await Task.Delay(250);
                if (pipeline is not null)
                {
                    using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(artifacts, "test-ja.wav")); using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); output.Play(); await Task.Delay(12000);
                }
                passed &= (accurateSpeech ?? speech)?.Backend.Contains("CUDA") == true && transcript.Export(true).Contains("テスト") && ReferenceEquals(recordingBefore, recordingStop);
                await File.WriteAllTextAsync(Path.Combine(artifacts, "winui-gpu-transcript.txt"), transcript.Export(true));
                backend = "NPU → " + BackendText.Text;
            }
            if (Environment.GetCommandLineArgs().Contains("--verify-switch"))
            {
                var recordingBefore = recordingStop;
                // From English → Japanese to Japanese transcription: the Japanese target falls away with Japanese speech.
                modeChanging = true; settings.CaptionMode = "en>ja"; RefreshModeLabels(); modeChanging = false; ModeSelector.SelectedIndex = 0;
                for (int i = 0; i < 720 && (modeChanging || pipeline is null); i++) await Task.Delay(250);
                passed &= !modeChanging && pipeline is not null && settings.CaptionMode == "ja" && translation is null && llm is null && transcript.Count == 0 && ReferenceEquals(recordingBefore, recordingStop);
                if (pipeline is not null)
                {
                    using var reader = new NAudio.Wave.WaveFileReader(Path.Combine(artifacts, "test-ja.wav")); using var output = new NAudio.Wave.WaveOutEvent(); output.Init(reader); output.Play(); await Task.Delay(18000);
                    passed &= transcript.Export(true).Contains("テスト") && !transcript.Export(true).Contains("English:");
                    await File.WriteAllTextAsync(Path.Combine(artifacts, "winui-switched-transcript.txt"), transcript.Export(true), new UTF8Encoding(true));
                }
                backend = BackendText.Text; status = StatusText.Text;
            }
            await StopAsync(); passed &= recordingStop is not null; await StopRecordingAsync();
            using var wave = new NAudio.Wave.WaveFileReader(Path.Combine(artifacts, "winui-recording.wav")); passed &= wave.TotalTime.TotalSeconds > 10;
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap(); await bitmap.RenderAsync(Root); var pixels = await bitmap.GetPixelsAsync();
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream(); var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
            encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(pixels));
            await encoder.FlushAsync(); stream.Seek(0); using var file = File.Create(Path.Combine(artifacts, "winui-overlay.png")); await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(stream).CopyToAsync(file);
            File.WriteAllText(Path.Combine(artifacts, "winui-verification.txt"), $"PASS={passed}; backend={backend}; status={status}; topmost=true; WAV={wave.TotalTime.TotalSeconds:F2}s; independent recording stop; TXT UTF-8; rendered PNG");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(artifacts, "winui-verification.txt"), "PASS=False; " + ex); }
        finally { settings.AudioInputKind = originalInput.Kind; settings.AudioDeviceId = originalInput.DeviceId; settings.AudioProcessId = originalInput.ProcessId; settings.AudioProcessStarted = originalInput.ProcessStarted; settings.CaptionLayout = originalLayout; settings.English = originalEnglish; settings.Japanese = originalJapanese; settings.CaptionMode = originalMode; settings.UseLocalLlm = originalLlm; settings.CorrectTranscriptWithAi = originalCorrection; settings.InferenceDevice = originalDevice; settings.CpuOnly = originalCpu; Environment.ExitCode = passed ? 0 : 1; await ShutdownAsync(); }
    }
}
