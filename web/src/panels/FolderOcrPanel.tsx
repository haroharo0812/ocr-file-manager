import { useCallback, useEffect, useState } from 'react'
import { api, formatBytes, type Language, type ScanPreview, type Settings, type WatchFolder } from '../api'
import { Panel, RunStatus } from '../components/Common'
import { FolderPicker } from '../components/FolderPicker'
import { useToast } from '../components/Toast'
import { useJobRun } from '../useJobRun'

/** ② 指定フォルダ配下のファイルをまとめて OCR するタブ。 */
export function FolderOcrPanel({
  languages,
  settings,
  onSettingsChanged,
}: {
  languages: Language[]
  settings: Settings
  onSettingsChanged: () => void
}) {
  const toast = useToast()
  const run = useJobRun()

  const [folder, setFolder] = useState('')
  const [recursive, setRecursive] = useState(true)
  const [extensions, setExtensions] = useState(settings.targetExtensions)
  const [force, setForce] = useState(!settings.skipUnchangedFiles)
  const [language, setLanguage] = useState(settings.languageTag)
  const [picking, setPicking] = useState(false)
  const [preview, setPreview] = useState<ScanPreview | null>(null)
  const [counting, setCounting] = useState(false)

  const [watchFolders, setWatchFolders] = useState<WatchFolder[]>([])
  const [selectedWatch, setSelectedWatch] = useState<number | ''>('')

  useEffect(() => {
    setExtensions(settings.targetExtensions)
    setForce(!settings.skipUnchangedFiles)
    setLanguage(settings.languageTag)
  }, [settings])

  const loadWatchFolders = useCallback(async () => {
    try {
      setWatchFolders(await api.watchFolders())
    } catch {
      // DB 未初期化時は何も出さない
    }
  }, [])

  useEffect(() => {
    void loadWatchFolders()
  }, [loadWatchFolders])

  const count = useCallback(async () => {
    if (!folder.trim()) {
      toast.info('対象フォルダを指定してください。')
      return
    }

    setCounting(true)
    try {
      setPreview(
        await api.scanPreview({
          folderPath: folder.trim(),
          includeSubfolders: recursive,
          extensionFilter: extensions,
        }),
      )
    } catch (error) {
      toast.error(error)
    } finally {
      setCounting(false)
    }
  }, [extensions, folder, recursive, toast])

  const start = useCallback(async () => {
    if (!folder.trim()) {
      toast.info('対象フォルダを指定してください。')
      return
    }

    try {
      const started = await api.runFolder({
        folderPath: folder.trim(),
        includeSubfolders: recursive,
        extensionFilter: extensions,
        force,
        languageTag: language,
        watchFolderId: selectedWatch === '' ? null : Number(selectedWatch),
      })
      run.attach(started.runId, started.title)
    } catch (error) {
      toast.error(error)
    }
  }, [extensions, folder, force, language, recursive, run, selectedWatch, toast])

  const saveCondition = useCallback(async () => {
    if (!folder.trim()) {
      toast.info('対象フォルダを指定してください。')
      return
    }

    try {
      await api.addWatchFolder({
        folderPath: folder.trim(),
        includeSubfolders: recursive,
        fileFilter: extensions.trim() || null,
      })
      await loadWatchFolders()
      onSettingsChanged()
      toast.success('この条件を登録しました。')
    } catch (error) {
      toast.error(error)
    }
  }, [extensions, folder, loadWatchFolders, onSettingsChanged, recursive, toast])

  const applyCondition = useCallback(
    (id: number | '') => {
      setSelectedWatch(id)
      if (id === '') return

      const row = watchFolders.find((x) => x.folderId === id)
      if (!row) return

      setFolder(row.folderPath)
      setRecursive(row.includeSubfolders)
      if (row.fileFilter) setExtensions(row.fileFilter)
    },
    [watchFolders],
  )

  return (
    <>
      <Panel
        title="② フォルダ一括 OCR"
        hint="フォルダ配下をまとめて OCR します"
        actions={
          <>
            <button type="button" onClick={() => void count()} disabled={run.running || counting}>
              {counting ? <span className="spinner" /> : null} 対象を数える
            </button>
            <button type="button" className="primary" onClick={() => void start()} disabled={run.running || !folder.trim()}>
              OCR 実行
            </button>
          </>
        }
      >
        <div className="field-grid">
          <span className="field-label">対象フォルダ</span>
          <div className="row">
            <input
              type="text"
              className="grow"
              value={folder}
              disabled={run.running}
              spellCheck={false}
              placeholder={'例) C:\\scan\\2026'}
              onChange={(event) => setFolder(event.target.value)}
            />
            <button type="button" onClick={() => setPicking(true)} disabled={run.running}>
              参照...
            </button>
          </div>

          <span className="field-label">対象拡張子</span>
          <input
            type="text"
            value={extensions}
            disabled={run.running}
            spellCheck={false}
            onChange={(event) => setExtensions(event.target.value)}
          />

          <span className="field-label">OCR 言語</span>
          <select value={language} onChange={(event) => setLanguage(event.target.value)} disabled={run.running}>
            {languages.map((item) => (
              <option key={item.languageTag} value={item.languageTag}>
                {item.displayName}（{item.languageTag}）
              </option>
            ))}
          </select>

          <span className="field-label">オプション</span>
          <div className="row">
            <label className="check">
              <input type="checkbox" checked={recursive} disabled={run.running} onChange={(event) => setRecursive(event.target.checked)} />
              サブフォルダも対象にする
            </label>
            <label className="check">
              <input type="checkbox" checked={force} disabled={run.running} onChange={(event) => setForce(event.target.checked)} />
              前回と同じ内容でも実行する（スキップしない）
            </label>
          </div>

          <span className="field-label">登録済みの条件</span>
          <div className="row">
            <select
              className="grow"
              value={selectedWatch}
              disabled={run.running}
              onChange={(event) => applyCondition(event.target.value === '' ? '' : Number(event.target.value))}
            >
              <option value="">（選択しない）</option>
              {watchFolders.map((item) => (
                <option key={item.folderId} value={item.folderId}>
                  {item.folderPath}
                  {item.includeSubfolders ? '（サブフォルダ含む）' : ''}
                  {item.isEnabled ? '' : '［無効］'}
                </option>
              ))}
            </select>
            <button type="button" onClick={() => void saveCondition()} disabled={run.running}>
              この条件を登録
            </button>
          </div>
        </div>

        <RunStatus running={run.running} progress={run.progress} result={run.result} onCancel={() => void run.cancel()} />
      </Panel>

      {preview ? (
        <Panel
          title="対象の確認"
          hint={`${preview.fileCount} 件 / 合計 ${formatBytes(preview.totalBytes)}`}
          actions={
            <button type="button" className="ghost" onClick={() => setPreview(null)}>
              閉じる
            </button>
          }
        >
          {preview.byExtension.length > 0 ? (
            <div className="table-wrap short">
              <table className="grid">
                <thead>
                  <tr>
                    <th style={{ width: 120 }}>拡張子</th>
                    <th style={{ width: 100 }}>件数</th>
                    <th style={{ width: 140 }}>容量</th>
                  </tr>
                </thead>
                <tbody>
                  {preview.byExtension.map((group) => (
                    <tr key={group.extension}>
                      <td>{group.extension}</td>
                      <td className="num">{group.count}</td>
                      <td className="num">{formatBytes(group.bytes)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="notice warn">対象になるファイルが見つかりませんでした。拡張子の指定を確認してください。</div>
          )}

          {preview.skipped.length > 0 ? (
            <details style={{ marginTop: 10 }}>
              <summary>対象外 {preview.skipped.length} 件</summary>
              <pre className="console" style={{ height: 160, marginTop: 8 }}>
                {preview.skipped.map((x) => `${x.path} — ${x.reason}`).join('\n')}
              </pre>
            </details>
          ) : null}

          {preview.inaccessibleFolders.length > 0 ? (
            <details style={{ marginTop: 10 }}>
              <summary>読み取れないフォルダ {preview.inaccessibleFolders.length} 件</summary>
              <pre className="console" style={{ height: 120, marginTop: 8 }}>
                {preview.inaccessibleFolders.join('\n')}
              </pre>
            </details>
          ) : null}
        </Panel>
      ) : null}

      {run.log.length > 0 ? (
        <Panel title="実行ログ" hint={run.title}>
          <pre className="console">{run.log.join('\n')}</pre>
        </Panel>
      ) : null}

      {picking ? (
        <FolderPicker initialPath={folder} onSelect={(path) => setFolder(path)} onClose={() => setPicking(false)} />
      ) : null}
    </>
  )
}
