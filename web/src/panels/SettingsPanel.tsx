import { useCallback, useEffect, useState } from 'react'
import { api, formatDate, type Health, type Language, type Settings, type WatchFolder } from '../api'
import { Empty, Panel } from '../components/Common'
import { FolderPicker } from '../components/FolderPicker'
import { useToast } from '../components/Toast'

/** 設定タブ。実行時パラメータ・監視フォルダ・DB 操作。 */
export function SettingsPanel({
  health,
  languages,
  settings,
  onSaved,
  onHealthChanged,
}: {
  health: Health | null
  languages: Language[]
  settings: Settings
  onSaved: (settings: Settings) => void
  onHealthChanged: () => void
}) {
  const toast = useToast()

  const [draft, setDraft] = useState<Settings>(settings)
  const [saving, setSaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [folders, setFolders] = useState<WatchFolder[]>([])
  const [picking, setPicking] = useState(false)

  useEffect(() => setDraft(settings), [settings])

  const loadFolders = useCallback(async () => {
    try {
      setFolders(await api.watchFolders())
    } catch (error) {
      toast.error(error)
    }
  }, [toast])

  useEffect(() => {
    void loadFolders()
  }, [loadFolders])

  const save = useCallback(async () => {
    setSaving(true)
    try {
      const saved = await api.saveSettings(draft)
      setDraft(saved)
      onSaved(saved)
      toast.success('設定を保存しました。')
    } catch (error) {
      toast.error(error)
    } finally {
      setSaving(false)
    }
  }, [draft, onSaved, toast])

  const initialize = useCallback(async () => {
    if (!window.confirm('データベースを作成 / 更新します。既存のテーブルやデータは削除されません。よろしいですか？')) return

    setBusy(true)
    try {
      const result = await api.initializeDatabase()
      toast.success(result.message)
      onHealthChanged()
      await loadFolders()
    } catch (error) {
      toast.error(error)
    } finally {
      setBusy(false)
    }
  }, [loadFolders, onHealthChanged, toast])

  const purge = useCallback(async () => {
    if (
      !window.confirm(
        `${draft.retentionDays} 日より前に開始したジョブ履歴と、その OCR 結果を削除します。\n` +
          'ファイルの登録情報（管理台帳）は残ります。よろしいですか？',
      )
    ) {
      return
    }

    setBusy(true)
    try {
      const result = await api.purge(draft.retentionDays)
      toast.success(`${formatDate(result.before, false)} より前の履歴 ${result.deleted} 件を削除しました。`)
    } catch (error) {
      toast.error(error)
    } finally {
      setBusy(false)
    }
  }, [draft.retentionDays, toast])

  const number = (key: keyof Settings) => ({
    value: draft[key] as number,
    onChange: (event: React.ChangeEvent<HTMLInputElement>) =>
      setDraft({ ...draft, [key]: Number(event.target.value) } as Settings),
  })

  const check = (key: keyof Settings) => ({
    checked: draft[key] as boolean,
    onChange: (event: React.ChangeEvent<HTMLInputElement>) => setDraft({ ...draft, [key]: event.target.checked } as Settings),
  })

  return (
    <>
      <Panel
        title="設定"
        hint="ここでの変更はデータベース（mst_setting）に保存され、WinForms 版・CLI 版にも反映されます"
        actions={
          <>
            <button type="button" className="primary" onClick={() => void save()} disabled={saving}>
              {saving ? <span className="spinner" /> : null} 設定を保存
            </button>
            <button type="button" onClick={() => setDraft(settings)} disabled={saving}>
              取り消し
            </button>
          </>
        }
      >
        <div className="field-grid two">
          <span className="field-label">OCR 言語</span>
          <select value={draft.languageTag} onChange={(event) => setDraft({ ...draft, languageTag: event.target.value })}>
            {languages.map((item) => (
              <option key={item.languageTag} value={item.languageTag}>
                {item.displayName}（{item.languageTag}）
              </option>
            ))}
          </select>

          <span className="field-label">PDF ラスタライズ DPI</span>
          <input type="number" min={72} max={600} step={25} {...number('renderDpi')} />

          <span className="field-label">画像の上限 (px)</span>
          <input type="number" min={1000} max={10000} step={500} {...number('maxDimension')} />

          <span className="field-label">画像の下限 (px)</span>
          <input type="number" min={0} max={6000} step={100} {...number('minDimension')} />

          <span className="field-label">同時処理数</span>
          <input type="number" min={1} max={16} {...number('maxDegreeOfParallelism')} />

          <span className="field-label">最大ファイルサイズ (MB)</span>
          <input type="number" min={1} max={4096} step={10} {...number('maxFileSizeMb')} />

          <span className="field-label">履歴の保持日数</span>
          <input type="number" min={1} max={36500} step={30} {...number('retentionDays')} />

          <span className="field-label" />
          <span />

          <span className="field-label">対象拡張子</span>
          <input
            type="text"
            spellCheck={false}
            value={draft.targetExtensions}
            onChange={(event) => setDraft({ ...draft, targetExtensions: event.target.value })}
          />

          <span className="field-label">除外フォルダ名</span>
          <input
            type="text"
            spellCheck={false}
            value={draft.excludeFolders}
            onChange={(event) => setDraft({ ...draft, excludeFolders: event.target.value })}
          />
        </div>

        <div className="stack" style={{ marginTop: 14 }}>
          <label className="check">
            <input type="checkbox" {...check('normalizeText')} />
            日本語の余分な空白を詰める / 全角英数を半角に整える
          </label>
          <label className="check">
            <input type="checkbox" {...check('saveTextLines')} />
            行単位のテキストと座標も保存する
          </label>
          <label className="check">
            <input type="checkbox" {...check('skipUnchangedFiles')} />
            内容が前回と同じで成功済みのファイルはスキップする
          </label>
        </div>
      </Panel>

      <Panel
        title="データベース"
        hint={health ? `${health.dataSource} / ${health.databaseName}` : undefined}
        actions={
          <>
            <button type="button" onClick={onHealthChanged} disabled={busy}>
              接続テスト
            </button>
            <button type="button" onClick={() => void initialize()} disabled={busy}>
              DB を初期化
            </button>
            <button type="button" className="danger" onClick={() => void purge()} disabled={busy}>
              古い履歴を削除
            </button>
          </>
        }
      >
        <div className={`notice${health?.databaseConnected ? '' : ' error'}`} style={{ marginBottom: 0 }}>
          {health?.message ?? '確認中…'}
          {health && !health.schemaReady ? ' — テーブルが揃っていません。「DB を初期化」を実行してください。' : ''}
        </div>
      </Panel>

      <Panel
        title="一括 OCR で使うフォルダの登録"
        hint="「② フォルダ一括 OCR」タブから呼び出せます"
        actions={
          <button type="button" onClick={() => setPicking(true)}>
            フォルダを追加
          </button>
        }
        tight
      >
        <div className="table-wrap short">
          <table className="grid">
            <thead>
              <tr>
                <th style={{ width: 60 }}>ID</th>
                <th>フォルダ</th>
                <th style={{ width: 110 }}>サブフォルダ</th>
                <th style={{ width: 180 }}>拡張子フィルタ</th>
                <th style={{ width: 80 }}>有効</th>
                <th style={{ width: 150 }}>前回実行</th>
                <th style={{ width: 170 }} />
              </tr>
            </thead>
            <tbody>
              {folders.map((folder) => (
                <tr key={folder.folderId}>
                  <td className="num">{folder.folderId}</td>
                  <td title={folder.folderPath}>
                    {folder.folderPath}
                    {folder.exists ? '' : ' ⚠'}
                  </td>
                  <td>{folder.includeSubfolders ? '含む' : '含まない'}</td>
                  <td>{folder.fileFilter ?? '（既定）'}</td>
                  <td>{folder.isEnabled ? '有効' : '無効'}</td>
                  <td>{formatDate(folder.lastRunAt, false)}</td>
                  <td onClick={(event) => event.stopPropagation()}>
                    <button
                      type="button"
                      className="ghost"
                      onClick={() =>
                        void api
                          .toggleWatchFolder(folder.folderId)
                          .then(loadFolders)
                          .catch((error) => toast.error(error))
                      }
                    >
                      有効/無効
                    </button>
                    <button
                      type="button"
                      className="ghost"
                      onClick={() => {
                        if (!window.confirm(`「${folder.folderPath}」の登録を削除します。よろしいですか？`)) return
                        void api
                          .deleteWatchFolder(folder.folderId)
                          .then(loadFolders)
                          .catch((error) => toast.error(error))
                      }}
                    >
                      削除
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {folders.length === 0 ? <Empty>登録がありません。</Empty> : null}
        </div>
      </Panel>

      {picking ? (
        <FolderPicker
          onSelect={(path) =>
            void api
              .addWatchFolder({ folderPath: path, includeSubfolders: true })
              .then(() => {
                toast.success('フォルダを登録しました。')
                return loadFolders()
              })
              .catch((error) => toast.error(error))
          }
          onClose={() => setPicking(false)}
        />
      ) : null}
    </>
  )
}
