import { useCallback, useEffect, useState } from 'react'
import { api, formatDate, formatNumber, type SearchHit } from '../api'
import { Empty, HighlightedText, Panel } from '../components/Common'
import { useToast } from '../components/Toast'

/** 蓄積した OCR 本文をキーワードで探すタブ。 */
export function SearchPanel() {
  const toast = useToast()

  const [keyword, setKeyword] = useState('')
  const [applied, setApplied] = useState('')
  const [top, setTop] = useState(200)
  const [hits, setHits] = useState<SearchHit[]>([])
  const [loading, setLoading] = useState(false)
  const [selected, setSelected] = useState<SearchHit | null>(null)
  const [text, setText] = useState('')

  const search = useCallback(async () => {
    const term = keyword.trim()
    if (!term) {
      toast.info('キーワードを入力してください。')
      return
    }

    setLoading(true)
    try {
      const result = await api.search({ keyword: term, top })
      setHits(result)
      setApplied(term)
      setSelected(result[0] ?? null)
    } catch (error) {
      toast.error(error)
    } finally {
      setLoading(false)
    }
  }, [keyword, toast, top])

  useEffect(() => {
    if (!selected) {
      setText('')
      return
    }

    let canceled = false
    void api
      .pageText(selected.pageResultId)
      .then((response) => !canceled && setText(response.text))
      .catch((error) => !canceled && setText(String(error)))

    return () => {
      canceled = true
    }
  }, [selected])

  const words = applied.replace(/　/g, ' ').split(' ').filter(Boolean).slice(0, 5)

  return (
    <>
      <Panel
        title="全文検索"
        hint={
          hits.length > 0
            ? `「${applied}」に一致: ${hits.length} ページ / ${new Set(hits.map((x) => x.documentId)).size} ファイル`
            : '空白区切りで AND 検索します'
        }
        actions={
          <>
            <button type="button" className="primary" onClick={() => void search()} disabled={loading}>
              {loading ? <span className="spinner" /> : null} 検索
            </button>
            {applied ? (
              <a className="button-link" href={api.urls.searchCsv({ keyword: applied, top })}>
                結果を CSV 出力
              </a>
            ) : null}
          </>
        }
      >
        <div className="row">
          <input
            type="search"
            className="grow"
            placeholder="例) 請求書 合計"
            value={keyword}
            onChange={(event) => setKeyword(event.target.value)}
            onKeyDown={(event) => event.key === 'Enter' && void search()}
          />
          <label className="check">
            最大
            <input
              type="number"
              min={10}
              max={5000}
              step={50}
              value={top}
              style={{ width: 90 }}
              onChange={(event) => setTop(Number(event.target.value) || 200)}
            />
          </label>
        </div>
      </Panel>

      <div className="split half">
        <Panel title="ヒットしたページ" tight>
          <div className="table-wrap">
            <table className="grid">
              <thead>
                <tr>
                  <th>ファイル名</th>
                  <th style={{ width: 70 }}>ページ</th>
                  <th style={{ width: 90 }}>文字数</th>
                  <th style={{ width: 150 }}>OCR 日時</th>
                </tr>
              </thead>
              <tbody>
                {hits.map((hit) => (
                  <tr
                    key={hit.pageResultId}
                    aria-selected={selected?.pageResultId === hit.pageResultId}
                    onClick={() => setSelected(hit)}
                  >
                    <td title={hit.filePath}>{hit.fileName}</td>
                    <td className="num">{hit.pageNo}</td>
                    <td className="num">{formatNumber(hit.charCount)}</td>
                    <td>{formatDate(hit.createdAt, false)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {hits.length === 0 ? <Empty>キーワードを入力して検索してください。</Empty> : null}
          </div>
        </Panel>

        <Panel
          title="本文"
          hint={selected ? `${selected.pageNo} ページ` : undefined}
          actions={
            selected ? (
              <a className="button-link" href={api.urls.itemText(selected.jobItemId)} download>
                この文書のテキストを保存
              </a>
            ) : null
          }
        >
          {selected ? (
            <>
              <p className="small mono muted" style={{ marginTop: 0 }}>
                {selected.filePath}
              </p>
              <HighlightedText text={text} keywords={words} />
            </>
          ) : (
            <Empty>左の一覧から行を選んでください。</Empty>
          )}
        </Panel>
      </div>
    </>
  )
}
