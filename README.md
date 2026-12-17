# CursorClip

> A fast, cursor-anchored, encrypted clipboard manager for Windows 10/11 featuring a WebGL2 Liquid Glass UI, offline OCR (Windows OCR & PP-OCRv6 ONNX), in-place text/image/color editing, and snippets.

Windows 10 / 11 向けの **カーソル位置出現型・ローカル暗号化 DB クリップボードマネージャー**（.NET 8 + WPF + WebView2 Acrylic + React 19 / WebGL2 Liquid Glass）。

---

## 主な特長

### 1. カーソル位置に瞬時出現＆片手操作
- **カーソル位置ポップアップ**: ホットキー（既定 `Alt+V`）でマウスカーソル（またはアクティブキャレット）直下の 1 行目にパネルを瞬時表示（マルチモニタ・DPI スケーリング・画面端クランプ対応）。
- **片手ホールド即貼り付け**: `Alt` を押したまま `V`（`Shift+V` で逆順）で候補を選び、キーを離した瞬間に元のアプリへ即貼り付け。軽く `Alt+V` を押すとパネルが開いたままになり、検索や `Space` プレビューへそのまま移行可能。
- **複数選択まとめて貼り付け**: `Shift` / `Ctrl` で複数選択し、テキスト結合または連続貼り付け。複数画像も事前並列プリロード＋PNG 再エンコード回避＋Win32/UI Automation フォーカス維持で元の貼り付け先へ確実に貼り付け。
- **Space 拡大プレビュー**: `Space`（検索欄入力中は `Ctrl+Space`）で右側に拡大プレビューを展開し、長文・画像・OCR テキストを確認。

### 2. Liquid Glass UI（ライト／ダーク＆アニメーション強度切替）
- **Windows 11 Acrylic ＋ WebGL2 屈折ガラス**: 透明感のある Light Crystal（既定）と Dark Glass をワンクリック切替。
- **アニメーション強度 3 段階（`弱 / 中 / 強`）**: 設定画面からリアルタイムに弾力・ホバー膨張・引っ張り伸縮の強さを切り替え可能。

### 3. 高速全文検索（10 万件対応）＆オフライン OCR
- **SQLite FTS5 (`trigram`) 全文検索**: テキスト・画像内 OCR テキスト・URL タイトル/説明を日本語部分一致で高速検索。
- **種類別キーボード絞り込み ＆ 文字数スライダー**: `Alt+T`（または `Ctrl+T`）→ `I`（画像）/ `U`（URL）/ `C`（色）/ `F`（ファイル）/ `T`（テキスト）/ `A`（すべて）。
- **選べる 2 種類のオフライン OCR**:
  - **Windows 標準 (`Windows.Media.Ocr`)**: 追加モデル不要・超高速（2〜3 倍アップスケール・余白付加・ダークモード自動反転・日本語スペース除去の前処理付き）。
  - **PP-OCRv6 ONNX (`RapidOcrNet` + `OnnxRuntime`)**: 日本語・英数字・ダーク UI に強い高精度オフライン認識（設定画面または `install.ps1` から SHA-256 検証付きで自動取得）。

### 4. その場編集・画像アノテーション・スポイト・スニペット
- **`Ctrl+C` 2 回連打で即編集**: コピー直後にテキスト／画像／カラー編集モーダルを即起動。
- **テキストのその場編集 (`E`)**: トリム・空行削除・1 行化・日本語 OCR 空白除去・全空白削除・大小文字変換。
- **画像のその場編集 (`E`)**: フリーハンドペン・矢印・テキスト・ハイライト・モザイク・ぼかし・切り抜き・リサイズ・PNG / JPEG / WebP 圧縮変換（0ms ローカル Canvas 編集＋SkiaSharp 書き出し）。
- **画面キャプチャ OCR (`S`) ＆ 拡大鏡スポイト (`C`)**: 画面上の任意領域からテキスト抽出、またはピクセル採色して HEX / RGB / HSL / OKLCH 変換。
- **URL カード ＆ 最近のファイル**: OGP タイトル・説明・ファビコン自動取得（`R` でブラウザ起動）。監視フォルダの最新ファイルを直接貼り付け＆他アプリへドラッグ＆ドロップ。
- **フォルダ分けスニペット ＆ 穴埋めテンプレート**: `{{name}}` / `{{name:default}}` や組み込み変数（`{{date}}`, `{{time}}`, `{{datetime}}`, `{{clipboard}}`）を貼り付け直前にミニフォーム入力。JSON エクスポート／インポート・同期フォルダ対応。

### 5. プライバシー・セキュリティ設計
- **暗号化 DB**: SQLCipher で履歴 DB（`%LOCALAPPDATA%\CursorClip\history.db`、`PRAGMA user_version` 管理）を暗号化し、暗号鍵（`key.dpapi`）は **Windows DPAPI**（`CurrentUser`）で保護。
  - ※ `key.dpapi` は現在の Windows ユーザープロファイル・PC に紐づくため、別 PC や別アカウントへコピーしても復号できません。既存 DB がある状態で鍵ファイルが欠落・復号不能な場合は、データを上書きせず起動を停止して保護します。
  - ※ `settings.json` が破損した場合は原本を `settings.json.corrupt.*.bak` へ自動退避し、既定設定で安全に起動します。
  - ※ 画像ファイルおよびファビコンは `%LOCALAPPDATA%\CursorClip\blobs\` / `favicons\` に個別ファイルとして保存されます（SQLCipher DB 本体とは別管理）。
- **外部通信の挙動（URL メタデータ取得）**: URL コピー時のタイトル／OGP／ファビコン自動取得（既定 ON・プライベート IP/ローカルホストは SSRF 対策で拒否）を除き、履歴テキストや画像が外部送信されることはありません。完全オフライン運用する場合は **設定 → プライバシー →「URL のタイトルと説明を取得」を OFF** にしてください（PP-OCRv6 ONNX モデル初回取得時のみ ModelScope へ HTTPS 接続します）。
- **自動除外**: 主要パスワード管理アプリ（1Password / Bitwarden / KeePassXC 等）および Windows 機密クリップボード形式（`ExcludeClipboardContentFromMonitorProcessing` / `CanIncludeInClipboardHistory`）を自動でスキップ。
- **画面共有用「一時履歴モード」**: ON の間は通常履歴・ピンを隠し、一時モード中の URL メタデータ自動取得も行いません。OFF にすると一時履歴と一時画像（`%TEMP%\CursorClip_Ephemeral`）を破棄して元の履歴へ復帰します（異常終了で残った孤立ファイルも次回起動時に自プロセス管理分のみ自動回収します）。

---

## 主要キーボードショートカット

| キー | 動作 |
|---|---|
| `Alt+V`（変更可） | カーソル位置にパネルを表示（長押し＋`V` 連打でホールド即貼り付け） |
| `Ctrl+C` × 2 回連打 | 直前のコピー内容でその場編集モーダルを即起動 |
| `Ctrl+F` | 検索欄へ即フォーカス |
| `Space` / `Ctrl+Space` | 拡大プレビューを開閉 |
| `E` / `Alt+E` | 選択中アイテムをその場編集（テキスト・画像・色） |
| `P` / `Alt+P` | ピン留め切替 |
| `S` / `Alt+S` | 画面キャプチャ OCR |
| `C` / `Alt+C` | 画面スポイト（カラー取得） |
| `R` / `Alt+R` | URL を既定ブラウザで開く |
| `Alt+T` → `I/U/C/F/T/A` | 種類別フィルタ（画像 / URL / 色 / ファイル / テキスト / すべて） |
| `Shift` / `Ctrl` + 選択 → `Enter` | 複数選択まとめて貼り付け |
| `Esc` | パネル／モーダルを閉じる |

---

## 動作要件

- **OS**: Windows 10 (19041+) / Windows 11 (x64)
- **ランタイム**: Microsoft Edge WebView2 Runtime（Windows 11 標準搭載）
- **ソースからビルドする場合**:
  - [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
  - Node.js `22.12+` ＆ `pnpm`

---

## ビルド・テスト・インストール

```powershell
# 1. フロントエンド (Liquid Glass UI) のビルド
Push-Location src\CursorClip.Ui
pnpm install
pnpm build
Pop-Location

# 2. .NET ソリューションのビルド（Release）
.\scripts\dotnet.ps1 build CursorClip.sln -c Release

# 3. 全自動テスト実行（Core / Storage / Platform）
.\scripts\dotnet.ps1 test CursorClip.sln

# 4. 開発起動（システムトレイ常駐、Alt+V で表示）
.\scripts\dotnet.ps1 run --project src\CursorClip.App\CursorClip.App.csproj
# 起動直後にパネルも表示する場合
.\scripts\dotnet.ps1 run --project src\CursorClip.App\CursorClip.App.csproj -- --show
```

### 自己完結ビルドのインストール＆Windows 自動起動登録

```powershell
# UI ビルド → ステージング発行 → PP-OCRv6 ONNX モデル取得 → DB/鍵/設定の事前バックアップ＆ディレクトリ切替 → スタートメニュー＆自動起動登録 → 起動完了シグナル検証（失敗時自動ロールバック）
.\scripts\install.ps1

# オプション: 自動起動なし / 起動なし / ONNX モデル取得スキップ
.\scripts\install.ps1 -NoAutoStart -NoLaunch -SkipOnnxModels
```

インストール先: `%LOCALAPPDATA%\CursorClip\app\CursorClip.App.exe`

---

## ドキュメント

- 機能仕様: [docs/FEATURE_SPEC.md](docs/FEATURE_SPEC.md)
- アーキテクチャ設計: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- WebView2 RPC ブリッジ契約: [docs/UI_BRIDGE_CONTRACT.md](docs/UI_BRIDGE_CONTRACT.md)
- インタラクティブ機能ガイド（ブラウザで単体表示可能）: [docs/tutorial.html](docs/tutorial.html)

---

## ライセンス

[MIT License](LICENSE)

サードパーティライブラリおよびモデルの帰属表示は [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) を参照してください。
