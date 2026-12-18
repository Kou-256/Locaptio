using Locaptio.Core;
using Locaptio.Core.AI;
using Locaptio.Core.Audio;
using Microsoft.UI.Xaml;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    // 話者推定ではなく、認識前の入力経路を信頼する。混合済み字幕は回答に使わない。
    private enum AssistInput { Playback, Microphone, Mixed, Separate }
    private AssistInput assistInput;
    private bool assistPractice;
    private string lastPlayback = "";
    private readonly SortedDictionary<long, (int Revision, string Text)> ownLines = new();
    private long ownOffset;

    private void BeginAssistAudio()
    {
        assistInput = settings.AudioInputKind switch
        {
            "mixed" when AssistPane.Visibility == Visibility.Visible => AssistInput.Separate,
            "mixed" => AssistInput.Mixed,
            "microphone" => AssistInput.Microphone,
            _ => AssistInput.Playback
        };
        ownSource = assistInput == AssistInput.Separate && UseWindowsCaptionEngine ? "マイク • Windows字幕" : "マイク • Whisper";
        ownOffset = ownLines.Keys.LastOrDefault();
        lastPlayback = "";
        OwnStatus.Text = assistInput switch
        {
            AssistInput.Separate => UseWindowsCaptionEngine ? "Windows字幕をマイク専用に設定中…" : "マイク用 Whisper を準備中…",
            AssistInput.Microphone => "マイクのみ • 自動回答なし",
            _ => "マイク停止中"
        };
        ArrangeSupportPanes();
    }

    private void RouteAssistCaption(CaptionUpdate update, bool microphone = false)
    {
        if (assistInput == AssistInput.Mixed || update.Started < clearedAt || closing) return;
        bool mine = microphone || assistInput == AssistInput.Microphone;
        string time = DateTime.Now.ToString("HH:mm:ss");
        if (mine)
        {
            if (AssistPane.Visibility != Visibility.Visible && !microphone) return;
            long id = ownOffset + update.Id;
            if (ownLines.TryGetValue(id, out var old) && old.Revision > update.Revision) return;
            if (string.IsNullOrWhiteSpace(update.English)) ownLines.Remove(id);
            else ownLines[id] = (update.Revision, $"{time}   {update.English}");
            while (ownLines.Count > 200) ownLines.Remove(ownLines.Keys.First());
            OwnText.Text = string.Join("\n", ownLines.Values.Reverse().Select(line => line.Text));
            SaveOwn.IsEnabled = ownLines.Count > 0;
            OwnStatus.Text = assistPractice ? "面接練習 • 講評用" : ownSource + " • 回答対象外";
        }
        else if (update.Final) lastPlayback = update.English;
        if (!update.Final || mine != assistPractice || assistTesting || assistWorker == null) return;
        assistWorker.Post(new(update.Id, update.Revision, update.English, true, update.SpeakerId, update.SpeakerConfidence,
            update.SourceLanguage, update.AiCorrected, update.SourceCorrected, time, false, false));
    }

    private string ownSource = "マイク";
    private bool windowsMicConnected;

    private string AssistSpeechModel() => new[] { "base", "small", "tiny", settings.SpeechModel }
        .FirstOrDefault(m => File.Exists(Path.Combine(root, "models", "speech-" + m, "model.bin"))) ?? "base";

    // Windows が出す文字列はすべて自分のログへ。PC 側の Pipeline には渡さない。
    private async Task RunWindowsMicrophoneAsync(CancellationToken token)
    {
        try
        {
            using var live = new WindowsCaptionSession(AppContext.BaseDirectory, SpeechJapanese, root, "cpu", true,
                autoRecovery: () => false, autoSwitchLanguage: settings.AutoSwitchWindowsCaptionLanguage,
                includeMicrophone: true, language: SpeechLanguage, microphoneOnly: true);
            live.ConnectionChanged += (connected, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested) return;
                windowsMicConnected = connected;
                OwnStatus.Text = connected ? "マイク • Windows字幕" : "マイク • Windows字幕の再接続待ち";
            });
            live.Caption += update => DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested)
                    RouteAssistCaption(update with { English = Terms.Apply(update.English) }, microphone: true);
            });
            live.LanguageWarning += message => DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested) return;
                WindowsLanguageWarning.Message = message;
                WindowsLanguageWarning.IsOpen = message.Length > 0;
            });
            try { await live.RunAsync(token); }
            finally { windowsMicConnected = false; }
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            // 旧版など、システム音声を個別に外せない環境では混合字幕を採用しない。
            Status("Windows字幕をマイク専用にできないためマイクもWhisperで認識します。" + ex.Message);
            ownSource = "マイク • Whisper";
            ownOffset = ownLines.Keys.LastOrDefault();
            await RunOwnSpeechAsync(token);
        }
    }

    private async Task RunOwnSpeechAsync(CancellationToken token)
    {
        try
        {
            if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("設定でモデルフォルダーを指定してください");
            var language = SpeechLanguage;
            var model = AssistSpeechModel();
            await SpeechPreparation.EnsureAsync(root, model, false, "cpu", null, token);
            using var backend = new LocalBackend();
            await backend.StartAsync(root, "speech", true, token, false, language, model, device: "cpu", fast: true);
            token.ThrowIfCancellationRequested();
            var mic = new Pipeline(backend, null, true, input: new AudioInputSelection("microphone"), fast: true, sourceLanguage: language);
            mic.Caption += update => DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested) RouteAssistCaption(update with { English = Terms.Apply(update.English) }, true);
            });
            mic.Status += message => DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested && !message.StartsWith("Audio:")) OwnStatus.Text = message;
            });
            OwnStatus.Text = "マイク待機中 • Whisper " + model;
            await Task.Run(() => mic.RunAsync(token), token);
        }
        catch (Exception) when (token.IsCancellationRequested) { }
        catch (Exception ex) { OwnStatus.Text = "マイク認識停止 • " + ex.Message; }
    }

    private async void RestartSeparated(object sender, RoutedEventArgs args)
    {
        if (assistInput != AssistInput.Mixed || captionStop == null || inputChanging) return;
        SeparateButton.IsEnabled = false;
        try
        {
            await StopAsync();
            if (!closing && AssistPane.Visibility == Visibility.Visible) await StartAsync();
        }
        catch (Exception ex) { Status(ex.Message); }
        finally { SeparateButton.IsEnabled = true; }
    }
}
