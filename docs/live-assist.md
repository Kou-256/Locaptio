# Live Assist 試験版

## 質問と回答を準備して使う

1. 本体の「Live Assist」→「Q&A」→「＋ 新規登録」でセット名を入力します。面接先や発表ごとにセットを分けて使えます。
2. 手入力、Excel（.xlsx の先頭シート）または UTF-8 CSV（A 列に質問、B 列に回答）で登録します。「文章・資料をローカルAIで整理」では本文を2,000文字以内に整えて下書きを作ります。「ガクチカを整理」では学生時代の経験を質問ごとに入力できます。
3. 質問と回答を確認・編集し「表示設定へ」。1セット1,000件まで。原文表示で未一致時の補完をオフにすると、LLM や API を使わず端末内で照合します。語句や表記の近さで判定するため、言い換えによっては一致しないことや誤一致があります。
4. 「保存して選択」または一覧の「選択」→「会話開始」で本体の文字起こしを使います。音声なしで試すには質問を入力し「手動実行」。文字起こしにはマイクと再生音が混ざる場合があり、話者は判別しません。支援の停止後も本体の録音や文字起こしは別途停止してください。
5. AI 調整と未一致時の補完には選択セット内の候補（最大3件、回答は各900文字まで）を使います。根拠がなければ補完できません。「AI面接」→「適用」で登録した質問に口頭または手入力で答えると、講評と追加質問が表示されます。「次の質問」で進みます。API 利用時には発話や該当する登録内容が送信先に渡ります。
6. 「通常に戻る」→「プロンプト」では独自の指示を名前付きで保存し、選択して適用できます。「セッション一覧」→「現在の履歴を保存」で表示中の履歴を保存し、後から閲覧・削除できます。モード変更や再適用前に保存してください。セットとプロンプトは %LOCALAPPDATA%\Locaptio\assist.json、手動保存した履歴は同じ場所の assist-sessions に平文で残ります。

## 使い方

1. 本体ツールバーの「Live Assist」を押すと、文字起こしの右側に支援欄が開き、端末内の質問候補検出が始まります。もう一度押すか右上の × で支援だけを停止します。録音・AI 支援・外部送信が許可されている場面で利用してください。
2. 停止中に本体の「聞き取り」→「Windows ライブキャプション連携」をオンにします。オフにすると Whisper を使用します。音声欄でマイク併用や出力機器を設定して「開始」。字幕・新規録音・録画も通常どおり本体で操作します。支援欄の表示中は字幕をオンにしても本体が最小化されません。手動入力に「なぜ採用したのでしょうか。利点も教えてください。」と書いて「手動実行」すると2件の候補が出ます。通常は本体で文字起こしを開始します。音声は Live Assist に渡りません。再適用・文字起こし開始・履歴クリアで表示と会話状態をリセットするため、必要な履歴は先に保存してください。
3. 生成には支援欄の「質問候補のみ」を「ローカル LLM」または API に切り替え、隣のプリセットや「詳細」で項目を選び、「適用」を押します。動作中にプリセットを切り替えると支援だけが再起動します。既存設定からモデルを準備し、必要なら事前読み込みしてください。設定変更で停止したら再適用します。指示を自由記述すると全選択モードに追加されます。カスタムだけを使う場合は全チェックを外します。プリセットはモードの組合せを保存し、同名保存で上書き、別名で複製、取り込みでは同名をスキップします。
4. 「ファイル読込」で UTF-8 TXT・MD・CSV・JSON、PDF、DOCX、PPTX を開き、本文を確認・編集し「追加・同名更新」。同じプロファイルと名前なら上書きします。参照を外すときも更新が必要です。32 MB、抽出後50万文字以内が目安です。画像PDFのOCR、表・段組み・スライドの厳密な順序復元はありません。
5. API は Groq、OpenAI または互換のベース URL（例 https://api.openai.com/v1）を選び、モデル一覧または手入力、キーを設定します。モデル一覧は指定先へ認証付き GET を行います。必要なら HTTPS 用キーを Windows のユーザー単位で暗号化保存し、次回は同じ URL で「キー読込」。平文の詳細設定・指示・URL に秘密を書かないでください。
6. 「プレビューのみ」で適用すると同じ検索とプロンプト構築を通信なしで試せます。解除後の実際の履歴は変わるため、個別承認が必要な場面では自動送信を使わないでください。許可チェックを入れた後、「接続テスト」は固定の test のみを送信し終了します。「適用」で自動送信が始まります。HTTP は 127.0.0.1 と [::1] のみ、リダイレクト不可。送信先の信頼性は利用者が確認してください。
7. 出力の「入力・根拠」で検索した原文を照合します。上位候補と実際の引用は異なる場合があります。生成内容・引用・推定意図には誤りがあり得ます。事実確認を経て利用してください。履歴は最大80枚、固定は20枚まで。保存対象は各カードの発話・結果・計測情報です。

## 詳細設定

- Trigger は final、question、keyword、chars、interval、manual。カンマ区切りは OR。question はルールに一致した場合のみ推論します。Keyword は部分一致、Seconds は interval の秒数または chars の累積文字数です。interval は発話確定時に経過時間を確認し、無音時は動きません。manual は自動推論を行いません。手動送信も直近履歴を含み得ます。履歴を送らない場合は History を 0 に設定し、新規セッションで試してください。前回答と累積要約は別枠です。
- History は直前の最大20発話、Tokens は生成上限、Timeout は API 秒数、Retries は 429・5xx 時の再試行上限（最大4）。Stream、Temperature、Reasoning は互換先の対応状況に合わせます。null や空の推論指定は省略します。ローカル生成は既存4096トークン枠・出力最大1024です。長い入力は資料や履歴を減らしてください。
- InputPrice、OutputPrice、CachePrice に同一通貨の100万トークン当たりの単価、Budget に月間上限を設定します。既定の0は未設定です。請求額は各社の管理画面で確認してください。usage がない場合は文字数で概算します。月間累計到達後に次の処理を止めるため、最後のリクエストで上限を超える可能性があります。中断・通信失敗・複数プロセス同時利用では計上漏れがあり得ます。
- %LOCALAPPDATA%\Locaptio 配下の assist.json に資料・追加指示・プリセットと詳細設定を平文保存。assist-年月別の利用量ファイル（assist-usage-YYYY-MM.json）は日・ホスト名・モデル・モード組合せ別の合計です。キー保存は assist-*.dpapi。Live Assist の会話は履歴保存を選ばない限りメモリのみ。本体の録音・自動保存・更新設定は独立しています。完全オフラインの範囲は Live Assist のローカル処理に限ります。

## アーキテクチャと IPC v1

Pipeline と WindowsCaptionSession → MainWindow.UpdateCaption → AssistWorker → Go → WinUI。既存の辞書適用・話者付与後の確定字幕を受け取ります。ファイル取り込み・再生は自動送信しません。C# は WinUI、Windows 暗号化・ファイル選択・文書抽出と既存ローカル推論の所有権を持ちます。Go は判定、会話管理、検索、プロンプト合成、HTTP、料金の計算を担当します。既存 Python と同様の標準入出力は親子1対1で待受ポートや名前付きパイプの ACL が不要です。UTF-8 BOMなし、1行1 JSON、設定行は32 MiB未満。キーを引数・ログに出さないでください。

最初の入力例と続くイベント例

    {"Version":1,"Modes":["質問"],"Model":"","Base":"","Docs":[],"History":4,"Trigger":"final"}
    {"Id":1,"Revision":2,"Final":true,"English":"なぜですか","SourceLanguage":"ja","Time":"12:00:00","SpeakerId":0,"SpeakerConfidence":0,"SourceCorrected":false,"AiCorrected":false}

- Model 空はルール、Base 空で Model 指定ならローカル、それ以外は /chat/completions への POST。設定には Key、Docs（Name、Text）、Custom、PreviewOnly と上記詳細設定も渡せます。Manual は手動再実行、Test は接続テストです。
- 出力は Event、Text、Model、Status、Preview、Ms、First、Usage。識別子はワーカー世代・Event.Id・Revision。生成中は差分を統合した全文を約60ms以上の間隔で返し、完了またはエラーで確定します。First は API の先頭内容までの時間で、非ストリームでは一括受信時点です。local は Text にシステム指示、Preview に入力JSONを入れて C# に推論を委譲し、C# が Feedback 付きイベントで結果を返します。
- C# キュー16件、Go キュー8件。過負荷時は古い待機分を捨てます。HTTP は直列、複数モードを一括依頼し、接続を再利用します。停止・再適用時は子プロセスを破棄し世代違いの通知を無視します。読み取り終了後は最大2回再起動、未処理分の再送はありません。共有 Python はキャンセル時に Kill される設計なので、開始済みのローカル推論は読み切り、停止後の結果は破棄します。処理中の次のローカル発話はスキップします。翻訳・補正・要約と共有時には待ち時間が発生します。
- 資料は600文字ごとに50文字重ねて分割。日本語を文字2-gramと文書頻度で照合し、関連上位3断片までを回答・整合性・用語・追加指示に利用します。短い質問には直前の同一話者IDの発話も検索に使います。発話と資料は system から分離した JSON として扱い、モデルにはツール操作権限を渡しません。指示混入を完全に除去する保証はありません。
- 累積要約は生成結果の【累積】以降を最大500文字で引き継ぎます。既存の数分単位のライブ要約と別に動き、モデルの取得だけを共有します。

## ビルドと検証

Windows x64、既存 .NET 環境と Go 1.23 以降を使用。Go を PATH に置き、リポジトリ直下で実行します。

    dotnet build src/WinUI -c Release -p:Platform=x64 -p:LiveAssist=true
    go -C live-assist test -bench . .
    dotnet run --project src/Tests
    ./scripts/build-portable.ps1 -LiveAssist

WinUI の出力先にある Locaptio.exe をリポジトリ直下から --verify-live-assist 付きで実行します。--verify-assist-local を追加すると設定済みのローカルモデルが必要です。結果は artifacts/assist-verification.txt。通常のビルドでは Go の生成は無効です。既存の出力にワーカーが残っている場合は新規出力先を使用してください。

## 参考調査

[Cluely](https://cluely.com/)、[Final Round AI](https://www.finalroundai.com/)、[LockedIn AI](https://www.lockedinai.com/)、[LastRound AI](https://lastroundai.com/)、[OLVA](https://olva.ai/) の公開説明から、会話中の回答、資料を踏まえた支援、会議の文脈保持を検討しました。非表示・隠蔽機能はありません。

公開リポジトリとライセンスを確認し、コードを転用せず独自に実装しました。[Natively](https://github.com/BrdgAI/Natively) はローカル RAG と BYOK、[AnswerCue](https://github.com/FarzamHejaziK/AnswerCue) は準備から事後整理までの構成で両方 AGPL-3.0。[Interview Copilot](https://github.com/ukez15/interview-copilot) は Whisper と Ollama、MIT。[AI-Interview-Assistant](https://github.com/Yashwanthgowda1/AI-Interview-Assistant) は履歴書と音声の活用例で、ライセンスは確認できませんでした。公開説明を対象にしており全ソース監査は行っていません。

[OpenAI API](https://developers.openai.com/api/reference/resources/chat/subresources/completions/methods/create)、[Groq 互換仕様](https://console.groq.com/docs/openai)、[Groq API](https://console.groq.com/docs/api-reference) を参照。料金は [OpenAI](https://developers.openai.com/api/docs/pricing) と [Groq](https://console.groq.com/docs/models) の対象モデルの最新単価を設定してください。モデルや無料枠は固定していません。

## 残る課題

試験版です。自動回答の根拠検証、話者の自他判定、複数発話の厳密な統合、結果を保持したままのモード変更、モード別モデルと自動フォールバック、用途以外の動作プリセット、独立した複数カスタムモード、ベクトル検索、永続検索索引、完全な同一質問キャッシュ、ハートビート、優先度制御、ローカルの逐次表示、個人情報マスキング、専用ショートカットは未実装です。次にローカル推論の競合・ウォーム状態の実測、実 API 比較、引用照合、長時間試験を優先します。
