import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'

type ToastKind = 'info' | 'success' | 'error'

interface ToastItem {
  id: number
  kind: ToastKind
  message: string
}

interface ToastApi {
  info: (message: string) => void
  success: (message: string) => void
  error: (message: unknown) => void
}

const ToastContext = createContext<ToastApi | null>(null)

let nextId = 1

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([])

  const push = useCallback((kind: ToastKind, message: string) => {
    const id = nextId++
    setItems((previous) => [...previous, { id, kind, message }])
    window.setTimeout(() => setItems((previous) => previous.filter((x) => x.id !== id)), kind === 'error' ? 9000 : 4500)
  }, [])

  const api = useMemo<ToastApi>(
    () => ({
      info: (message) => push('info', message),
      success: (message) => push('success', message),
      error: (error) => push('error', error instanceof Error ? error.message : String(error)),
    }),
    [push],
  )

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toast-stack">
        {items.map((item) => (
          <div key={item.id} className={`toast ${item.kind}`} role="status">
            {item.message}
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}

export function useToast(): ToastApi {
  const context = useContext(ToastContext)
  if (!context) throw new Error('ToastProvider の内側で使ってください。')
  return context
}
