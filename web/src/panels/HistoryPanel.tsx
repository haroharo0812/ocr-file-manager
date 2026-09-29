import { useCallback, useEffect, useMemo, useState } from 'react'
import { api, formatDate, formatNumber, type Job, type JobItem, type LogEntry } from '../api'
import { Empty, Panel, StatusPill } from '../components/Common'
import { useToast } from '../components/Toast'

interface Filter {
  from: string
  to: string
  jobType: string
  status: string
  keyword: string
  top: number
}

const emptyFilter: Filter = { from: '', to: '', jobType: '', status: '', keyword: '', top: 500 }

/** ③ 履歴と結果を確認するタブ。 */
export function HistoryPanel({ onRerunStarted }: { onRerunStarted: (runId: string) => void }) {
  const toast = useToast()

  const [filter, setFilter] = useState<Filter>(emptyFilter)
  const [jobs, setJobs] = useState<Job[]>([])
  const [loading, setLoading] = useState(false)
  const [selectedJob, setSelectedJob] = useState<Job | null>(null)

  const [items, setItems] = useState<JobItem[]>([])
  const [logs, setLogs] = useState<LogEntry[]>([])
  const [selectedItem, setSelectedItem] = useState<JobItem | null>(null)
  const [checked, setChecked] = useState<Set<number>>(new Set())
  const [text, setText] = useState('')
  const [detailTab, setDetailTab] = useState<'text' | 'log'>('text')

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const rows = await api.jobs({
        from: filter.from || null,
        to: filter.to || null,
        jobType: filter.jobType || null,
        status: filter.status || null,
        keyword: filter.keyword || null,
        top: filter.top,
      })

      setJobs(rows)
      setSelectedJob(rows[0] ?? null)
    } catch (error) {
      toast.error(error)
    } finally {
      setLoading(false)
    }
  }, [filter, toast])

  useEffect(() => {
    void load()
    // 初回だけ自動で読み込む
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!selectedJob) {
      setItems([])
      setLogs([])
      setSelectedItem(null)
      return
    }

    let canceled = false
    void Promise.all([api.jobItems(selectedJob.jobId), api.jobLogs(selectedJob.jobId)])
      .then(([itemRows, logRows]) => {
        if (canceled) return
        setItems(itemRows)
        setLogs(logRows)
        setSelectedItem(itemRows[0] ?? null)
        setChecked(new Set())
      })
      .catch((error) => !canceled && toast.error(error))

    return () => {
      canceled = true
    }
  }, [selectedJob, toast])

  useEffect(() => {
    if (!selectedItem) {
      setText('')
      return
    }

    let canceled = false
    void api
      .itemText(selectedItem.jobItemId)
      .then((response) => {
        if (canceled) return
        setText(
          response.text ||
            (selectedItem.status === 'スキップ'
              ? `(スキップ: ${selectedItem.skipReason ?? ''})`
              : selectedItem.status === '失敗'
                ? `(失敗: ${selectedItem.errorMessage ?? ''})`
                : '(テキストがありません)'),
        )
      })
      .catch((error) => !canceled && setText(String(error)))

    return () => {
      canceled = true
    }
  }, [selectedItem])

  const summary = useMemo(() => {
    if (jobs.length === 0) return '該当する履歴がありません。'
    return `${jobs.length} 件のジョブ / 成功 ${jobs.reduce((s, x) => s + x.successCount, 0)} / 失敗 ${jobs.reduce(
      (s, x) => s + x.failedCount,
      0,
    )} / スキップ ${jobs.reduce((s, x) => s + x.skippedCount, 0)} / 合計 ${jobs.reduce((s, x) => s + x.totalPageCount, 0)} ページ`
  }, [jobs])

  const rerun = useCallback(async () => {
    const paths = items.filter((x) => checked.has(x.jobItemId)).map((x) => x.sourcePath)
    if (paths.length === 0) {
      toast.info('再実行する明細を選択してください。')
      return
    }

    try {
      const started = await api.rerun(paths)
      toast.success(`${paths.length} 件の再実行を開始しました。`)
      onRerunStarted(started.runId)
    } catch (error) {
      toast.error(error)
    }
  }, [checked, items, onRerunStarted, toast])

  const csvParams = {
    from: filter.from || null,
    to: filter.to || null,
    jobType: filter.jobType || null,
    status: filter.status || null,
    keyword: filter.keyword || null,
    top: filter.top,
  }

  return (
    <>
      <Panel
        title="③ 履歴と結果"
        hint={summary}
        actions={
          <>
            <button type="button" onClick={() => void load()} disabled={loading}>
              {loading ? <span className="spinner" /> : null} 検索
            </button>
            <a className="button-link" href={api.urls.jobsCsv(csvParams)}>
              履歴を CSV 出力
            </a>
          </>
        }
      >
        <div className="row">
          <label className="check">
            期間
            <input type="date" value={filter.from} onChange={(event) => setFilter({ ...filter, from: event.target.value })} />
          </label>
          <span className="muted">〜</span>
          <input type="date" value={filter.to} onChange={(event) => setFilter({ ...filter, to: event.target.value })} />

          <select value={filter.jobType} onChange={(event) => setFilter({ ...filter, jobType: event.target.value })}>
            <option value="">すべての種別</option>
            <option value="manual">ファイル選択</option>
            <option value="folder">フォルダ一括</option>
            <option value="rerun">再実行</option>
          </select>

          <select value={filter.status} onChange={(event) => setFilter({ ...filter, status: event.target.value })}>
            <option value="">すべての状態</option>
            <option value="running">実行中</option>
            <option value="completed">完了</option>
            <option value="failed">失敗</option>
            <option value="canceled">中止</option>
          </select>

          <input
            type="search"
            className="grow"
            placeholder="名称 / 対象パス"
            value={filter.keyword}
            onChange={(event) => setFilter({ ...filter, keyword: event.target.value })}
            onKeyDown={(event) => event.key === 'Enter' && void load()}
          />

          <label className="check">
            最大
            <input
              type="number"
              min={10}
              max={100000}
              step={50}
              value={filter.top}
              style={{ width: 90 }}
              onChange={(event) => setFilter({ ...filter, top: Number(event.target.value) || 500 })}
            />
          </label>

          <button type="button" className="ghost" onClick={() => setFilter(emptyFilter)}>
            条件をクリア
          </button>
        </div>
      </Panel>

      <Panel title="ジョブ履歴" tight>
        <div className="table-wrap">
          <table className="grid">
            <thead>
              <tr>
                <th style={{ width: 70 }}>ID</th>
                <th style={{ width: 160 }}>開始日時</th>
                <th style={{ width: 110 }}>種別</th>
                <th style={{ width: 80 }}>状態</th>
                <th style={{ width: 70 }}>対象</th>
                <th style={{ width: 70 }}>成功</th>
                <th style={{ width: 70 }}>失敗</th>
                <th style={{ width: 80 }}>スキップ</th>
                <th style={{ width: 80 }}>ページ</th>
                <th style={{ width: 90 }}>文字数</th>
                <th style={{ width: 80 }}>所要秒</th>
                <th>名称</th>
              </tr>
            </thead>
            <tbody>
              {jobs.map((job) => (
                <tr key={job.jobId} aria-selected={selectedJob?.jobId === job.jobId} onClick={() => setSelectedJob(job)}>
                  <td className="num">{job.jobId}</td>
                  <td>{formatDate(job.startedAt)}</td>
                  <td>{job.jobType}</td>
                  <td>
                    <StatusPill value={job.status} />
                  </td>
                  <td className="num">{job.totalCount}</td>
                  <td className="num">{job.successCount}</td>
                  <td className="num">{job.failedCount}</td>
                  <td className="num">{job.skippedCount}</td>
                  <td className="num">{job.totalPageCount}</td>
                  <td className="num">{formatNumber(job.totalCharCount)}</td>
                  <td className="num">{job.elapsedSec.toFixed(1)}</td>
                  <td title={job.targetPath ?? ''}>{job.jobName}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {jobs.length === 0 ? <Empty>履歴がありません。</Empty> : null}
        </div>
      </Panel>

      {selectedJob ? (
        <div className="split half">
          <Panel
            title={`ジョブ ${selectedJob.jobId} の明細`}
            hint={`${items.length} 件`}
            actions={
              <>
                <button type="button" onClick={() => void rerun()} disabled={checked.size === 0}>
                  選択を再OCR（{checked.size}）
                </button>
                <a className="button-link" href={api.urls.jobItemsCsv(selectedJob.jobId)}>
                  明細 CSV
                </a>
                <a className="button-link" href={api.urls.jobText(selectedJob.jobId)}>
                  テキスト一括
                </a>
              </>
            }
            tight
          >
            <div className="table-wrap">
              <table className="grid">
                <thead>
                  <tr>
                    <th style={{ width: 36 }}>
                      <input
                        type="checkbox"
                        checked={checked.size > 0 && checked.size === items.length}
                        onChange={(event) =>
                          setChecked(event.target.checked ? new Set(items.map((x) => x.jobItemId)) : new Set())
                        }
                      />
                    </th>
                    <th>ファイル名</th>
                    <th style={{ width: 80 }}>状態</th>
                    <th style={{ width: 70 }}>ページ</th>
                    <th style={{ width: 90 }}>文字数</th>
                    <th style={{ width: 70 }}>秒</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((item) => (
                    <tr
                      key={item.jobItemId}
                      aria-selected={selectedItem?.jobItemId === item.jobItemId}
                      onClick={() => setSelectedItem(item)}
                    >
                      <td onClick={(event) => event.stopPropagation()}>
                        <input
                          type="checkbox"
                          checked={checked.has(item.jobItemId)}
                          onChange={(event) => {
                            const next = new Set(checked)
                            if (event.target.checked) next.add(item.jobItemId)
                            else next.delete(item.jobItemId)
                            setChecked(next)
                          }}
                        />
                      </td>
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
              {items.length === 0 ? <Empty>明細がありません。</Empty> : null}
            </div>
          </Panel>

          <Panel
            title="結果の確認"
            actions={
              <>
                <button type="button" className={detailTab === 'text' ? 'primary' : ''} onClick={() => setDetailTab('text')}>
                  OCR 結果テキスト
                </button>
                <button type="button" className={detailTab === 'log' ? 'primary' : ''} onClick={() => setDetailTab('log')}>
                  ジョブログ
                </button>
                {selectedItem && detailTab === 'text' ? (
                  <a className="button-link" href={api.urls.itemText(selectedItem.jobItemId)} download>
                    保存
                  </a>
                ) : null}
              </>
            }
          >
            {detailTab === 'text' ? (
              selectedItem ? (
                <>
                  <p className="small mono muted" style={{ marginTop: 0 }}>
                    {selectedItem.sourcePath}
                  </p>
                  <pre className="text-view">{text}</pre>
                </>
              ) : (
                <Empty>明細を選んでください。</Empty>
              )
            ) : (
              <pre className="console" style={{ height: 320 }}>
                {logs.map((x) => `${formatDate(x.createdAt)} [${x.level}] ${x.message}`).join('\n') || 'ログがありません。'}
                {selectedJob.errorMessage ? `\n\nジョブのエラー: ${selectedJob.errorMessage}` : ''}
              </pre>
            )}
          </Panel>
        </div>
      ) : null}
    </>
  )
}
