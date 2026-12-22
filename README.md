<h1 align="center"><img src="docs/images/hero.webp" alt="Locaptio — PCの音を、その場で字幕に。翻訳も録音も。" width="100%"></h1>

<p align="center">
  <a href="https://github.com/Kou-256/Locaptio/releases/latest"><img src="https://img.shields.io/badge/Windows%E7%89%88%E3%82%92%E3%83%80%E3%82%A6%E3%83%B3%E3%83%AD%E3%83%BC%E3%83%89-1f7a80?style=for-the-badge" alt="Windows版をダウンロード" /></a>
  <a href="https://locaptio.vercel.app"><img src="https://img.shields.io/badge/%E5%85%AC%E5%BC%8F%E3%82%B5%E3%82%A4%E3%83%88-10282d?style=for-the-badge" alt="公式サイト" /></a>
</p>
<p align="center">日本語 ・ <a href="README.en.md">English</a> ・ <a href="docs/guide.md">詳しい説明</a> ・ <a href="https://github.com/Kou-256/Locaptio/issues">Issues</a></p>

動画や会議の音声を、PCの中で文字起こしして字幕にするWindows 11アプリです。翻訳、録音、画面録画、要約までこれひとつでできます。

<img src="docs/images/flow.webp" alt="音を聞き取り、字幕と翻訳を表示し、録音や文字起こしとして残す" width="100%">

## できること

### 聞きながら読む

![英語の音声を日本語に翻訳している画面](website/public/assets/screens/translate.webp)

- 日本語・英語・イタリア語・スペイン語の文字起こしと翻訳
- PCの音声、マイク、指定したアプリ、PC音声＋マイクの同時入力
- 画面に浮かぶ字幕。配置・色・大きさ・透明度を変更できます

### 録って見返す

| 録画に字幕を重ねて再生 | 話しながらAI要約 |
| --- | --- |
| ![録画の見直し画面](website/public/assets/screens/video-review.webp) | ![ライブ要約の画面](website/public/assets/screens/live-summary.webp) |
| 文章をクリックすると、その場面へ移動します。 | 要点・決定事項・TODOを、録音中にまとめます。 |

| 録音を検索して聞き直す | 録画する画面を選ぶ |
| --- | --- |
| ![録音の検索と再生](website/public/assets/screens/playback-search.webp) | ![録画対象の選択画面](website/public/assets/screens/record-picker.webp) |
| 言葉で検索し、見つけた発話から再生します。 | 画面全体・ウィンドウ・範囲を選べます。 |

TXT・SRT・VTT、WAV・MP3・M4A、字幕付きMP4で保存できます。手持ちの音声・動画ファイルの文字起こしもできます。

<details>
<summary><b>試験機能：Live Assist</b></summary>
<br>

面接やオンライン会議の字幕から質問を見つけ、自分の資料やローカルAIで回答案を表示します。既定では停止しています。APIを選んで許可した場合は、発話・履歴・関連資料を指定先に送ります。詳しくは[Live Assistの説明](docs/live-assist.md)をご覧ください。

</details>

## はじめかた

1. [最新のRelease](https://github.com/Kou-256/Locaptio/releases/latest)から `Locaptio-Setup-*-x64.exe` をダウンロードして実行します。管理者権限は要りません。
2. 話す言語と、文字起こしだけか翻訳もするかを選びます。
3. 「開始」を押し、PCで音声を再生します。

| 項目 | 必要なもの |
| --- | --- |
| OS | Windows 11 24H2以降（x64） |
| 空き容量 | 翻訳やAIを使う場合は10GB以上が目安 |
| GPU / NPU | 任意（CPUだけでも動きます） |

> [!NOTE]
> 開発中の個人プロジェクトです。精度と速度は音声・モデル・PCによって変わります。画面表示は主に日本語です。

## プライバシー

通常の文字起こし・翻訳・要約はPCの中で行い、クラウドAPIやAPIキーは使いません。モデルの初回ダウンロードと更新の確認では、ネットに接続します。

## もっと詳しく

- [使い方・モデルの選び方・困ったとき](docs/guide.md)
- [リリースノート](docs/release-notes.md) ・ [変更履歴](CHANGELOG.md)
- [ビルド方法](docs/guide.md#開発ビルド) ・ [アーキテクチャ](docs/architecture.md)

## ライセンス

[MIT License](LICENSE)。モデル・依存物は各ライセンスに従います（[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)）。
