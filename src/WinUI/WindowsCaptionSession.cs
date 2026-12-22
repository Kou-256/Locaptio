using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Collections.Concurrent;
using Locaptio.Core;
using Locaptio.Core.AI;

namespace Locaptio.WinUI;
internal sealed class WindowsCaptionSession(string directory, bool japanese, string root, string device, bool cpu, string llmPath = "", string glossary = "", Func<bool>? autoRecovery = null, Func<bool>? readSystemAudio = null, bool verifyBlockedBridge = false, bool correctTranscript = false, bool autoSwitchLanguage = false, Func<int>? restartSeconds = null, bool includeMicrophone = false, string correctionGlossary = "", TranslationRoute? route = null, string? language = null, bool microphoneOnly = false) : IDisposable
{
    private Process? worker;
    /// <summary>What is translated: the given route, or English → Japanese for English captions.</summary>
    private TranslationRoute? Route { get; } = language is not null ? route : route ?? (japanese ? null : new TranslationRoute("en", "ja", TranslationPacks.EnglishJapanese));
    /// <summary>Spoken language (ja, en, it, es); Italian and Spanish are written with spaces, like English.</summary>
    private readonly string speechLanguage = language ?? (japanese ? "ja" : "en");
    private readonly LocalBackend translation = new();
    private readonly LocalLlmBackend llm = new();
    private StreamingSpeechCorrection? correction;
    private bool correctionEnabled = correctTranscript;
    private WindowsCaptionTracker? tracker;
    private string snapshot = "";
    private CancellationToken sessionToken;
    private long commandId;
    private readonly SemaphoreSlim commandWriter = new(1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<bool>> microphoneCommands = new();
    private readonly TaskCompletionSource workerReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int? BridgeProcessId => worker is { HasExited: false } ? worker.Id : null;
    public int LanguageChecks { get; private set; }
    public void ResetTranscript() => tracker?.ResetBaseline(snapshot);
    public async Task SetMicrophoneAsync(bool enabled, CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, sessionToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        long request = Interlocked.Increment(ref commandId);
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        microphoneCommands[request] = completion;
        try
        {
            OperationChanged?.Invoke(true);
            await new WindowsCaptionWindow().EnsureStartedAsync(timeout.Token);
            await workerReady.Task.WaitAsync(timeout.Token);
            await commandWriter.WaitAsync(timeout.Token);
            try
            {
                var active = worker ?? throw new InvalidOperationException("Windows字幕にまだ接続できていません。");
                await active.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { type = "microphone", request, enabled }).AsMemory(), timeout.Token);
                await active.StandardInput.FlushAsync(timeout.Token);
                if (await completion.Task.WaitAsync(timeout.Token) != enabled) throw new InvalidOperationException("Windowsのマイク状態が一致しません。");
                includeMicrophone = enabled;
            }
            finally { commandWriter.Release(); }
        }
        finally { microphoneCommands.TryRemove(request, out _); OperationChanged?.Invoke(false); }
    }
    public event Action<bool>? OperationChanged;
    public event Action<CaptionUpdate>? Caption;
    public event Action<string>? Status;
    public event Action<bool, string>? ConnectionChanged;
    public event Action<string>? LanguageWarning;
    public event Action<PreparationProgress>? PreparationChanged;
    public void SetCorrectionEnabled(bool enabled)
    {
        correctionEnabled = enabled; correction?.SetEnabled(enabled);
        Status?.Invoke(enabled ? "Windows字幕の文脈AI補正はONです。確定した発話を後から補正します。" : "Windows字幕の文脈AI補正はOFFです。認識した原文を表示します。");
    }
    public async Task RunAsync(CancellationToken token)
    {
        string executable = Path.Combine(directory, "bridge", "Locaptio.Bridge.exe");
        if (!File.Exists(executable)) throw new InvalidOperationException("Windows字幕連携用のbridgeフォルダーがありません。更新版のフォルダー全体を使用してください。");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        sessionToken = linked.Token;
        async Task InitializeTranslationAsync()
        {
            translation.PreparationChanged += p => PreparationChanged?.Invoke(p with { Component = "翻訳モデル" });
            translation.Status += s => Status?.Invoke(s);
            await SpeechPreparation.EnsureTranslationAsync(root, Route!.BuiltIn, p => PreparationChanged?.Invoke(p), linked.Token);
            translation.TranslationTarget = Route.Target;
            await translation.StartAsync(root, "translation", cpu || device == "cpu", linked.Token, false, Route.Source, Route.BuiltIn ? "legacy" : Route.Pack, device: device == "cuda" ? "cuda" : "auto");
            Status?.Invoke($"速報翻訳の準備完了。{TranslationPacks.Name(Route.Source)}の表示と並行して{TranslationPacks.Name(Route.Target)}訳を更新します。");
        }
        async Task InitializeLlmAsync()
        {
            llm.PreparationChanged += p => PreparationChanged?.Invoke(p with { Component = "文脈AI" });
            llm.CorrectionGlossary = correctionGlossary;
            await llm.StartAsync(root, llmPath, cpu || device == "cpu", linked.Token);
            Status?.Invoke("文脈AI（補正・翻訳）の準備完了: " + llm.Backend);
        }
        var fastReady = Route is null ? Task.CompletedTask : InitializeTranslationAsync();
        // Observe initialization even if no sentence is finalized before Stop.
        async Task ObserveAsync(Task task, string label) { try { await task; } catch (OperationCanceledException) { } catch (Exception ex) { Status?.Invoke(label + "準備失敗: " + ex.Message); PreparationChanged?.Invoke(new(label, 0, 1, ex.Message, true)); } }
        var fastObserver = ObserveAsync(fastReady, "速報翻訳"); Task qualityObserver = Task.CompletedTask;
        var llmReady = new Lazy<Task>(() => { var task = InitializeLlmAsync(); qualityObserver = ObserveAsync(task, "文脈AI"); return task; });
        // The context translation follows 「AI補正」 while connected; the model loads only when it is first needed.
        var translator = Route is null ? null : new StreamingTranslation(new ReadyTranslation(translation, fastReady), Route.BuiltIn ? new LazyRefinement(llm, () => llmReady.Value) : null, glossary) { QualityEnabled = () => correctionEnabled };
        if (translator is not null) { translator.Caption += update => Caption?.Invoke(update); translator.Status += s => Status?.Invoke(s); }
        var translating = translator?.RunAsync(linked.Token) ?? Task.CompletedTask;
        correction = new StreamingSpeechCorrection(new LazyCorrection(llm, () => llmReady.Value), speechLanguage);
        correction.Caption += update => { if (translator is null) Caption?.Invoke(update); else translator.Submit(update); };
        correction.Status += s => Status?.Invoke(s);
        SetCorrectionEnabled(correctionEnabled);
        var correcting = correction.RunAsync(linked.Token);
        try
        {
            bool connectionWarning = false;
            var recovery = new WindowsCaptionRecovery(autoRecovery ?? (() => true), s => Status?.Invoke(s), s => { connectionWarning = true; ConnectionChanged?.Invoke(false, s); }, readSystemAudio, restartSeconds: restartSeconds);
            OperationChanged?.Invoke(true);
            try { await recovery.EnsureStartedAsync(linked.Token); }
            finally { OperationChanged?.Invoke(false); }
            tracker = new WindowsCaptionTracker(japanese, speechLanguage); snapshot = "";
            bool textChanged = false;
            bool blockFirstBridge = verifyBlockedBridge;
            bool synchronizeLanguage = autoSwitchLanguage;
            bool languageApplied = false;
            while (!linked.IsCancellationRequested)
            {
                // Windows is deliberately launched outside this disposable bridge's
                // process tree. Stop/exit only terminates the bridge.
                var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false) };
                start.ArgumentList.Add("--microphone"); start.ArgumentList.Add(microphoneOnly ? "only" : includeMicrophone ? "on" : "off");
                if (blockFirstBridge) { start.ArgumentList.Add("--verify-blocked-pipe"); blockFirstBridge = false; }
                if (synchronizeLanguage) { start.ArgumentList.Add("--language"); start.ArgumentList.Add(CaptionModes.WindowsLanguage(speechLanguage)); synchronizeLanguage = false; }
                worker = Process.Start(start) ?? throw new InvalidOperationException("Windows連携を開始できませんでした。");
                workerReady.TrySetResult();
                worker.ErrorDataReceived += (_, _) => { }; worker.BeginErrorReadLine();
                using var reading = CancellationTokenSource.CreateLinkedTokenSource(linked.Token);
                using var registration = microphoneOnly ? default : linked.Token.Register(KillWorker);
                var pending = worker.StandardOutput.ReadLineAsync(reading.Token).AsTask();
                var heartbeat = Task.Delay(1000, linked.Token);
                try
                {
                    while (true)
                    {
                        await Task.WhenAny(pending, heartbeat);
                        linked.Token.ThrowIfCancellationRequested();
                        // An unresponsive UI Automation provider can block the pipe
                        // indefinitely. The watchdog must not depend on receiving ticks.
                        if (heartbeat.IsCompleted)
                        {
                            bool changed = textChanged; textChanged = false;
                            if (await recovery.TickAsync(Environment.TickCount64, changed, linked.Token)) { snapshot = ""; break; }
                            heartbeat = Task.Delay(1000, linked.Token);
                        }
                        if (!pending.IsCompleted) continue;
                        string? line = await pending;
                        if (line is null) throw new InvalidOperationException("Windows字幕連携が終了しました。Windowsのライブキャプションが起動しているか確認してください。");
                        pending = worker.StandardOutput.ReadLineAsync(reading.Token).AsTask();
                        using var message = JsonDocument.Parse(line); var data = message.RootElement;
                        string type = data.GetProperty("type").GetString() ?? "";
                        if (type == "operation") { OperationChanged?.Invoke(data.GetProperty("active").GetBoolean()); continue; }
                        if (type == "microphone-ready")
                        {
                            long request = data.GetProperty("request").GetInt64();
                            if (microphoneCommands.TryGetValue(request, out var completion)) completion.TrySetResult(data.GetProperty("enabled").GetBoolean());
                            continue;
                        }
                        if (type == "microphone-error") throw new InvalidOperationException(data.GetProperty("text").GetString());
                        if (type == "error") throw new InvalidOperationException(data.GetProperty("text").GetString());
                        if (type is "language-ready" or "language-error" or "language-manual")
                        {
                            LanguageChecks++;
                            string languageMessage = data.GetProperty("text").GetString() ?? "";
                            languageApplied = type == "language-ready";
                            LanguageWarning?.Invoke(type == "language-error" ? "言語の自動切り替えを確認できませんでした。Windows側で希望の言語を選んで続行してください。字幕の準備・更新を確認すると、この警告は自動で消えます。" : ""); Status?.Invoke(type == "language-error" ? "Windows字幕の手動設定を待っています。" : languageMessage); continue;
                        }
                        if (type == "disconnected") { snapshot = ""; connectionWarning = true; ConnectionChanged?.Invoke(false, data.GetProperty("text").GetString()!); continue; }
                        if (type == "status") { Status?.Invoke(data.GetProperty("text").GetString()!); continue; }
                        if (type is "baseline" or "snapshot")
                        {
                            string next = data.GetProperty("text").GetString() ?? "";
                            if (type == "snapshot" && next != snapshot && !string.IsNullOrWhiteSpace(next))
                            {
                                textChanged = true;
                                if (connectionWarning) { connectionWarning = false; ConnectionChanged?.Invoke(true, ""); Status?.Invoke("Windowsライブキャプションの更新が再開しました。"); }
                            }
                            snapshot = next;
                        }
                        if (type == "baseline") { tracker.ResetBaseline(snapshot); connectionWarning = false; ConnectionChanged?.Invoke(true, ""); Status?.Invoke(languageApplied ? "Windowsライブキャプション接続済み。字幕言語を本体モードに合わせました。" : "Windowsライブキャプション接続済み。認識言語はWindows側で設定してください。"); continue; }
                        foreach (var update in tracker.Observe(snapshot, Stopwatch.GetTimestamp()))
                        {
                            correction.Submit(update);
                        }
                    }
                }
                finally
                {
                    // マイク専用では標準入力の終了で元の音声ソースを復元してから閉じる。
                    if (microphoneOnly)
                    {
                        try
                        {
                            worker.StandardInput.Close();
                            await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12));
                            if (worker.ExitCode != 0) Status?.Invoke("Windows字幕のオーディオ ソースを確認してください。");
                        }
                        catch (Exception ex) when (ex is TimeoutException or IOException or InvalidOperationException)
                        { Status?.Invoke("Windows字幕のオーディオ ソースを復元できませんでした。"); }
                    }
                    KillWorker(); reading.Cancel();
                    try { await pending; } catch (Exception) { /* Observe the canceled/closed pipe. */ }
                    worker.Dispose(); worker = null;
                }
            }
        }
        finally { OperationChanged?.Invoke(false); linked.Cancel(); workerReady.TrySetCanceled(); foreach (var completion in microphoneCommands.Values) completion.TrySetCanceled(); KillWorker(); try { await Task.WhenAll(translating, correcting); } catch (OperationCanceledException) { } correction = null; await Task.WhenAll(fastObserver, qualityObserver); }
    }
    private void KillWorker() { try { if (worker is { HasExited: false }) worker.Kill(true); } catch (InvalidOperationException) { } }
    private sealed class ReadyTranslation(LocalBackend backend, Task ready) : ITranslationBackend
    {
        public async Task<InferenceResult> TranslateAsync(string text, CancellationToken token, bool final = true) { await ready.WaitAsync(token); return await backend.TranslateAsync(text, token, final); }
    }
    /// <summary>Context translation that loads the model only when first used (「AI補正」 may be turned on mid-session).</summary>
    private sealed class LazyRefinement(LocalLlmBackend backend, Func<Task> ready) : ITranslationRefinementBackend
    {
        public async Task<InferenceResult> RefineAsync(string source, CancellationToken token) { await ready().WaitAsync(token); return await backend.RefineAsync(source, token); }
        public async Task<InferenceResult> RefineAsync(string source, string[] context, string glossary, CancellationToken token) { await ready().WaitAsync(token); return await backend.RefineAsync(source, context, glossary, token); }
    }
    private sealed class LazyCorrection(LocalLlmBackend backend, Func<Task> ready) : ISpeechCorrectionBackend
    {
        public async Task<InferenceResult> CorrectAsync(string source, string[] context, string language, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await ready().WaitAsync(token);
            return await backend.CorrectAsync(source, context, language, token);
        }
    }
    public void Dispose() { KillWorker(); worker?.Dispose(); translation.Dispose(); llm.Dispose(); }
}
