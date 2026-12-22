using Locaptio.Core.AI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace Locaptio.WinUI;

/// <summary>Settings → 翻訳・ローカルLLM: which local LLM to use, and downloading it ahead of time.</summary>
public sealed partial class MainWindow
{
    /// <summary>The GGUF file the AI correction, translation and summaries load.</summary>
    private string LlmModelFile => Environment.GetCommandLineArgs().Contains("--verify-live-assist")
        && Environment.GetEnvironmentVariable("LOCAPTIO_VERIFY_GGUF") is { Length: > 0 } testModel
        ? testModel : LocalLlmModels.Resolve(root, settings.LlmModel, settings.LlmModelPath);
    /// <summary>The download last started from Settings (self-checks wait for it).</summary>
    private Task? llmDownloadTask;

    private void AddLlmModelSettings(StackPanel content, Window owner)
    {
        content.Children.Add(new TextBlock { TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, Text = "ローカルLLMのモデル（AI補正・文脈翻訳・AI要約・Live Assist）", Margin = new Thickness(0, 8, 0, 0) });
        string Label(LocalLlmModel m, string folder) => $"{m.Name}（約{m.Gigabytes:0.#}GB）— {m.Use}" + (folder.Length > 0 && m.IsDownloaded(folder) ? "　✓ダウンロード済み" : "");
        var models = LocalLlmModels.All;
        bool refreshing = false;
        var selector = new DownwardSelector(new AssistIcon { Kind = "engine" }) { ButtonHeight = AssistControlHeight, OwnerWindow = owner, HorizontalAlignment = HorizontalAlignment.Stretch };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(selector, "ローカルLLMのモデル");
        var explanation = new TextBlock { TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, LineHeight = 22 };
        var state = new TextBlock { TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var download = AssistButton("このモデルを今ダウンロード");
        var cancel = AssistButton("中止"); cancel.IsEnabled = false;
        var progress = new ProgressBar { Maximum = 100, Visibility = Visibility.Collapsed };
        var custom = new TextBox { Text = settings.LlmModelPath, PlaceholderText = "例: D:\\models\\my-model.gguf" };
        var browse = AssistButton("GGUFファイルを選択…");
        var customPanel = new StackPanel { Spacing = 6 }; AddAssistField(customPanel, custom, "使用するGGUFファイル"); browse.HorizontalAlignment = HorizontalAlignment.Left; customPanel.Children.Add(browse);
        CancellationTokenSource? stop = null;
        owner.Closed += (_, _) => stop?.Cancel();

        void Refresh()
        {
            string folder = FindRoot();
            refreshing = true;
            selector.ItemsSource = models.Select(m => Label(m, folder)).Append("自分のGGUFファイルを使う").ToArray();
            int index = Array.FindIndex(models, m => m.Key == settings.LlmModel);
            selector.SelectedIndex = settings.LlmModel == LocalLlmModels.Custom ? models.Length : Math.Max(0, index);
            refreshing = false;
            var chosen = LocalLlmModels.Find(settings.LlmModel);
            explanation.Text = chosen?.Key switch
            {
                "qwen3-1.7b" => "速度優先。短い質問への応答や要点の整理に向きます。複雑な文脈や長い資料では情報を取りこぼすことがあります。",
                "qwen3-4b" => "標準。応答速度とメモリ使用量のバランスを重視し、会話中の質問検出や短い回答案に向きます。",
                "qwen3-8b" => "文脈重視。面接での深掘りや資料を踏まえた回答におすすめです。4Bより多くのメモリを使います。",
                "qwen3-14b" => "複雑な質問や複数の資料の整理向け。GPUメモリに収まらない場合、回答まで時間がかかります。",
                _ => "PC内の対応するGGUFファイルを指定します。必要なメモリや応答速度はモデルと量子化方式によって変わります。"
            };
            customPanel.Visibility = chosen is null ? Visibility.Visible : Visibility.Collapsed;
            download.Visibility = chosen is null ? Visibility.Collapsed : Visibility.Visible;
            if (stop is not null) return;
            bool there = chosen is not null && folder.Length > 0 && chosen.IsDownloaded(folder);
            SetAssistContent(download, there ? "ダウンロード済み" : "このモデルを今ダウンロード"); download.IsEnabled = !there && folder.Length > 0;
            state.Text = chosen is null
                ? (File.Exists(settings.LlmModelPath) ? "指定したGGUFファイルを使います。" : "GGUFファイルを指定してください。指定がない間は Qwen3 4B を使います。")
                : folder.Length == 0 ? "「保存先・録音」でモデル・推論環境のフォルダーを指定すると、ダウンロードできます。"
                : chosen.IsDownloaded(folder) ? $"ダウンロード済みです（約{chosen.Gigabytes:0.#}GB）。次の文字起こし開始時やAI要約時に使用します。"
                : $"まだダウンロードしていません（約{chosen.Gigabytes:0.#}GB）。今ダウンロードしておくか、初めて使うときに自動でダウンロードします。";
        }
        selector.SelectionChanged += (_, _) =>
        {
            if (refreshing || selector.SelectedIndex < 0) return;
            settings.LlmModel = selector.SelectedIndex < models.Length ? models[selector.SelectedIndex].Key : LocalLlmModels.Custom;
            settings.Save(); Refresh();
        };
        custom.TextChanged += (_, _) => { settings.LlmModelPath = custom.Text; settings.Save(); if (stop is null) Refresh(); };
        browse.Click += async (_, _) =>
        {
            try { var picker = new FileOpenPicker(owner.AppWindow.Id); picker.FileTypeFilter.Add(".gguf"); var file = await picker.PickSingleFileAsync(); if (file is not null) custom.Text = file.Path; }
            catch (Exception ex) { state.Text = ex.Message; }
        };
        cancel.Click += (_, _) => stop?.Cancel();
        download.Click += (_, _) => llmDownloadTask = DownloadAsync();
        async Task DownloadAsync()
        {
            var chosen = LocalLlmModels.Find(settings.LlmModel);
            string folder = FindRoot();
            if (chosen is null || folder.Length == 0) { Refresh(); return; }
            if (captionStop is not null || recordingStop is not null) { state.Text = "文字起こし・録音を停止してからダウンロードしてください。"; return; }
            using var request = new CancellationTokenSource(); stop = request; bool finished = false;
            download.IsEnabled = selector.IsEnabled = false; cancel.IsEnabled = true; progress.Visibility = Visibility.Visible; progress.IsIndeterminate = true;
            state.Text = $"{chosen.Name} を準備しています…";
            try
            {
                void Report(PreparationProgress value) => DispatcherQueue.TryEnqueue(() =>
                {
                    if (finished || request.IsCancellationRequested) return;
                    progress.IsIndeterminate = value.Total <= 0;
                    if (value.Total > 0) progress.Value = value.Completed * 100.0 / value.Total;
                    state.Text = value.Stage;
                });
                await LocalLlmPreparation.EnsureAsync(folder, chosen.PathIn(folder), settings.CpuOnly || settings.InferenceDevice == "cpu", Report, request.Token);
                CompletionToast($"{chosen.Name} のダウンロードが完了しました", content);
                Finish($"{chosen.Name} のダウンロードが完了しました。次回のStart・AI要約からこのモデルを使います。");
            }
            catch (OperationCanceledException) { Finish("ダウンロードを中止しました。途中までのデータは残し、次回は続きからダウンロードします。"); }
            catch (Exception ex) { Finish("ダウンロードに失敗しました：" + ex.Message); }
            void Finish(string message)
            {
                finished = true; stop = null; selector.IsEnabled = true; cancel.IsEnabled = false; progress.Visibility = Visibility.Collapsed;
                Refresh(); state.Text = message;
            }
        }

        Refresh();
        content.Children.Add(selector); content.Children.Add(explanation); content.Children.Add(state);
        var actions = new ToolbarPanel { HorizontalAlignment = HorizontalAlignment.Left }; actions.Children.Add(download); actions.Children.Add(cancel);
        content.Children.Add(actions); content.Children.Add(progress); content.Children.Add(customPanel);
        content.Children.Add(new TextBlock { TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 12, Text =
            "モデルの選択は自動保存され、本体のAI機能にも反映されます。\n文字起こし中に変更した場合は、文字起こしを再開してからLive Assist設定の「適用」を押してください。" });
    }
}
