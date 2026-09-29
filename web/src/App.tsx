import { useCallback, useEffect, useState } from 'react'
import { api, type Health, type Settings } from './api'
import { RunStatus } from './components/Common'
import { useToast } from './components/Toast'
import { DocumentsPanel } from './panels/DocumentsPanel'
import { FileOcrPanel } from './panels/FileOcrPanel'
import { FolderOcrPanel } from './panels/FolderOcrPanel'
import { HistoryPanel } from './panels/HistoryPanel'
import { SearchPanel } from './panels/SearchPanel'
import { SettingsPanel } from './panels/SettingsPanel'
import { useJobRun } from './useJobRun'

const TABS = [
  { id: 'file', label: '① ファイル選択 OCR' },
  { id: 'folder', label: '② フォルダ一括 OCR' },
  { id: 'history', label: '③ 履歴と結果' },
  { id: 'documents', label: '管理台帳' },
  { id: 'search', label: '全文検索' },
  { id: 'settings', label: '設定' },
] as const

type TabId = (typeof TABS)[number]['id']

function currentTabFromHash(): TabId {
  const hash = window.location.hash.replace('#', '')
  return (TABS.find((x) => x.id === hash)?.id ?? 'file') as TabId
}

export default function App() {
  const toast = useToast()

  const [tab, setTab] = useState<TabId>(currentTabFromHash)
  const [health, setHealth] = useState<Health | null>(null)
  const [settings, setSettings] = useState<Settings | null>(null)
  const [loading, setLoading] = useState(true)

  // 履歴 / 管理台帳から始めた再実行は、どのタブにいても進捗が見えるようにする
  const background = useJobRun()

  const loadHealth = useCallback(async () => {
    try {
      const result = await api.health()
      setHealth(result)

      if (result.schemaReady) {
        setSettings(await api.getSettings())
      }

      if (result.recoveredJobs > 0) {
        toast.info(`中断されていた履歴 ${result.recoveredJobs} 件を「中止」として記録しました。`)
      }
    } catch (error) {
      toast.error(error)
    } finally {
      setLoading(false)
    }
  }, [toast])

  useEffect(() => {
    void loadHealth()
  }, [loadHealth])

  useEffect(() => {
    const handler = () => setTab(currentTabFromHash())
    window.addEventListener('hashchange', handler)
    return () => window.removeEventListener('hashchange', handler)
  }, [])

  const changeTab = useCallback((id: TabId) => {
    window.location.hash = id
    setTab(id)
  }, [])

  const onRerunStarted = useCallback(
    (runId: string) => {
      background.attach(runId, '再実行')
    },
    [background],
  )

  return (
    <div className="app">
      <header className="app-header">
        <h1 className="app-title">
          OCR ファイル管理システム
          <span>Web 版</span>
        </h1>
        <div className="grow" />
        <span className="small muted">
          {health?.activeLanguage ? `OCR 言語: ${health.activeLanguage}` : ''}
          {health?.languages.length === 0 ? '　⚠ 利用できる OCR 言語がありません' : ''}
        </span>
      </header>

      <nav className="tabs" role="tablist">
        {TABS.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            className="tab"
            aria-selected={tab === item.id}
            onClick={() => changeTab(item.id)}
          >
            {item.label}
            {item.id === 'history' && background.running ? <span className="badge">実行中</span> : null}
          </button>
        ))}
      </nav>

      <main className="app-main">
        {loading ? (
          <p className="muted">
            <span className="spinner" /> 読み込み中…
          </p>
        ) : !health?.databaseConnected ? (
          <div className="notice error">
            データベースに接続できません。{health?.message}
            <div style={{ marginTop: 8 }}>
              <button type="button" onClick={() => changeTab('settings')}>
                設定タブを開く
              </button>
            </div>
          </div>
        ) : !health.schemaReady ? (
          <div className="notice warn">
            必要なテーブルが見つかりません。設定タブの「DB を初期化」を実行してください。
            <div style={{ marginTop: 8 }}>
              <button type="button" onClick={() => changeTab('settings')}>
                設定タブを開く
              </button>
            </div>
          </div>
        ) : null}

        {background.running || background.result ? (
          <section className="panel">
            <div className="panel-head">
              <h2>
                バックグラウンド実行
                <span className="hint">　{background.title}</span>
              </h2>
              {!background.running ? (
                <button type="button" className="ghost" onClick={background.reset}>
                  閉じる
                </button>
              ) : null}
            </div>
            <div className="panel-body">
              <RunStatus
                running={background.running}
                progress={background.progress}
                result={background.result}
                onCancel={() => void background.cancel()}
              />
            </div>
          </section>
        ) : null}

        {settings && health?.schemaReady ? (
          <>
            {tab === 'file' ? (
              <FileOcrPanel languages={health.languages} defaultLanguage={settings.languageTag} />
            ) : null}

            {tab === 'folder' ? (
              <FolderOcrPanel languages={health.languages} settings={settings} onSettingsChanged={() => void loadHealth()} />
            ) : null}

            {tab === 'history' ? <HistoryPanel onRerunStarted={onRerunStarted} /> : null}

            {tab === 'documents' ? <DocumentsPanel onRerunStarted={onRerunStarted} /> : null}

            {tab === 'search' ? <SearchPanel /> : null}

            {tab === 'settings' ? (
              <SettingsPanel
                health={health}
                languages={health.languages}
                settings={settings}
                onSaved={setSettings}
                onHealthChanged={() => void loadHealth()}
              />
            ) : null}
          </>
        ) : tab === 'settings' && health ? (
          <SettingsPanel
            health={health}
            languages={health.languages}
            settings={
              settings ?? {
                languageTag: 'ja',
                normalizeText: true,
                saveTextLines: true,
                renderDpi: 300,
                maxDimension: 10000,
                minDimension: 1200,
                maxDegreeOfParallelism: 2,
                skipUnchangedFiles: true,
                maxFileSizeMb: 200,
                targetExtensions: '.pdf;.tif;.tiff;.png;.jpg;.jpeg;.bmp;.gif',
                excludeFolders: '$RECYCLE.BIN;System Volume Information;.git;node_modules;obj;bin',
                retentionDays: 365,
              }
            }
            onSaved={setSettings}
            onHealthChanged={() => void loadHealth()}
          />
        ) : null}
      </main>

      <footer className="app-footer">
        <span className={`status-dot ${health?.databaseConnected ? 'ok' : 'ng'}`} />
        <span>{health?.message ?? '接続を確認しています…'}</span>
        <div className="grow" />
        <span>OCR エンジン: Windows 標準 OCR（上限 {health?.maxImageDimension ?? '-'} px）</span>
        <span>v{health?.version ?? '1.0.0'}</span>
      </footer>
    </div>
  )
}
