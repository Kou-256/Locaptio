using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.ApplicationModel.DataTransfer;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    private Window? assistWindow;
    private AssistWorker? assistWorker;
    private Action? resetAssist;
    private readonly SemaphoreSlim assistLocal = new(1);

    private void AssistClick(object sender, RoutedEventArgs args)
    {
        if (assistWindow != null) { assistWindow.Activate(); return; }
        if (!File.Exists(AssistWorker.Binary)) { Status("Live Assist 同梱ビルドが必要です"); return; }
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Locaptio", "assist.json");
        AssistLibrary lib;
        try { lib = File.Exists(file) ? JsonSerializer.Deserialize<AssistLibrary>(File.ReadAllText(file))! : new(); }
        catch { Status("assist.json を読み込めません"); return; }
        if (lib?.Docs == null || lib.Presets == null) { Status("Live Assist 設定エラー"); return; }
        var win = assistWindow = new Window { Title = "Locaptio — Live Assist" };
        win.AppWindow.Resize(new Windows.Graphics.SizeInt32(860, 840));
        var host = new Grid { RequestedTheme = Root.RequestedTheme, Background = CaptionWindow.SurfaceBrush(mainView),
            Padding = new Thickness(20), RowSpacing = 12 };
        host.RowDefinitions.Add(new() { Height = GridLength.Auto });
        host.RowDefinitions.Add(new());
        var top = new StackPanel { Spacing = 6 };
        var results = new StackPanel { Spacing = 12 };
        var settingsPanel = new StackPanel { Spacing = 8 };
        var body = new StackPanel { Spacing = 14 };
        ScrollViewer Scroll(StackPanel panel) => new() { Content = panel, Padding = new Thickness(0,0,12,0) };
        var scroll = Scroll(body);
        Grid.SetRow(scroll, 1);
        host.Children.Add(top); host.Children.Add(scroll);
        win.Content = host;
        TextBlock Label(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        StackPanel Row(StackPanel panel)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            panel.Children.Add(row); return row;
        }
        var state = Label("停止中 • 開始前に送信先と資料を確認してください");
        Button Add(StackPanel panel, string title, Action action)
        {
            var b = new Button { Content = title };
            b.Click += (_, _) => { try { action(); } catch { state.Text = "操作できません。設定・保存先をご確認ください"; } };
            panel.Children.Add(b); return b;
        }
        TextBox Box(StackPanel panel, string title, string value = "", int height = 0)
        {
            var box = new TextBox { Header = title, Text = value, AcceptsReturn = height > 0,
                TextWrapping = TextWrapping.Wrap, MaxHeight = height > 0 ? height : 80 };
            panel.Children.Add(box); return box;
        }
        ComboBox Choice(StackPanel panel, params string[] values)
        {
            var box = new ComboBox { ItemsSource = values, SelectedIndex = 0 };
            panel.Children.Add(box); return box;
        }
        void Stop()
        {
            assistWorker?.Dispose(); assistWorker = null; resetAssist = null; state.Text = "停止中";
        }
        win.Closed += (_, _) => { Stop(); assistWindow = null; };
        var actions = Row(top);
        top.Children.Add(state);
        var setup = new Expander { Header = "モード・送信先・参考資料", Content = settingsPanel,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsExpanded = true };
        body.Children.Add(setup);
        var manual = Box(body, "手動入力（空欄で直近の確定発話を使用）");
        body.Children.Add(results);
        var provider = Choice(settingsPanel, "質問候補のみ • オフライン", "既存ローカル LLM", "Groq", "OpenAI", "OpenAI 互換");
        var presetRow = Row(settingsPanel);
        var presets = Choice(presetRow, lib.Presets.Keys.ToArray());
        var checks = new List<CheckBox>();
        foreach (var group in new[] { "質問 回答 即時要約 意図 用語", "重要事項 TODO 質問提案 整合性 累積要約" })
        {
            var row = Row(settingsPanel);
            foreach (var mode in group.Split(' '))
            {
                var cb = new CheckBox { Content = mode, MinWidth = 0, IsChecked = mode == "質問" };
                cb.Click += (_, _) => Stop();
                checks.Add(cb); row.Children.Add(cb);
            }
        }
        string[] Modes() => checks.Where(x => x.IsChecked == true).Select(x => (string)x.Content).ToArray();
        presets.SelectedItem = "カスタム";
        presets.SelectionChanged += (_, _) =>
        {
            Stop();
            if (presets.SelectedItem is string name && lib.Presets.TryGetValue(name, out var modes))
                foreach (var cb in checks) cb.IsChecked = modes.Contains((string)cb.Content);
        };
        var presetName = Box(settingsPanel, "プリセット名（別名で複製）");
        void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(lib));
            File.Move(file + ".tmp", file, true);
        }
        void Refresh(string name) { Save(); presets.ItemsSource = lib.Presets.Keys.ToArray(); presets.SelectedItem = name; }
        Add(presetRow, "保存", () => { if (presetName.Text.Trim() is string { Length: > 0 } n) { lib.Presets[n] = Modes(); Refresh(n); } });
        Add(presetRow, "削除", () => { if (presets.SelectedItem is string n && n != "カスタム") { lib.Presets.Remove(n); Refresh("カスタム"); } });
        var optionsRow = Row(settingsPanel);
        var duration = Choice(optionsRow, "30秒", "15秒", "60秒", "120秒");
        var format = Choice(optionsRow, "全文", "箇条書き");
        var level = Choice(optionsRow, "初心者向け", "専門家向け");
        var lines = Choice(optionsRow, "3行", "2行", "1行");
        var custom = Box(settingsPanel, "追加のシステム指示・カスタムモード（ローカル保存）", lib.Custom, 140);
        var url = Box(settingsPanel, "API Base URL");
        var model = Box(settingsPanel, "モデル ID");
        var key = new PasswordBox { Header = "API キー（メモリのみ）" };
        settingsPanel.Children.Add(key);
        var consent = new CheckBox { Content = "発話・履歴・関連資料の API 送信が許可されています" };
        settingsPanel.Children.Add(consent);
        provider.SelectionChanged += (_, _) =>
        {
            Stop(); key.Password = ""; consent.IsChecked = false; model.Text = "";
            url.Text = provider.SelectedIndex switch { 2 => "https://api.groq.com/openai/v1", 3 => "https://api.openai.com/v1", _ => "" };
        };
        url.TextChanged += (_, _) => { Stop(); key.Password = ""; consent.IsChecked = false; };
        consent.Unchecked += (_, _) => Stop();
        var options = Box(settingsPanel, "詳細設定 • 単価は100万トークン当たり、予算は起動単位（0で無効）", lib.Options, 260);
        var filter = Box(settingsPanel, "参考資料を検索 • 有効な資料はプロファイルをまたいで検索対象になります");
        var docs = Choice(settingsPanel);
        docs.MaxWidth = 500;
        var profile = Box(settingsPanel, "プロファイル", "共通");
        var docName = Box(settingsPanel, "資料名");
        var content = Box(settingsPanel, "本文 • ローカルに平文保存", "", 200);
        var enabled = new CheckBox { Content = "参照する", IsChecked = true };
        settingsPanel.Children.Add(enabled);
        void ListDocs() => docs.ItemsSource = lib.Docs.Where(d => (d.Profile + d.Name + d.Text).Contains(filter.Text, StringComparison.OrdinalIgnoreCase))
            .Select(d => (d.Enabled ? "✓ " : "– ") + d.Profile + " / " + d.Name).ToArray();
        AssistDoc? Selected() => lib.Docs.Where(d => (d.Profile + d.Name + d.Text).Contains(filter.Text, StringComparison.OrdinalIgnoreCase)).ElementAtOrDefault(docs.SelectedIndex);
        ListDocs();
        filter.TextChanged += (_, _) => ListDocs();
        docs.SelectionChanged += (_, _) =>
        {
            if (Selected() is not { } d) return;
            profile.Text = d.Profile; docName.Text = d.Name; content.Text = d.Text; enabled.IsChecked = d.Enabled;
        };
        var docRow = Row(settingsPanel);
        Add(docRow, "ファイル読込", async () =>
        {
            try
            {
                var picker = new FileOpenPicker(win.AppWindow.Id);
                foreach (var ext in ".txt .md .csv .json .pdf .docx .pptx".Split(' ')) picker.FileTypeFilter.Add(ext);
                if (await picker.PickSingleFileAsync() is not { } item) return;
                var text = await Task.Run(() => AssistLibrary.Extract(item.Path));
                docName.Text = Path.GetFileName(item.Path); content.Text = text;
            }
            catch { state.Text = "抽出できません。画像PDF・文字コード・サイズを確認してください"; }
        });
        Add(docRow, "追加・同名更新", () =>
        {
            Stop();
            if (string.IsNullOrWhiteSpace(docName.Text) || string.IsNullOrWhiteSpace(content.Text)) return;
            lib.Docs.RemoveAll(d => d.Profile == profile.Text && d.Name == docName.Text);
            lib.Docs.Add(new(profile.Text, docName.Text, content.Text, enabled.IsChecked == true)); Save(); ListDocs();
        });
        Add(docRow, "選択を削除", () => { Stop(); if (Selected() is { } d) { lib.Docs.Remove(d); Save(); ListDocs(); content.Text = docName.Text = ""; } });

        var cards = new Dictionary<long, StackPanel>();
        long manualId = 0;
        void Start(bool test = false)
        {
            Stop();
            bool remote = provider.SelectedIndex >= 2;
            if (remote && (consent.IsChecked != true || string.IsNullOrWhiteSpace(url.Text) || string.IsNullOrWhiteSpace(model.Text)))
            { state.Text = "送信許可・URL・モデル ID を確認してください"; return; }
            var config = JsonNode.Parse(options.Text)!.AsObject();
            var defaults = JsonNode.Parse(new AssistLibrary().Options)!.AsObject();
            if (config.Any(k => !defaults.ContainsKey(k.Key))) throw new FormatException();
            int limit = config["Tokens"]!.GetValue<int>();
            if (limit is < 1 or > 8192) throw new FormatException();
            lib.Options = options.Text; lib.Custom = custom.Text; Save();
            var modes = Modes();
            config["Version"] = 1; config["Modes"] = JsonSerializer.SerializeToNode(modes);
            config["Custom"] = $"回答は{duration.SelectedItem}の{format.SelectedItem}。用語は{level.SelectedItem}。即時要約は{lines.SelectedItem}以内。\n" + custom.Text;
            config["Model"] = remote ? model.Text.Trim() : provider.SelectedIndex == 1 ? Path.GetFileName(LlmModelFile) : "";
            config["Base"] = remote ? url.Text.Trim() : "";
            config["Key"] = remote ? key.Password : "";
            config["Docs"] = JsonSerializer.SerializeToNode(lib.Docs.Where(d => d.Enabled).Select(d => new { Name = d.Profile + "/" + d.Name, d.Text }));
            if (config.ToJsonString().Length > 30_000_000) { state.Text = "参照資料が多すぎます"; return; }
            cards.Clear(); results.Children.Clear();
            string label = remote ? model.Text + " • " + url.Text : (string)provider.SelectedItem;
            AssistWorker worker = null!;
            void Show(AssistResult r)
            {
                if (assistWorker != worker) return;
                var e = r.Event;
                if (!cards.TryGetValue(e.Id, out var card))
                {
                    card = new StackPanel { Spacing = 6, Tag = e.Id };
                    cards[e.Id] = card; results.Children.Insert(0, card);
                    if (results.Children.Count > 80 && results.Children.Last() is StackPanel last)
                    { results.Children.Remove(last); cards.Remove((long)last.Tag); }
                }
                card.Children.Clear();
                string speaker = e.SpeakerId > 0 ? $"話者 {e.SpeakerId} ({e.SpeakerConfidence:P0})" : "話者不明";
                card.Children.Add(Label($"{e.Time}   {speaker}   {string.Join(" / ", modes)}\n{e.English}"));
                var answer = Label(r.Text); answer.FontSize = 17; card.Children.Add(answer);
                var u = r.Usage;
                state.Text = $"{label} • {r.Status}   {u.Requests}回   入力 {u.Input} / 出力 {u.Output} / キャッシュ {u.Cached}   推定 {u.Cost:F6}";
                card.Children.Add(Label($"{r.Model}   {r.Status}   {r.Ms} ms   初回 {r.First} ms"));
                if (r.Status is "生成中" or "推論中") return;
                var row = Row(card);
                Add(row, "コピー", () => { var data = new DataPackage(); data.SetText(r.Text); Clipboard.SetContent(data); });
                Add(row, "再生成", () => worker.Post(e with { Manual = true }));
                Add(row, "削除", () => { cards.Remove(e.Id); results.Children.Remove(card); });
                Add(row, "入力・根拠", () => card.Children.Add(Label(r.Preview)));
                if (test) StopTest();
                void StopTest() { worker.Dispose(); assistWorker = null; state.Text += " • テスト終了"; }
            }
            worker = new AssistWorker(config, r => DispatcherQueue.TryEnqueue(async () =>
            {
                if (assistWorker != worker) return;
                if (r.Status != "local") { Show(r); return; }
                if (!await assistLocal.WaitAsync(0)) { state.Text = "ローカル推論中のため発話をスキップ"; return; }
                try
                {
                    state.Text = "ローカル推論中";
                    var timer = Stopwatch.StartNew();
                    var llm = await SummaryLlmAsync(CancellationToken.None);
                    if (assistWorker != worker) return;
                    var response = await llm.AssistAsync(r.Text, r.Preview, limit);
                    toolLlmUsed = Stopwatch.GetTimestamp();
                    Show(r with { Text = response.Text, Ms = timer.ElapsedMilliseconds, Status = "完了" });
                }
                catch { Show(r with { Text = "ローカルLLMの準備・入力長を確認してください", Status = "エラー" }); }
                finally { assistLocal.Release(); }
            }), msg => DispatcherQueue.TryEnqueue(() => { if (assistWorker == worker) state.Text = msg; }));
            assistWorker = worker; worker.Start();
            resetAssist = () => { try { Start(); } catch { Stop(); } };
            state.Text = label + " • 確定発話を待機中";
            setup.IsExpanded = false;
            if (test) worker.Post(new(--manualId, 1, "test", true, 0, 0, "", false, false, "", true, true));
        }
        Add(actions, "開始・適用", () => Start());
        Add(actions, "停止", Stop);
        Add(actions, "手動実行", () =>
        {
            var text = string.IsNullOrWhiteSpace(manual.Text) ? history.LastOrDefault(h => h.Caption.Final)?.Caption.English : manual.Text;
            if (string.IsNullOrWhiteSpace(text)) { state.Text = "発話または入力が必要です"; return; }
            if (assistWorker == null) Start();
            assistWorker?.Post(new(--manualId, 1, text, true, 0, 0, "", false, false, DateTime.Now.ToString("HH:mm:ss"), true, false));
        });
        Add(actions, "接続テスト", () => { if (provider.SelectedIndex >= 2) Start(true); else state.Text = "API を選択してください"; });
        win.Activate();
    }
}
