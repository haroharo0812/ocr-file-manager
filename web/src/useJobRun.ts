import { useCallback, useEffect, useRef, useState } from 'react'
import { api, type RunProgress, type RunResult } from './api'

export interface FileStatus {
  status: string
  message: string
}

/**
 * 1 回の OCR 実行を見張るフック。
 * サーバー側は runId で走り続けるので、SSE (/api/runs/{id}/events) で進捗を受け取る。
 * 画面を離れて戻ってきた場合も、溜まっていた進捗がまとめて流れてくる。
 */
export function useJobRun() {
  const [runId, setRunId] = useState<string | null>(null)
  const [title, setTitle] = useState<string>('')
  const [progress, setProgress] = useState<RunProgress | null>(null)
  const [log, setLog] = useState<string[]>([])
  const [result, setResult] = useState<RunResult | null>(null)
  const [running, setRunning] = useState(false)
  const [fileStatuses, setFileStatuses] = useState<Record<string, FileStatus>>({})

  const sourceRef = useRef<EventSource | null>(null)

  const close = useCallback(() => {
    sourceRef.current?.close()
    sourceRef.current = null
  }, [])

  useEffect(() => close, [close])

  const attach = useCallback(
    (id: string, runTitle = '') => {
      close()
      setRunId(id)
      setTitle(runTitle)
      setProgress(null)
      setResult(null)
      setLog([])
      setFileStatuses({})
      setRunning(true)

      const source = new EventSource(`/api/runs/${id}/events`)
      sourceRef.current = source

      source.addEventListener('progress', (event) => {
        const item = JSON.parse((event as MessageEvent).data) as RunProgress
        setProgress(item)
        setLog((previous) => {
          const next = [...previous, item.message]
          // 画面が重くならないよう直近 2000 行だけ残す
          return next.length > 2000 ? next.slice(next.length - 2000) : next
        })

        if (item.currentFile && item.itemStatus) {
          setFileStatuses((previous) => ({
            ...previous,
            [item.currentFile as string]: { status: item.itemStatus as string, message: item.message },
          }))
        }
      })

      const finish = (event: Event) => {
        const payload = JSON.parse((event as MessageEvent).data) as RunResult
        setResult(payload)
        setRunning(false)
        close()
      }

      source.addEventListener('done', finish)
      source.addEventListener('error', (event) => {
        // data を持つ error は「実行が失敗した」イベント。持たない場合は接続断
        const data = (event as MessageEvent).data
        if (data) {
          finish(event)
          return
        }

        // 接続が切れたときはスナップショットを取りに行き、終わっていれば確定させる
        void api
          .run(id)
          .then((snapshot) => {
            if (snapshot.completed) {
              setResult(snapshot.result)
              setRunning(false)
              close()
            }
          })
          .catch(() => {
            setRunning(false)
            close()
          })
      })
    },
    [close],
  )

  const cancel = useCallback(async () => {
    if (!runId) return
    try {
      await api.cancelRun(runId)
    } catch {
      // すでに終わっている場合は何もしない
    }
  }, [runId])

  const reset = useCallback(() => {
    close()
    setRunId(null)
    setTitle('')
    setProgress(null)
    setResult(null)
    setLog([])
    setFileStatuses({})
    setRunning(false)
  }, [close])

  return { runId, title, progress, log, result, running, fileStatuses, attach, cancel, reset }
}
