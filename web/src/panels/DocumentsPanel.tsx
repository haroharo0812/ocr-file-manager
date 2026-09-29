import { useCallback, useEffect, useState } from 'react'
import { api, formatBytes, formatDate, formatNumber, type DocumentRow } from '../api'
import { Empty, Panel, StatusPill } from '../components/Common'
import { useToast } from '../components/Toast'

/** OCR 済みファイルの管理台帳タブ。 */
export function DocumentsPanel({ onRerunStarted }: { onRerunStarted: (runId: string) => void }) {
  const toast = useToast()

  const [keyword, setKeyword] = useState('')
  const [status, setStatus] = useState('')
  const [top, setTop] = useState(500)
  const [rows, setRows] = useState<DocumentRow[]>([])
  const [loading, setLoading] = useState(false)
  const [selected, setSelected] = useState<DocumentRow | null>(null)
  const [checked, setChecked] = useState<Set<number>>(new Set())
  const [text, setText] = useState('')

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const result = await api.documents({ keyword: keyword || null, status: status || null, top })
      setRows(result)
      setSelected(result[0] ?? null)
      setChecked(new Set())
    } catch (error) {
      toast.error(error)
    } finally {
      setLoading(false)
    }
  }, [keyword, status, toast, top])

  useEffect(() => {
    void load()
    // 初回のみ
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!selected) {
      setText('')
      return
    }

    let canceled = false
    // 直近の実行がスキップでも、その前に成功したときの本文を出す
    void api
      .documentText(selected.documentId)
      .then((response) => !canceled && setText(response.text || '(テキストがありません)'))
      .catch((error) => !canceled && setText(String(error)))

    return () => {
      canceled = true
    }
  }, [selected])

  const rerun = useCallback(async () => {
    const paths = rows.filter((x) => checked.has(x.documentId)).map((x) => x.filePath)
    if (paths.length === 0) {
      toast.info('再 OCR するファイルを選択してください。')
      return
    }

    try {
      const started = await api.rerun(paths)
      toast.success(`${paths.length} 件の再 OCR を開始しました。`)
      onRerunStarted(started.runId)
    } catch (error) {
      toast.error(error)
    }
  }, [checked, onRerunStarted, rows, toast])

  const summary =
    rows.length === 0
      ? '該当するファイルがありません。'
      : `${rows.length} 件 / 合計 ${rows.reduce((s, x) => s + x.pageCount, 0)} ページ / ${formatNumber(
          rows.reduce((s, x) => s + x.totalCharCount, 0),
        )} 文字 / 成功 ${rows.filter((x) => x.latestStatus === '成功').length} / 失敗 ${
          rows.filter((x) => x.latestStatus === '失敗').length
        }`

  return (
    <>
      <Panel
        title="管理台帳"
        hint={summary}
        actions={
          <>
            <button type="button" onClick={() => void load()} disabled={loading}>
              {loading ? <span className="spinner" /> : null} 表示
            </button>
            <button type="button" onClick={() => void rerun()} disabled={checked.size === 0}>
              選択を再OCR（{checked.size}）
            </button>
            <a className="button-link" href={api.urls.documentsCsv({ keyword: keyword || null, status: status || null, top })}>
              一覧を CSV 出力
            </a>
          </>
        }
      >
        <div className="row">
          <input
            type="search"
            className="grow"
            placeholder="ファイル名 / フォルダ名の一部"
            value={keyword}
            onChange={(event) => setKeyword(event.target.value)}
            onKeyDown={(event) => event.key === 'Enter' && void load()}
          />
          <select value={status} onChange={(event) => setStatus(event.target.value)}>
            <option value="">すべての状態</option>
            <option value="success">成功</option>
            <option value="failed">失敗</option>
            <option value="skipped">スキップ</option>
            <option value="pending">未処理</option>
          </select>
          <label className="check">
            最大
            <input
              type="number"
              min={10}
              max={100000}
              step={100}
              value={top}
              style={{ width: 90 }}
              onChange={(event) => setTop(Number(event.target.value) || 500)}
            />
          </label>
        </div>
      </Panel>

      <div className="split half">
        <Panel title="ファイル一覧" tight>
          <div className="table-wrap">
            <table className="grid">
              <thead>
                <tr>
                  <th style={{ width: 36 }}>
                    <input
                      type="checkbox"
                      checked={checked.size > 0 && checked.size === rows.length}
                      onChange={(event) => setChecked(event.target.checked ? new Set(rows.map((x) => x.documentId)) : new Set())}
                    />
                  </th>
                  <th>ファイル名</th>
                  <th style={{ width: 80 }}>状態</th>
                  <th style={{ width: 70 }}>ページ</th>
                  <th style={{ width: 90 }}>文字数</th>
                  <th style={{ width: 70 }}>回数</th>
                  <th style={{ width: 150 }}>最終 OCR</th>
                  <th style={{ width: 90 }}>サイズ</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={row.documentId} aria-selected={selected?.documentId === row.documentId} onClick={() => setSelected(row)}>
                    <td onClick={(event) => event.stopPropagation()}>
                      <input
                        type="checkbox"
                        checked={checked.has(row.documentId)}
                        onChange={(event) => {
                          const next = new Set(checked)
                          if (event.target.checked) next.add(row.documentId)
                          else next.delete(row.documentId)
                          setChecked(next)
                        }}
                      />
                    </td>
                    <td title={row.filePath}>
                      {row.fileName}
                      {row.fileExists ? '' : ' ⚠'}
                    </td>
                    <td>
                      <StatusPill value={row.latestStatus} />
                    </td>
                    <td className="num">{row.pageCount}</td>
                    <td className="num">{formatNumber(row.totalCharCount)}</td>
                    <td className="num">{row.ocrCount}</td>
                    <td>{formatDate(row.latestOcrAt, false)}</td>
                    <td className="num">{formatBytes(row.fileSize)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {rows.length === 0 ? <Empty>「表示」を押すと一覧を読み込みます。</Empty> : null}
          </div>
        </Panel>

        <Panel
          title="最新の OCR 結果"
          actions={
            selected?.fileExists ? (
              <a className="button-link" href={api.urls.rawFile(selected.filePath)} target="_blank" rel="noreferrer">
                原本を開く
              </a>
            ) : null
          }
        >
          {selected ? (
            <>
              <p className="small mono muted" style={{ marginTop: 0 }}>
                {selected.filePath}
                {selected.fileExists ? '' : '（⚠ ファイルが見つかりません）'}
              </p>
              <pre className="text-view">{text}</pre>
            </>
          ) : (
            <Empty>左の一覧から行を選んでください。</Empty>
          )}
        </Panel>
      </div>
    </>
  )
}
