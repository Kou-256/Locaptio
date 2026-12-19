# Live Assist 実装・検証記録

## 質問と回答の配置

本体と小窓が初期状態で左揃えになることと、左揃え・中央揃えの全4通りの組み合わせを検証します。表示済みの質問と回答に反映され、時刻と生成状況は中央のままであること、検証用の設定ファイルに選択が保存されることを確認します。

## 折りたたみと質問検出

初期表示で補助操作が閉じていること、展開後のボタンの高さ、SVG とラベルをまとめた領域の中心位置、クリック位置、背景の不透明度が85%から設定変更で65%になること、有効な資料で資料回答が選択されることを検証します。Go の TestDirectRequests は依頼の分割、繰り返し、伝聞を検査します。

Windows x64 の Release ビルドで自動テストを実行し、折りたたみ、クリック位置、固定、資料回答、履歴復元が成功。初期表示の小窓 PNG の背景アルファ値は 217/255。模擬の確定字幕を使用し、実際の会話での誤検出率は未測定です。

Ryzen AI 9 HX 370 上の Go ベンチマーク（100ms指定）では質問判定が約66.5µs、検索が約12.5ms。事前読込済みの Qwen3 4B Q4_K_M で研究概要から短い回答を生成した一例では初回表示115ms、生成完了457ms。音声認識の待ち時間は含みません。

## 回答小窓と再利用

WinUI の自動テストでは小窓で長文の自動送り、先頭に戻る動作、透過設定を確認します。新しい質問の後に表示される回答と履歴の一致、CSV と JSON での引用符・改行を含む質問と回答の往復を検証します。

Qwen3 8B Q4_K_M のローカル推論で、同じ測定装置の参考資料を再利用し、直前の会話を変えて比較しました。同じ質問・指示・モデルで JSON 内の資料を会話より先に置くと、初回を除く3回の中央値で最初のテキスト受信は733 msから240 ms、全文の生成は3234 msから2793 msでした。初回はそれぞれ984 msと989 msで、短縮は見られませんでした。計測は推論ワーカー単体です。文字起こし・質問検出や画面の描画時間は含みません。別の資料や質問判定の推論を挟むと再利用できない場合があります。回答の意味の同等性を保証する試験ではありません。

## ウィンドウの順序と生成終了

WinUI の自動検証で、Q&A の編集中にプロンプト、詳細、資料管理、ローカル LLM を開きます。各ウィンドウの所有者と前後関係を確認し、Q&A を再度開いたときに入力が残り、手前に移動することを確認します。テスト時のみ環境変数 LOCAPTIO_VERIFY_GGUF で既存モデルの絶対パスを指定できます。

「python -B live-assist/verify_completion.py」でローカル生成の自動継続、上限の再到達、残りの文脈枠、終了理由の欠落を検査します。Go の TestGenerationLimit は API の通常応答とストリーミングで終了理由 length の扱いと利用量の記録を確認します。

## プルダウンの位置とクリック判定

WinUI 自動検証の stableControls では、推論方式を「質問候補のみ」から「ローカル LLM」に変更し、推論方式とプリセットをそれぞれ開閉してから元に戻します。各段階で上部操作列・推論方式・資料操作列・閉じるボタンの座標とサイズを比較します。メニューを閉じた状態で、各操作の中心に対する WinUI のヒットテスト結果に対応するコントロールが含まれることを確認します。

## 別ウィンドウと操作ボタン

WinUI の自動検証で、上部と手動操作列の各ボタンの高さが 36 DIP にそろい、閉じるボタンがヘッダー右上にあることを確認します。Q&A、プロンプト、詳細、ローカル LLM の XamlRoot が本体と異なること、モデルの選択肢が 5 件あり、プルダウンの内部ボタンも高さ 36 DIP であることを検証します。

## 資料にない質問、逆質問とクリア

Go のテストで、冒頭の通信確認を取り除き、後続のチーム経験の依頼文だけを検出することを確認します。verify_worker.py では「お聞かせ」「ください」が別々に確定する例も検証します。

本体の `--verify-live-assist --verify-assist-qa --verify-assist-local` では Qwen3 4B と研究概要のサンプルを使い、資料回答をオンにしてクリアを操作します。表示、小窓の回答、直近入力が消え、文字起こしと支援が動作中であり、自動保存履歴と資料回答モードを維持していることを確認します。続いて音声確認を含むチーム経験の質問と「最後に何か質問はありますか？」を投入し、資料外の回答例と逆質問を確認します。テストには合成した確定字幕を使い、マイク入力や音声認識の精度は測定しません。

## 資料なしの回答と固定位置

`--verify-live-assist --verify-assist-qa --verify-assist-local` で「機械学習の過学習とは何ですか。」に対してローカル LLM の回答を確認しました。新規カードと復元した一覧末尾のカードで固定ボタンを操作し、対象カードが先頭にあり、表示領域上端とのずれが3ピクセル以内で、保存ファイルにも固定が反映されることを確認しました。verify_worker.py では登録資料の有無にかかわらず通常の AI 回答に資料が渡らないことも検証します。

## 文脈判定と質問履歴

`--verify-live-assist --verify-assist-qa --verify-assist-local` で合成の確定字幕「あなたの研究内容を教えてください。」から研究概要を検索し、試行回数を30%削減した旨の回答と途中表示を確認。テスト機の読み込み済み Qwen3-4B での一例はローカル推論開始から初回出力まで142 ms、確定字幕を渡してから回答確認まで656 ms。「その研究についてもう少し詳しく。」は文脈判定を含め877 ms でした。実音声の認識時間やモデルの初回ロードは含みません。

`--verify-live-assist --verify-assist-restore` で別プロセスから検証用履歴5件を読み戻し、推論を開始せずに質問と回答を復元できました。実際のユーザー履歴には触れません。Go のテストと verify_worker.py で分割字幕の結合、文脈判定後の検索、案内除外を確認しました。

## Windows の音声ソースと開始ボタン

--verify-windows-start で本体の「開始」を操作し、音声設定完了後の Windows 字幕への接続、停止、開始ボタンの再有効化を確認します。テスト機で AudioSourceMenuFlyoutSubItem、SystemAudioMenuFlyoutItem、MicrophoneMenuFlyoutItem を確認。PC 音声のみで開始し、テスト後にマイクを元のオンに戻して状態を再読込しました。旧設定メニューの実機は未検証です。

## 混合字幕・資料回答・最前面表示

実機で `--verify-windows-start --with-assist` を実行しました。開始時に Windows のシステム音声がオフからオンになりマイクもオンであること、本体が Windows 字幕に接続し PC 用 Whisper パイプラインを作成しないこと、発話ログが非表示になること、停止後の開始ボタン復帰を確認しました。テスト後は検証用プログラムが元の設定を復元しました。

`--verify-live-assist --verify-assist-qa` では混合入力の登録回答、最前面表示と本文の一致、本体左右の幅調整・復元と文字拡大、Whisper 用のマイク入力の経路を合成字幕で確認します。小窓の実マウス移動、実通話での同時発話・検出率は未測定です。

`--verify-live-assist --verify-assist-local` ではサンプル資料に記載した試行回数の削減率と参考資料の表示を検証します。読み取り処理は独立に、文字入り PDF、DOCX のテスト用 Word XML、UTF-8 TXT から文字列を取り出して確認しました。画像の文字認識はありません。

## Q&A 版の追加検証

- dotnet run --project src/Tests -- --assist-questions で表の取り込みと下書きを検証。Go の単体テストと verify_worker.py で原文表示時の通信抑止、AI 調整・補完を検証。
- Locaptio.exe --verify-live-assist --verify-assist-qa --verify-assist-local でサンプルを登録・再読込し、字幕の言い換え、訂正、ローカル生成、面接講評を確認。実際の面接音声や外部の有料 API は使用していません。
- 以下の過去の測定とハッシュ値は当時のビルドのものです。

## 本体パネル版の追加検証

本体の「開始」「停止」の隣から支援を切り替えます。本体と支援欄が同じ XamlRoot にあること、暫定字幕を除外して確定した2問を表示すること、ライブ要約との同時配置、字幕表示中に本体が最小化されないこと、パネルを閉じても文字起こしと録音を維持することを確認しました。Go ワーカーを含む x64 Release 版で実施しています。ローカル回答はモデルの準備を含む1回の測定で17.9秒でした。

- --verify-live-assist と任意の --verify-assist-local で本体への統合とローカル回答を確認できます。
- --verify-recording-ui --with-assist はテスト用プロセスだけを音源にして、録音を維持したままパネルを閉じます。
- --verify-output-routing --with-assist はスピーカーとヘッドホンの切り替えを模擬します。実デバイスの既定設定は変更しません。
- --verify-video --with-assist はテスト用の自ウィンドウを録画して支援の終了と動画保存を確認します。

実機のマイク、Bluetooth ヘッドホンと Windows ライブキャプションを同時に使った連続試験は未実施です。以下の測定結果とハッシュは前回の独立ウィンドウ版の記録です。本体パネル版の SHA-256 は配布フォルダー内の SHA256SUMS.txt を参照してください。

## 初回試験版

2026-12-15、Windows x64、Ryzen AI 9 HX 370。ベースは origin/main db2ec32。作業開始時は差分なし。ローカル main は66コミット古かったため更新せず、リモート先端から codex/live-assist を分岐しました。既存版と同じ製品バージョン・インストール先・アプリIDを持つ未署名試験版です。導入済みの環境を保持するには ZIP を別フォルダーに展開してください。

## 実測

|検査|結果|条件|
|---|---:|---|
|旧版の入力待機まで|1,051 ms / 116,137,984 bytes|Release、--verify-caption-behavior、WaitForInputIdle 直後の WorkingSet64|
|変更後の入力待機まで|496 ms / 115,875,840 bytes|同じ手順、Live Assist 停止中|
|質問候補の表示まで|182 ms|合成した日本語 CaptionUpdate の確定から WinUI カード生成のポーリング検出まで|
|ローカル回答表示まで|6,749 ms|上記の後、面接練習、モデル準備と検索を含む。前のビルドでは11,038 ms|
|ローカル要約の生成|381 ms|Qwen3-4B-Q4_K_M、llama.cpp GPU。Python に直接投入し準備時間を除外|
|Go ルール判定|12.764 µs/op|日本語の質問2件、52,215回|
|Go 資料検索|9.102 ms/op|同じサンプルを10回連結した資料100件、78回、約2.29 MB/op|

入力待機と最新ビルドの表示は各1回で、キャッシュや実行順の影響があります。高速化や無劣化の証明には使えません。音声終了からの遅延や実画面の描画完了は計測していません。ローカル回答は目標5秒を超えました。日本語の質問を2つに分割でき、登録した「研究/概要」の試行回数30%削減を回答と要約に保持しました。品質の統計評価は未実施です。

## 試験結果

- dotnet build src/WinUI -c Release -p:Platform=x64 -p:LiveAssist=true 成功、警告0、エラー0。既存 WinUI の --verify-caption-behavior と --verify-settings-preparation が合格。--verify-live-assist --verify-assist-local で暫定字幕抑制、確定字幕、Go IPC、ルール表示、資料参照、ローカル推論を確認しました。
- src/Tests の標準実行、--storage、--features、--transcript-tools、--windows-language、--text-tools、--timing、--realtime-isolation で終了コード0。既存の全オプションを網羅していません。
- go vet と go test の9テストが合格。質問、重複・訂正・件数上限、モード別指示、トリガー、日本語検索、SSE・通常JSON、キャンセル、月次利用量、文脈圧縮、429・401 を検査しました。
- python live-assist/verify_worker.py <ワーカーのパス> で梱包先の exe に入力しました。ループバックのモックに1回だけ送信。入力100、うちキャッシュ20、出力10の模擬値に対して設定単価から0.00011を算出し、再起動後の上限停止とプレビューを確認。実際の料金ではありません。
- ポータブル ZIP の本体・Go・Python・PdfPig・利用案内を確認。Inno Setup コンパイル成功。インストール・更新・アンインストールは未実施です。

## 残る検証

実 API のキー認証・課金・速度、モデル一覧、暗号化キーの保存復元、実際の Windows Live Captions からの連続利用、各ファイル形式の抽出精度、ワーカー強制終了後の再起動、話者別の長時間試験、全モードの精度、同じ日本語音声を流したときの CPU、GPU、VRAM、RAM と認識遅延の比較は未検証です。機能上の制限と今後の改善は [利用方法と設計](live-assist.md) に記載しています。

## 変更ファイル

- live-assist/ の go.mod、main.go、provider.go、usage.go、assist_test.go、verify_worker.py
- src/WinUI/ の AssistWorker.cs、AssistLibrary.cs、LiveAssist.cs、MainWindow.xaml、MainWindow.xaml.cs、SettingsNavigation.cs、SettingsPreparationVerification.cs、Locaptio.WinUI.csproj
- src/Core/AI/LocalLlmBackend.cs、inference/llm_worker.py、scripts/build-portable.ps1
- README.md、CHANGELOG.md、THIRD_PARTY_NOTICES.md、docs/live-assist.md、docs/live-assist-validation.md、docs/Apache-2.0.txt、docs/GO-LICENSE.txt

## 成果物 SHA-256

- ZIP 8bc387891d3d56c84a7af688380f879fb030750ac9175f5479b4529a7a037a90
- Setup d669dcd4235b7c2c546e559f6d6a4b1d3e452ee583ceece644b8edb68fbcabe0
