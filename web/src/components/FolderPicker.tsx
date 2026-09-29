import { useCallback, useEffect, useState } from 'react'
import { api, type BrowseResult } from '../api'
import { useToast } from './Toast'

/**
 * WinForms の FolderBrowserDialog の代わり。
 * サーバー上のフォルダを /api/browse でたどって選ぶ。
 */
export function FolderPicker({
  initialPath,
  onSelect,
  onClose,
}: {
  initialPath?: string | null
  onSelect: (path: string) => void
  onClose: () => void
}) {
  const toast = useToast()
  const [data, setData] = useState<BrowseResult | null>(null)
  const [loading, setLoading] = useState(false)
  const [manual, setManual] = useState(initialPath ?? '')

  const load = useCallback(
    async (path: string | null) => {
      setLoading(true)
      try {
        setData(await api.browse(path))
        if (path) setManual(path)
      } catch (error) {
        toast.error(error)
      } finally {
        setLoading(false)
      }
    },
    [toast],
  )

  useEffect(() => {
    void load(initialPath && initialPath.trim() ? initialPath : null)
    // 初回だけ読み込む
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    const handler = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', handler)
    return () => window.removeEventListener('keydown', handler)
  }, [onClose])

  return (
    <div className="modal-backdrop" onMouseDown={(event) => event.target === event.currentTarget && onClose()}>
      <div className="modal" role="dialog" aria-modal="true" aria-label="フォルダを選択">
        <header>フォルダを選択</header>

        <div className="modal-body">
          <div className="row">
            <input
              type="text"
              className="grow"
              value={manual}
              placeholder={'例) C:\\scan\\2026'}
              onChange={(event) => setManual(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === 'Enter') void load(manual.trim())
              }}
            />
            <button type="button" onClick={() => void load(manual.trim() || null)}>
              移動
            </button>
            <button type="button" onClick={() => void load(null)}>
              ドライブ一覧
            </button>
            {data?.parentPath ? (
              <button type="button" onClick={() => void load(data.parentPath)}>
                上へ
              </button>
            ) : null}
          </div>

          {data?.currentPath ? (
            <p className="small muted" style={{ marginBottom: 0 }}>
              現在地: <span className="mono">{data.currentPath}</span>　/　このフォルダ直下の対象ファイル:{' '}
              <b>{data.matchingFileCount}</b> 件
            </p>
          ) : null}

          {loading ? (
            <p className="muted">
              <span className="spinner" /> 読み込み中…
            </p>
          ) : (
            <ul className="folder-list">
              {(data?.directories ?? []).map((entry) => (
                <li key={entry.fullPath}>
                  <button type="button" onDoubleClick={() => void load(entry.fullPath)} onClick={() => void load(entry.fullPath)}>
                    📁 {entry.name}
                  </button>
                </li>
              ))}
              {(data?.directories ?? []).length === 0 ? <li><div className="empty">サブフォルダはありません。</div></li> : null}
            </ul>
          )}
        </div>

        <footer>
          <button type="button" onClick={onClose}>
            キャンセル
          </button>
          <button
            type="button"
            className="primary"
            disabled={!manual.trim() && !data?.currentPath}
            onClick={() => {
              const selected = (manual.trim() || data?.currentPath) ?? ''
              if (selected) onSelect(selected)
              onClose()
            }}
          >
            このフォルダを使う
          </button>
        </footer>
      </div>
    </div>
  )
}
