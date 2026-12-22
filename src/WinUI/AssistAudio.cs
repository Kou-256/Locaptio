using Locaptio.Core;
using Locaptio.Core.AI;
using Locaptio.Core.Audio;
using Microsoft.UI.Xaml;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    // Windows 連携では PC とマイクを同じ字幕として処理する。Whisper 選択時のみ別経路。
    private enum AssistInput { Playback, Microphone, Mixed, Separate }
    private AssistInput assistInput;
    private bool assistPractice;
    private long assistClearedAt;
    private string lastPlayback = "";
    private readonly SortedDictionary<long, (int Revision, string Text)> ownLines = new();
    private long ownOffset;
    // 振り返り用。混合字幕の話者は推測しない。未保存の会話は切替時に破棄する。
    private readonly List<(long Id, bool Mine, string Text)> interviewLines = [];

    private void BeginAssistAudio()
    {
        assistInput = settings.AudioInputKind switch
        {
            "mixed" when !UseWindowsCaptionEngine && AssistPane.Visibility == Visibility.Visible => AssistInput.Separate,
            "mixed" => AssistInput.Mixed,
            "microphone" => AssistInput.Microphone,
            _ => AssistInput.Playback
        };
        ownSource = "マイク • Whisper";
        ownOffset = ownLines.Keys.LastOrDefault();
        lastPlayback = "";
        OwnStatus.Text = assistInput switch
        {
            AssistInput.Separate => "マイク用 Whisper を準備中…",
            AssistInput.Microphone => "マイクのみ • 自動回答なし",
            _ => "マイク停止中"
        };
        ArrangeSupportPanes();
    }

    private void RouteAssistCaption(CaptionUpdate update, bool microphone = false)
    {
        if (update.Started < Math.Max(clearedAt, assistClearedAt) || closing) return;
        bool mine = microphone || assistInput == AssistInput.Microphone;
        string time = DateTime.Now.ToString("HH:mm:ss");
        if (update.Final && !assistTesting && AssistPane.Visibility == Visibility.Visible && assistWorker != null)
        {
            interviewLines.RemoveAll(line => line.Id == update.Id && line.Mine == mine);
            string source = mine ? "マイク" : assistInput == AssistInput.Mixed ? "混合" : "PC";
            if (!string.IsNullOrWhiteSpace(update.English))
                interviewLines.Add((update.Id, mine, $"{source}：{update.English}"));
            if (interviewLines.Count > 200) interviewLines.RemoveAt(0);
        }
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
        if (!update.Final || (assistInput != AssistInput.Mixed && mine != assistPractice) || assistTesting || assistWorker == null) return;
        if (spokenSet != null) SpokenLog("caption", update.Id + " " + update.English);
        assistWorker.Post(new(update.Id, update.Revision, update.English, true, update.SpeakerId, update.SpeakerConfidence,
            update.SourceLanguage, update.AiCorrected, update.SourceCorrected, time, false, false));
    }

    private string ownSource = "マイク";


    private string AssistSpeechModel() => new[] { "base", "small", "tiny", settings.SpeechModel }
        .FirstOrDefault(m => File.Exists(Path.Combine(root, "models", "speech-" + m, "model.bin"))) ?? "base";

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

}
