# OCR ファイル管理システム

ファイルを OCR にかけ、**実行履歴と読み取り結果を SQL Server に蓄積して管理する**システムです。

| 要件 | 対応する機能 |
| --- | --- |
| ① ファイルを選択して手動実行 | 「① ファイル選択 OCR」画面（複数選択・ドラッグ＆ドロップ・アップロード・パス指定） |
| ② 指定フォルダ配下を全件実行 | 「② フォルダ一括 OCR」画面（サブフォルダ／拡張子フィルタ／事前件数確認／中止） |
| ③ 履歴と結果を記録 | 「③ 履歴と結果」画面＋SQL Server の 8 テーブル（ジョブ・明細・ページ本文・行座標・ログ） |

**同じ機能を 3 つの入口から使えます。** どれを使っても同じデータベース・同じ OCR エンジンを使い、
記録される内容もまったく同じです。

| 入口 | 実体 | 向いている使い方 |
| --- | --- | --- |
| **デスクトップ版** | `OcrFileManager.exe`（WinForms） | この PC で腰を据えて作業する |
| **Web 版** | `OcrFileManager.Web.exe` + React | ブラウザで使う／複数の端末から使う（既定はこの PC のみ） |
| **CLI 版** | `ocrcli.exe` | タスクスケジューラからの夜間一括実行 |

---

## 1. 技術構成

| 項目 | 採用したもの | 理由 |
| --- | --- | --- |
| 言語 / 基盤 | C# 13 / .NET 10 | 指定どおり C# |
| デスクトップ画面 | WinForms | 配布が容易 |
| Web 画面 | **React 19 + TypeScript + Vite** / ASP.NET Core (Minimal API) | 指定どおり React。API と画面を 1 プロセスで配信する |
| データベース | SQL Server 2019 以降（Express 可） | 指定どおり。全文検索は任意（未導入でも LIKE 検索で動作） |
| OCR エンジン | **Windows 標準 OCR**（`Windows.Media.Ocr`） | 追加インストール不要・完全オフライン・日本語対応。API 課金なし |
| PDF のラスタライズ | PDFium（PDFtoImage） | ページ単位で画像化して OCR にかける |

OCR・DB・ジョブ制御はすべて `OcrFileManager.Core` にあり、**デスクトップ版・Web 版・CLI 版で共有**しています。
画面はその薄い入口にすぎないため、3 つの版で挙動が食い違うことがありません。

### 対応ファイル形式

PDF（複数ページ）／TIFF（複数フレーム）／PNG／JPEG／BMP／GIF／HEIF／WebP

---

## 2. フォルダ構成

```
ocr-file-manager/
├─ OcrFileManager.sln
├─ appsettings.json              接続文字列・待ち受けポート・既定値（3 版で共有）
├─ start-web.cmd / start-web.ps1 Web 版の起動スクリプト
├─ stop-web.cmd  / stop-web.ps1  Web 版の停止スクリプト
├─ create-shortcuts.ps1          デスクトップにショートカットを作る
├─ assets/                       アプリとショートカットのアイコン (.ico)
├─ db/                           SQL スクリプト（sqlcmd でも実行可・UTF-8 BOM 付き）
│   ├─ 01_create_database.sql 〜 04_seed_settings.sql
│   ├─ 90_optional_fulltext.sql  （任意）全文検索インデックス
│   └─ 99_drop_all.sql           検証環境の作り直し用
├─ src/
│   ├─ OcrFileManager.Core/      OCR・画像・DB・ジョブ制御（画面から独立）
│   ├─ OcrFileManager.App/       WinForms 本体（OcrFileManager.exe）
│   ├─ OcrFileManager.Web/       ASP.NET Core Web API + React の配信
│   └─ OcrFileManager.Cli/       コマンドライン版（ocrcli.exe）
├─ web/                          React (Vite + TypeScript) のソース
│   └─ src/{api.ts, App.tsx, panels/, components/}
├─ tests/OcrFileManager.Tests/   xUnit（単体 113・DB 結合 21・Web API 17）
├─ samples/                      動作確認用のサンプル
└─ docs/                         設計書（共通／Web 版）
```

---

## 3. セットアップ

### 3-1. 前提

- Windows 10 2004（ビルド 19041）以降 / Windows 11
- .NET 10 SDK（ビルド時）または .NET 10 デスクトップランタイム + ASP.NET Core ランタイム（実行時）
- **Node.js 20 以降**（Web 版の画面をビルドするときのみ）
- SQL Server 2019 以降（SQL Server Express で可）
- OCR 言語パック（日本語 Windows なら既定で導入済み。`ocrcli languages` で確認できます）

### 3-2. 接続先の設定

`appsettings.json` を環境に合わせます（既定は `.\SQLEXPRESS`）。

```json
{
  "connectionString": "Server=.\\SQLEXPRESS;Database=OcrFileManager;Integrated Security=true;TrustServerCertificate=true;Encrypt=true",
  "uploadFolder": "",
  "webPort": 5290
}
```

`Database=` に別名を指定すると、その名前でデータベースが作られます。

### 3-3. データベースの作成

次のどれかで作成します。**再実行しても既存データは消えません**（不足分だけ作成します）。

- デスクトップ版 / Web 版を起動し、確認ダイアログで「OK」
- 各アプリの「設定」画面 →「DB を初期化」
- `ocrcli init-db`
- sqlcmd で手動実行（スクリプトが UTF-8 のため `-f 65001` が必要です）

```bash
sqlcmd -S .\SQLEXPRESS -E -b -f 65001 -i db\01_create_database.sql
sqlcmd -S .\SQLEXPRESS -E -b -f 65001 -i db\02_create_tables.sql
sqlcmd -S .\SQLEXPRESS -E -b -f 65001 -i db\03_create_procedures.sql
sqlcmd -S .\SQLEXPRESS -E -b -f 65001 -i db\04_seed_settings.sql
```

### 3-4. ビルド

```bash
dotnet build OcrFileManager.sln -c Release
```

出力先:

```
src\OcrFileManager.App\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\OcrFileManager.exe
src\OcrFileManager.Cli\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\ocrcli.exe
src\OcrFileManager.Web\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\OcrFileManager.Web.exe
```

配布するときは、この出力フォルダ一式（`appsettings.json` を含む）をそのままコピーしてください。

---

## 4. デスクトップのショートカット

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File create-shortcuts.ps1
```

デスクトップに次の 3 つを作ります（`-Remove` を付けると削除、`-Configuration Debug` で Debug ビルドを対象にできます）。

| ショートカット | 実体 | 動き |
| --- | --- | --- |
| 🔵 OCR ファイル管理システム | `OcrFileManager.exe` | デスクトップ版を起動 |
| 🟢 OCR ファイル管理システム Web版 起動 | `start-web.cmd` | サーバーを起動し、既定のブラウザで開く |
| 🔴 OCR ファイル管理システム Web版 停止 | `stop-web.cmd` | 起動中のサーバーを停止（コンソールで Ctrl+C でも可） |

アイコンは `assets/` の 3 ファイル（`ocr-app.ico` / `ocr-web-start.ico` / `ocr-web-stop.ico`）を使い、
`OcrFileManager.exe`・`ocrcli.exe`・`OcrFileManager.Web.exe` にも同じものを埋め込んでいます。

---

## 5. Web 版の起動

### 5-1. いちばん簡単な方法

リポジトリ直下の **`start-web.cmd` をダブルクリック**します。

```bash
start-web.cmd
```

このスクリプトが次を順に行い、既定のブラウザで画面を開きます。

1. `web/node_modules` が無ければ `npm install`
2. `npm run build`（React を `src/OcrFileManager.Web/wwwroot` へ出力）。
   **`web/src` などのソースが出力より新しいときだけ**実行するので、2 回目以降は数秒で立ち上がります
3. `dotnet run`（ASP.NET Core が API と画面の両方を配信）

オプション:

```bash
start-web.cmd -Force            画面を必ずビルドし直す
start-web.cmd -SkipBuild        画面のビルドを省く
start-web.cmd -Port 5300        ポートを変える
start-web.cmd -NoOpen           ブラウザを自動で開かない
```

停止は、起動したコンソールで **Ctrl+C**、またはデスクトップの「Web版 停止」ショートカット
（`stop-web.cmd`）を使います。

### 5-2. 手動で起動する

```bash
cd web
npm install
npm run build
cd ..
dotnet run --project src/OcrFileManager.Web/OcrFileManager.Web.csproj -c Release -- --open
```

ビルド済みの実行ファイルから起動する場合:

```bash
src\OcrFileManager.Web\bin\x64\Release\net10.0-windows10.0.19041.0\win-x64\OcrFileManager.Web.exe --open
```

起動後のアドレスは **http://localhost:5290/** です（`appsettings.json` の `webPort` で変更できます）。

### 5-3. 画面を直しながら開発する

API とフロントを別々に立てると、保存した瞬間に画面へ反映されます。

```bash
# 端末 1: API
dotnet run --project src/OcrFileManager.Web/OcrFileManager.Web.csproj

# 端末 2: 画面 (http://localhost:5173/ を開く。/api は API へ転送されます)
cd web
npm run dev
```

### 5-4. セキュリティ（重要）

この Web 版は **サーバー上の任意のパスを OCR でき、フォルダも参照できます**。
そのため既定では **ループバック（127.0.0.1 / ::1）だけ**で待ち受け、他の端末からのアクセスは 403 で拒否します。

社内の他 PC からも使いたい場合は `--allow-remote` を付けて起動しますが、
**認証機構は持っていません**。信頼できるネットワークに限定し、必要ならリバースプロキシ側で認証をかけてください。

```bash
OcrFileManager.Web.exe --allow-remote --port 5290
```

---

## 6. 使い方（画面。デスクトップ版・Web 版で共通）

### ① ファイル選択 OCR

- **Web 版**は 2 通りの指定ができます。
  - *この画面からアップロードする*：ドラッグ＆ドロップまたはクリックで選択。
    アップロードされたファイルは `uploadFolder`（既定は実行ファイル隣の `uploads`）へ日付フォルダ付きで保存され、そこを原本として記録します。
  - *サーバー上のパスを指定する*：実行中の PC 上のパスを 1 行 1 件で入力します（デスクトップ版と同じ動き）。
- **デスクトップ版**はファイル選択ダイアログ、一覧へのドラッグ＆ドロップ、
  `OcrFileManager.exe <ファイル> ...` の起動引数（エクスプローラーの「送る」）に対応します。
- 実行すると進捗バーとログが動き、終了後に結果一覧と OCR 結果テキストが出ます。

### ② フォルダ一括 OCR

1. 対象フォルダを指定します（Web 版は「参照...」でサーバー上のフォルダをたどれます）。
2. サブフォルダの有無、対象拡張子、強制再実行、言語を指定します。
3. 「対象を数える」で件数・容量・拡張子別内訳・対象外ファイルを先に確認できます。
4. 「OCR 実行」で開始。「中止」でいつでも止められます（中止も履歴に残ります）。
5. よく使う条件は「この条件を登録」で保存し、次回は一覧から呼び出せます。

**同じ内容のファイルは 2 回目以降スキップされます**（内容の SHA-256 が前回と一致し、かつ前回成功している場合）。
フォルダを丸ごと再実行しても、増えた分・変わった分だけが処理されます。

### ③ 履歴と結果

- 上段：ジョブ履歴（期間・種別・状態・キーワードで絞り込み、CSV 出力）
- 中段：ファイル単位の明細（成功／失敗／スキップ、ページ数、文字数、所要秒、エラー内容）
- 下段：OCR 結果テキストとジョブログ
- 「選択を再OCR」でその場で再実行、「テキスト一括」でジョブ内の全結果をまとめて取得

### 管理台帳 / 全文検索 / 設定

- **管理台帳**：登録済みファイルの一覧（最新状態・OCR 回数・最終 OCR 日時）と再 OCR、原本のプレビュー
- **全文検索**：蓄積した本文を空白区切りの AND 検索。該当語を色付きで表示
- **設定**：言語、PDF の DPI、画像の上下限、同時処理数、対象拡張子、保持日数などの変更。
  接続テスト・DB 初期化・古い履歴の削除もここから行います。
  **ここでの変更は `mst_setting` に保存されるため、3 つの版すべてに反映されます。**

---

## 7. 使い方（CLI）

タスクスケジューラからの夜間実行を想定しています。

```bash
ocrcli init-db                                  # DB を作成 / 更新
ocrcli languages                                # 利用できる OCR 言語
ocrcli settings                                 # 現在の設定

ocrcli file "C:\scan\a.pdf" "C:\scan\b.tif"     # ① ファイル指定
ocrcli folder "C:\scan" --ext ".pdf;.tif"       # ② フォルダ一括
ocrcli folder "C:\scan" --force --no-recursive

ocrcli history --top 20 --out history.csv       # ③ 履歴
ocrcli items 12 --out items.csv                 # ジョブの明細
ocrcli text 34 --out result.txt                 # 結果テキスト
ocrcli search "請求書 合計"                      # 本文検索
ocrcli docs --keyword 2026                      # 管理台帳
ocrcli purge --days 365                         # 古い履歴の削除
```

終了コード：`0` 成功 / `3` 一部失敗あり / `1` 失敗 / `130` 中止 / `2` 引数エラー。

```bash
schtasks /Create /SC DAILY /ST 22:00 /TN "OCR夜間バッチ" /TR "\"C:\app\ocrcli.exe\" folder \"C:\scan\""
```

---

## 8. Web API

画面は下記の API だけを使っています。外部システムからの呼び出しにも使えます（ループバック限定）。

| メソッド | パス | 用途 |
| --- | --- | --- |
| GET | `/api/health` | 接続状態・スキーマ有無・OCR 言語一覧 |
| POST | `/api/database/initialize` | DB の作成 / 更新 |
| GET / PUT | `/api/settings` | 実行時パラメータ |
| GET / POST / DELETE | `/api/watch-folders` ほか | 監視フォルダの登録 |
| GET | `/api/browse?path=` | サーバー上のフォルダ参照 |
| POST | `/api/scan/preview` | ②の事前件数確認 |
| POST | `/api/jobs/files` | ①（サーバーパス指定） |
| POST | `/api/jobs/upload` | ①（アップロード、multipart） |
| POST | `/api/jobs/folder` | ② |
| POST | `/api/jobs/rerun` | 再実行 |
| GET | `/api/runs/{runId}` | 実行状況のスナップショット |
| GET | `/api/runs/{runId}/events` | **進捗の実況（Server-Sent Events）** |
| POST | `/api/runs/{runId}/cancel` | 中止 |
| GET | `/api/jobs` `/api/jobs/{id}/items` `/api/jobs/{id}/logs` | ③履歴 |
| GET | `/api/items/{id}/text` `/api/items/{id}/pages` | 結果テキスト・ページ |
| GET | `/api/documents` `/api/documents/{id}/text` | 管理台帳 |
| GET | `/api/search?keyword=` | 全文検索 |
| GET | `*/export.csv` `*/text.txt` | CSV / テキストのダウンロード |
| POST | `/api/history/purge` | 履歴のパージ |

実行は **runId で管理される非同期ジョブ**です。ブラウザを閉じても処理は続き、
再度開くと `/api/runs/{runId}` と SSE で途中から追えます。

---

## 9. テスト

```bash
dotnet test
```

| 区分 | 件数 | 内容 |
| --- | --- | --- |
| 単体 | 113 | テキスト整形、画像サイズ計算、DPI 決定、フォルダ走査、設定、SQL スクリプト分割、CSV 出力、OCR 処理フロー |
| DB 結合 | 21 | 検証用 DB `OcrFileManagerTest` を自動作成し、実際の SQL Server に対して実行 |
| Web API | 17 | ASP.NET Core を実際に起動し、HTTP 経由で ①②③・アップロード・検索・CSV・エラー応答を検証 |

合計 **151 件**。SQL Server に接続できない環境では DB 結合と Web API のテストは自動的に何もせず通過します。
接続先を変えたい場合は環境変数 `OCRTEST_CONNECTION` を設定してください。

---

## 10. 補足

- `db/90_optional_fulltext.sql` は任意です。SQL Server に Full-Text Search が入っている場合のみ、
  全文検索インデックスと `sp_ocr_search_text_ft` を作ります。**未導入でも通常の検索は動きます**。
- アプリが異常終了して「実行中」のまま残ったジョブは、次回起動時（Web 版は `/api/health` 呼び出し時）に
  「中止」として整えられます。
- OCR の精度は Windows 標準 OCR の性能に依存します。スキャン画質が低い場合は、
  設定の「PDF ラスタライズ DPI」を上げる、「画像の下限 (px)」を上げる、といった調整が有効です。
