# OCR ファイル管理システム Web 版 設計書

作成日: 2026-09-22 / 版: 1.0
（共通部分は [設計書.md](設計書.md) を参照。本書は Web 版に固有の設計だけを扱う）

---

## 1. 方針

**デスクトップ版（WinForms）と同一仕様**の画面を、React で作り直したもの。
仕様を二重に持たないため、**OCR・データベース・ジョブ制御は `OcrFileManager.Core` をそのまま再利用**し、
ASP.NET Core は「Core を HTTP で呼べるようにする薄い層」に徹している。

```
ブラウザ (React 19 + TypeScript)
      │  fetch / EventSource
      ▼
ASP.NET Core (Minimal API)  ← 静的ファイル配信も兼ねる
      │
      ▼
OcrFileManager.Core   ← WinForms 版・CLI 版と同じ
      │
      ├─ Windows.Media.Ocr（Windows 標準 OCR）
      └─ SQL Server（同じデータベース）
```

この構成のため、**どの版で実行しても `ocr_job` 以下に残る記録はまったく同じ**になる。
設定（`mst_setting`）も共有なので、Web 版で DPI を変えればデスクトップ版にも効く。

### なぜ Node.js ではなく ASP.NET Core なのか

OCR エンジンに Windows 標準 OCR（WinRT）を使っており、これは .NET の Windows 向け TFM からしか呼べない。
Node.js でバックエンドを作ると OCR エンジンを別物（tesseract.js 等）に替えることになり、
**同一仕様**という要件（＝同じ入力に同じ結果）を満たせなくなる。
フロントエンドの指定は React なので、そこだけを React にして要件を両立させた。

---

## 2. プロジェクト構成

| 場所 | 役割 |
| --- | --- |
| `src/OcrFileManager.Web/Program.cs` | 起動・待ち受け・ループバック制限・SPA フォールバック |
| `src/OcrFileManager.Web/Contracts.cs` | 要求 / 応答 DTO（TypeScript 側の型と 1 対 1） |
| `src/OcrFileManager.Web/Services/OcrWebContext.cs` | Core 一式の保持（WinForms 版の `AppServices` 相当） |
| `src/OcrFileManager.Web/Services/JobRunRegistry.cs` | 実行中ジョブの管理と進捗配信 |
| `src/OcrFileManager.Web/Endpoints/*.cs` | エンドポイント定義（System / Job / History） |
| `web/src/api.ts` | API クライアントと型定義 |
| `web/src/useJobRun.ts` | SSE で進捗を受け取るフック |
| `web/src/panels/*.tsx` | 6 つの画面（①②③・管理台帳・全文検索・設定） |
| `web/src/components/*.tsx` | 共通部品（トースト・パネル・状態バッジ・フォルダ選択） |

`npm run build` の出力先は `src/OcrFileManager.Web/wwwroot`。
`dotnet run` だけで API と画面の両方が立ち上がる（別プロセスを用意しなくてよい）。

---

## 3. 実行と進捗（Web 固有の設計）

デスクトップ版は「画面が実行を抱えたまま待つ」で済むが、Web ではブラウザを閉じても処理が続く。
そのため **実行を `runId` で管理する**設計にした。

```
POST /api/jobs/folder          →  { runId }        ここで即座に返る（処理はバックグラウンド）
GET  /api/runs/{runId}/events  →  SSE で進捗を実況
GET  /api/runs/{runId}         →  スナップショット（再接続・リロード時）
POST /api/runs/{runId}/cancel  →  中止
```

### JobRunRegistry

- `Start()` が `JobRun` を作り、`Task.Run` で `OcrJobService` を回す
- 進捗（`IProgress<JobProgress>`）は `JobRun` 内のバッファ（最大 3,000 件）へ溜めつつ、購読者へ配る
- SSE の購読を始めると **まずバッファを流し、その後に実況へ切り替える**ので、
  途中から開いても最初からのログが見える
- 完了時は `done`（成功）または `error`（失敗・中止）イベントを送って購読を閉じる
- 完了済みの実行は 50 件まで保持し、古いものから捨てる

### クライアント側（`useJobRun`）

`EventSource` で購読し、`progress` / `done` / `error` を処理する。
接続が切れた場合（データの無い `error` イベント）は `/api/runs/{runId}` を取りに行き、
すでに終わっていれば結果を確定させる。これにより、**一時的な切断で進捗表示が固まらない**。

---

## 4. ①ファイル選択のふるまい

ブラウザはセキュリティ上、`<input type="file">` から**ローカルの絶対パスを取得できない**。
そのため Web 版では 2 つの入口を用意した。

| モード | 動き | 記録されるパス |
| --- | --- | --- |
| アップロード | ブラウザから送信 → `uploadFolder/yyyyMM/` に保存 → その保存先を OCR | 保存先のパス |
| サーバーパス指定 | 入力されたパスをそのまま OCR（デスクトップ版と同じ） | 指定したパス |

アップロードは同名ファイルがあっても上書きせず `_2`, `_3` と連番を付ける。
OCR 対象外の拡張子は保存せず、応答の `rejected` で画面に知らせる。

アップロードの上限は 2GB（`FormOptions.MultipartBodyLengthLimit` と Kestrel の
`MaxRequestBodySize` を合わせて設定）。

---

## 5. ②フォルダ指定のふるまい

ブラウザにはフォルダ選択ダイアログが無いため、**`/api/browse` を使う簡易フォルダブラウザ**を用意した。

- 引数なし → ドライブ一覧（`DriveInfo.GetDrives()` の Ready なもの）
- `path` 指定 → そのフォルダのサブフォルダ一覧と、直下にある対象ファイル数
- 読み取れないフォルダは 400 で理由を返し、画面はトーストで知らせる

パスを直接入力して「移動」することもできる。

---

## 6. セキュリティ

このアプリは **サーバー上の任意のパスを OCR でき、フォルダ構造も返す**。
社内ファイルサーバーを指定すれば中身のテキストが読めてしまうため、次の方針とした。

| 対策 | 内容 |
| --- | --- |
| 待ち受けの限定 | 既定は `http://127.0.0.1:{port}` と `http://[::1]:{port}` のみ |
| 接続元の検査 | ループバック以外の `RemoteIpAddress` は 403 で拒否（ミドルウェア） |
| 明示的な解除 | 他端末から使う場合だけ `--allow-remote` を付ける（起動時に警告を表示） |
| 原本の配信 | `/api/files/raw` は **OCR 対応拡張子のファイルだけ**返す（任意ファイルの読み出しを防ぐ） |
| 例外の扱い | スタックトレースは返さず、`OcrJobService.Flatten` で 1 行に整えたメッセージのみ返す |

**認証機構は持たない。** `--allow-remote` を使う場合は、信頼できるネットワークに限定するか、
リバースプロキシ側で認証をかける前提とする。

---

## 7. 画面構成

タブは URL のハッシュ（`#file` `#folder` `#history` `#documents` `#search` `#settings`）と連動し、
ブラウザの戻る / 進むやブックマークが効く。

| タブ | 主な API |
| --- | --- |
| ① ファイル選択 OCR | `/api/jobs/files` `/api/jobs/upload` `/api/runs/*` `/api/jobs/{id}/items` |
| ② フォルダ一括 OCR | `/api/scan/preview` `/api/jobs/folder` `/api/browse` `/api/watch-folders` |
| ③ 履歴と結果 | `/api/jobs` `/api/jobs/{id}/items` `/api/jobs/{id}/logs` `/api/items/{id}/text` |
| 管理台帳 | `/api/documents` `/api/documents/{id}/text` `/api/files/raw` |
| 全文検索 | `/api/search` `/api/pages/{id}/text` |
| 設定 | `/api/settings` `/api/database/initialize` `/api/history/purge` |

履歴・管理台帳から始めた再実行は、**どのタブにいても画面上部に進捗が出る**（`App.tsx` の
バックグラウンド実行パネル）。

### 依存パッケージ

React / ReactDOM / Vite / TypeScript のみ。
ルーター・状態管理・UI フレームワークは入れていない（ハッシュ連動と `useState` で足りる規模のため）。
スタイルは `web/src/styles.css` 1 本で、CSS 変数によりダークモードにも追従する。

---

## 8. デスクトップ版との差分

| 項目 | デスクトップ版 | Web 版 | 理由 |
| --- | --- | --- | --- |
| ファイル指定 | ダイアログ / D&D / 起動引数 | アップロード or サーバーパス入力 | ブラウザが絶対パスを渡せないため |
| フォルダ選択 | `FolderBrowserDialog` | `/api/browse` の簡易ブラウザ | 同上 |
| 進捗 | 画面が実行を抱える | `runId` + SSE（閉じても継続） | Web の性質に合わせた |
| 結果の保存 | 保存ダイアログ | ブラウザのダウンロード | 同上 |
| エクスプローラー連携 | 「場所を開く」 | 原本のプレビュー（`/api/files/raw`） | サーバーと利用者の PC が別でも成り立つように |
| 起動時の復旧 | 起動時に実行 | `/api/health` 呼び出し時に実行 | 常駐プロセスのため |

**機能面（何ができるか・何が記録されるか）は同一。** 上記は操作方法の違いのみ。

---

## 9. テスト

`WebApiTests`（17 件）が `WebApplicationFactory<Program>` で実際に ASP.NET Core を起動し、
HTTP 経由で検証する。接続先は検証用 DB、OCR エンジンはテスト用実装に差し替えるため結果が安定する。

確認している内容:

- `/api/health` が接続状態と OCR 言語を返す
- 設定の取得 / 保存（丸めを含む）
- **①ファイル指定で実行 → 履歴 → 明細 → 本文 → ページまで取得できる**
- **アップロードでの実行**、対象外形式だけのときの 400
- **②フォルダ一括の事前件数確認と実行**
- 同じ内容の 2 回目がスキップされる
- 管理台帳 / 全文検索 / CSV 出力（UTF-8 BOM 付きであること）
- 監視フォルダの登録・有効無効・削除
- フォルダ参照 API
- 不正入力の 400、未知パスの 404、存在しない runId の 404
- 原本ファイルのダウンロードと、存在しないファイルの 404
- 履歴のパージ

---

## 10. 運用上の注意

- **アップロード先の容量**：`uploadFolder` は放置すると増え続ける。
  履歴のパージでは消えない（原本として扱うため）ので、必要に応じて別途整理する。
- **同時実行**：複数のブラウザから同時に実行すると、その数だけジョブが並行して走る。
  1 ジョブ内の並列度は `Run.MaxDegreeOfParallelism` だが、ジョブ数そのものは制限していない。
  重い運用では起動を 1 つに絞るか、利用者に周知する。
- **ブラウザを閉じても止まらない**：処理はサーバー側で継続する。止めたい場合は画面の「中止」を使う。
- **`dotnet run` 中は `wwwroot` を直接見る**ため、`npm run build` だけで画面を差し替えられる
  （発行後の実行ファイルは実行ファイル隣の `wwwroot` を見る）。
