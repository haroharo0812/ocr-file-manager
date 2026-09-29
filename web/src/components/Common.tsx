import type { ReactNode } from 'react'
import type { RunProgress, RunResult } from '../api'

/** 状態名（成功 / 失敗 / スキップ…）を色付きバッジにする。 */
export function StatusPill({ value }: { value: string | null | undefined }) {
  if (!value) return <span className="muted">-</span>

  const kind =
    value === '成功' || value === '完了'
      ? 'success'
      : value === '失敗'
        ? 'failed'
        : value === 'スキップ' || value === '中止'
          ? 'skipped'
          : value === '実行中'
            ? 'running'
            : ''

  return <span className={`pill ${kind}`}>{value}</span>
}

export function Panel({
  title,
  hint,
  actions,
  children,
  tight,
}: {
  title: string
  hint?: ReactNode
  actions?: ReactNode
  children: ReactNode
  tight?: boolean
}) {
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>
          {title}
          {hint ? <span className="hint">　{hint}</span> : null}
        </h2>
        {actions ? <div className="row">{actions}</div> : null}
      </div>
      <div className={tight ? 'panel-body tight' : 'panel-body'}>{children}</div>
    </section>
  )
}

export function Empty({ children }: { children: ReactNode }) {
  return <div className="empty">{children}</div>
}

/** 進捗バー・件数・結果サマリをまとめた表示。①②の両タブで使う。 */
export function RunStatus({
  running,
  progress,
  result,
  onCancel,
}: {
  running: boolean
  progress: RunProgress | null
  result: RunResult | null
  onCancel?: () => void
}) {
  const percent = result ? 100 : (progress?.percent ?? 0)
  const total = progress?.total ?? result?.total ?? 0

  if (!running && !progress && !result) return null

  return (
    <div className="stack" style={{ marginTop: 12 }}>
      <div className={`progress${result ? ' done' : ''}`} role="progressbar" aria-valuenow={percent}>
        <span style={{ width: `${percent}%` }} />
      </div>

      <div className="counters">
        <span>
          進捗 <b>{progress?.completed ?? result?.total ?? 0}</b> / <b>{total}</b>（{percent}%）
        </span>
        <span>
          成功 <b>{progress?.success ?? result?.success ?? 0}</b>
        </span>
        <span>
          失敗 <b>{progress?.failed ?? result?.failed ?? 0}</b>
        </span>
        <span>
          スキップ <b>{progress?.skipped ?? result?.skipped ?? 0}</b>
        </span>
        {running ? (
          <span className="muted">
            <span className="spinner" /> 実行中…
          </span>
        ) : null}
        {running && onCancel ? (
          <button type="button" className="danger" onClick={onCancel}>
            中止
          </button>
        ) : null}
      </div>

      {result ? (
        <div className={`notice${result.error ? ' warn' : ''}`}>
          ジョブ {result.jobId}：{result.status} — {result.summary}
        </div>
      ) : progress?.currentFile ? (
        <div className="small muted mono">{progress.currentFile}</div>
      ) : null}
    </div>
  )
}

/** キーワードを &lt;mark&gt; で囲んだテキスト表示。 */
export function HighlightedText({ text, keywords }: { text: string; keywords: string[] }) {
  const words = keywords.map((x) => x.trim()).filter((x) => x.length > 0)
  if (words.length === 0 || text.length === 0) return <pre className="text-view">{text}</pre>

  const escaped = words.map((x) => x.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'))
  // 捕捉グループ付きで split すると、奇数番目が必ずヒット部分になる
  const parts = text.split(new RegExp(`(${escaped.join('|')})`, 'gi'))

  return (
    <pre className="text-view">
      {parts.map((part, index) =>
        index % 2 === 1 ? <mark key={index}>{part}</mark> : <span key={index}>{part}</span>,
      )}
    </pre>
  )
}
