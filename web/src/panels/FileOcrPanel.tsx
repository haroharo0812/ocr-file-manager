import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { api, formatBytes, formatNumber, type JobItem, type Language } from '../api'
import { Empty, Panel, RunStatus, StatusPill } from '../components/Common'
import { useToast } from '../components/Toast'
import { useJobRun } from '../useJobRun'

interface StagedFile {
  key: string
  name: string
  size: number
  file?: File
  path?: string
}

/**
 * ① ファイルを選んで手動で OCR するタブ。
 *  - アップロード: この端末のブラウザから送る（保存先は uploads フォルダ）
 *  - サーバーパス: 実行中の PC 上のパスを直接指定する（WinForms 版と同じ動き）
 */
export function FileOcrPanel({ languages, defaultLanguage }: { languages: Language[]; defaultLanguage: string }) {
  const toast = useToast()
  const run = useJobRun()

  const [mode, setMode] = useState<'upload' | 'path'>('upload')
  const [staged, setStaged] = useState<StagedFile[]>([])
  const [pathText, setPathText] = useState('')
  const [language, setLanguage] = useState(defaultLanguage)
  const [force, setForce] = useState(false)
  const [dragging, setDragging] = useState(false)

  const [items, setItems] = useState<JobItem[]>([])
  const [selected, setSelected] = useState<JobItem | null>(null)
  const [text, setText] = useState('')

  const inputRef = useRef<HTMLInputElement>(null)

  useEffect(() => setLanguage(defaultLanguage), [defaultLanguage])

  // 実行が終わったら明細を読み込んで結果表を出す
  useEffect(() => {
    if (!run.result || run.result.jobId <= 0) return

    void api
      .jobItems(run.result.jobId)
      .then((rows) => {
        setItems(rows)
        setSelected(rows[0] ?? null)
      })
      .catch((error) => toast.error(error))
  }, [run.result, toast])

  useEffect(() => {
    if (!selected) {
      setText('')
      return
    }

    let canceled = false
    void api
      .itemText(selected.jobItemId)
      .then((response) => {
        if (canceled) return
        setText(
          response.text ||
            (selected.status === 'スキップ'
              ? `(スキップ: ${selected.skipReason ?? ''})`
              : selected.status === '失敗'
                ? `(失敗: ${selected.errorMessage ?? ''})`
                : '(テキストがありません)'),
        )
      })
      .catch((error) => !canceled && setText(String(error)))

    return () => {
      canceled = true
    }
  }, [selected])

  const addFiles = useCallback((files: FileList | File[]) => {
    const list = Array.from(files)
    setStaged((previous) => {
      const known = new Set(previous.map((x) => x.key))
      const added = list
        .map<StagedFile>((file) => ({ key: `${file.name}:${file.size}:${file.lastModified}`, name: file.name, size: file.size, file }))
        .filter((x) => !known.has(x.key))
      return [...previous, ...added]
    })
  }, [])

  const pathList = useMemo(
    () =>
      pathText
        .split(/\r?\n/)
        .map((x) => x.trim().replace(/^"|"$/g, ''))
        .filter((x) => x.length > 0),
    [pathText],
  )

  const canRun = !run.running && (mode === 'upload' ? staged.length > 0 : pathList.length > 0)

  const start = useCallback(async () => {
    try {
      setItems([])
      setSelected(null)
      setText('')

      if (mode === 'upload') {
        const form = new FormData()
        for (const item of staged) if (item.file) form.append('files', item.file, item.name)
        form.append('force', String(force))
        if (language) form.append('languageTag', language)

        const started = await api.upload(form)
        if (started.rejected.length > 0) {
          toast.info(`対象外のため除外: ${started.rejected.join(', ')}`)
        }
        run.attach(started.runId, started.title)
      } else {
        const started = await api.runFiles({ paths: pathList, force, languageTag: language })
        run.attach(started.runId, started.title)
      }
    } catch (error) {
      toast.error(error)
    }
  }, [force, language, mode, pathList, run, staged, toast])

  return (
    <>
      <Panel
        title="① ファイル選択 OCR"
        hint="選んだファイルだけを OCR します"
        actions={
          <>
            <select value={language} onChange={(event) => setLanguage(event.target.value)} disabled={run.running} style={{ width: 200 }}>
              {languages.map((item) => (
                <option key={item.languageTag} value={item.languageTag}>
                  {item.displayName}（{item.languageTag}）
                </option>
              ))}
            </select>
            <label className="check">
              <input type="checkbox" checked={force} onChange={(event) => setForce(event.target.checked)} disabled={run.running} />
              前回と同じ内容でも実行
            </label>
            <button type="button" className="primary" disabled={!canRun} onClick={() => void start()}>
              OCR 実行
            </button>
          </>
        }
      >
        <div className="row" style={{ marginBottom: 12 }}>
          <label className="check">
            <input type="radio" name="file-mode" checked={mode === 'upload'} onChange={() => setMode('upload')} disabled={run.running} />
            この画面からアップロードする
          </label>
          <label className="check">
            <input type="radio" name="file-mode" checked={mode === 'path'} onChange={() => setMode('path')} disabled={run.running} />
            サーバー上のパスを指定する
          </label>
        </div>

        {mode === 'upload' ? (
          <>
            <div
              className={dragging ? 'dropzone active' : 'dropzone'}
              onDragOver={(event) => {
                event.preventDefault()
                setDragging(true)
              }}
              onDragLeave={() => setDragging(false)}
              onDrop={(event) => {
                event.preventDefault()
                setDragging(false)
                if (event.dataTransfer.files.length > 0) addFiles(event.dataTransfer.files)
              }}
              onClick={() => inputRef.current?.click()}
              role="button"
              tabIndex={0}
              onKeyDown={(event) => event.key === 'Enter' && inputRef.current?.click()}
            >
              ここに PDF / TIFF / 画像をドラッグ＆ドロップ、またはクリックして選択
              <div className="small">対応形式: .pdf .tif .tiff .png .jpg .jpeg .bmp .gif .heic .webp</div>
            </div>
            <input
              ref={inputRef}
              type="file"
              multiple
              hidden
              accept=".pdf,.tif,.tiff,.png,.jpg,.jpeg,.bmp,.gif,.heic,.heif,.webp"
              onChange={(event) => {
                if (event.target.files) addFiles(event.target.files)
                event.target.value = ''
              }}
            />

            {staged.length > 0 ? (
              <div className="table-wrap short" style={{ marginTop: 12 }}>
                <table className="grid">
                  <thead>
                    <tr>
                      <th>ファイル名</th>
                      <th style={{ width: 110 }}>サイズ</th>
                      <th style={{ width: 90 }} />
                    </tr>
                  </thead>
                  <tbody>
                    {staged.map((item) => (
                      <tr key={item.key}>
                        <td>{item.name}</td>
                        <td className="num">{formatBytes(item.size)}</td>
                        <td>
                          <button
                            type="button"
                            className="ghost"
                            disabled={run.running}
                            onClick={() => setStaged((previous) => previous.filter((x) => x.key !== item.key))}
                          >
                            除外
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}

            {staged.length > 0 ? (
              <div className="row end" style={{ marginTop: 8 }}>
                <span className="small muted">
                  {staged.length} 件 / 合計 {formatBytes(staged.reduce((sum, x) => sum + x.size, 0))}
                </span>
                <button type="button" disabled={run.running} onClick={() => setStaged([])}>
                  一覧をクリア
                </button>
              </div>
            ) : null}
          </>
        ) : (
          <div className="stack">
            <span className="field-label">OCR するファイルのパスを 1 行に 1 つずつ入力します。</span>
            <textarea
              rows={6}
              value={pathText}
              disabled={run.running}
              spellCheck={false}
              placeholder={'C:\\scan\\請求書.pdf\nC:\\scan\\台帳.tif'}
              onChange={(event) => setPathText(event.target.value)}
              style={{ fontFamily: 'var(--mono)' }}
            />
            <span className="small muted">{pathList.length} 件を指定中</span>
          </div>
        )}

        <RunStatus running={run.running} progress={run.progress} result={run.result} onCancel={() => void run.cancel()} />
      </Panel>

      {run.log.length > 0 ? (
        <Panel title="実行ログ">
          <pre className="console">{run.log.join('\n')}</pre>
        </Panel>
      ) : null}

      {items.length > 0 ? (
        <div className="split half">
          <Panel title="結果一覧" hint="行を選ぶとテキストを表示します" tight>
            <div className="table-wrap">
              <table className="grid">
                <thead>
                  <tr>
                    <th>ファイル名</th>
                    <th style={{ width: 80 }}>状態</th>
                    <th style={{ width: 70 }}>ページ</th>
                    <th style={{ width: 90 }}>文字数</th>
                    <th style={{ width: 80 }}>秒</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((item) => (
                    <tr
                      key={item.jobItemId}
                      aria-selected={selected?.jobItemId === item.jobItemId}
                      onClick={() => setSelected(item)}
                    >
                      <td title={item.sourcePath}>{item.fileName}</td>
                      <td>
                        <StatusPill value={item.status} />
                      </td>
                      <td className="num">{item.pageCount}</td>
                      <td className="num">{formatNumber(item.charCount)}</td>
                      <td className="num">{item.elapsedSec.toFixed(1)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </Panel>

          <Panel
            title="OCR 結果テキスト"
            actions={
              selected ? (
                <a className="button-link" href={api.urls.itemText(selected.jobItemId)} download>
                  テキストを保存
                </a>
              ) : null
            }
          >
            {selected ? <pre className="text-view">{text}</pre> : <Empty>左の一覧から行を選んでください。</Empty>}
          </Panel>
        </div>
      ) : null}
    </>
  )
}
