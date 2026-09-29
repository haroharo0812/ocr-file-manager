/**
 * ASP.NET Core 側 (/api/**) の呼び出しをまとめたもの。
 * 型はサーバーの DTO (Contracts.cs) と 1 対 1 で対応させている。
 */

export interface Language {
  languageTag: string
  displayName: string
}

export interface Health {
  databaseConnected: boolean
  schemaReady: boolean
  message: string
  dataSource: string
  databaseName: string
  languages: Language[]
  activeLanguage: string | null
  maxImageDimension: number
  recoveredJobs: number
  version: string
}

export interface Settings {
  languageTag: string
  normalizeText: boolean
  saveTextLines: boolean
  renderDpi: number
  maxDimension: number
  minDimension: number
  maxDegreeOfParallelism: number
  skipUnchangedFiles: boolean
  maxFileSizeMb: number
  targetExtensions: string
  excludeFolders: string
  retentionDays: number
}

export interface ScanPreview {
  fileCount: number
  totalBytes: number
  byExtension: { extension: string; count: number; bytes: number }[]
  skipped: { path: string; reason: string }[]
  inaccessibleFolders: string[]
}

export interface Job {
  jobId: number
  jobType: string
  jobName: string | null
  targetPath: string | null
  status: string
  totalCount: number
  successCount: number
  failedCount: number
  skippedCount: number
  totalPageCount: number
  totalCharCount: number
  engineName: string | null
  languageTag: string | null
  machineName: string | null
  executedBy: string | null
  startedAt: string
  finishedAt: string | null
  elapsedSec: number
  errorMessage: string | null
}

export interface JobItem {
  jobItemId: number
  jobId: number
  documentId: number | null
  fileName: string
  sourcePath: string
  fileSize: number
  status: string
  pageCount: number
  charCount: number
  elapsedSec: number
  engineName: string | null
  languageTag: string | null
  skipReason: string | null
  errorMessage: string | null
  startedAt: string | null
  finishedAt: string | null
}

export interface PageResult {
  pageResultId: number
  pageNo: number
  charCount: number
  lineCount: number
  imageWidth: number | null
  imageHeight: number | null
  textAngle: number | null
  elapsedMs: number | null
  textContent: string
}

export interface LogEntry {
  createdAt: string
  level: string
  message: string
}

export interface DocumentRow {
  documentId: number
  filePath: string
  fileName: string
  folderPath: string
  fileExtension: string
  fileSize: number
  pageCount: number
  totalCharCount: number
  latestStatus: string
  latestJobId: number | null
  latestJobItemId: number | null
  latestOcrAt: string | null
  ocrCount: number
  fileExists: boolean
}

export interface SearchHit {
  documentId: number | null
  fileName: string
  filePath: string
  pageResultId: number
  pageNo: number
  charCount: number
  createdAt: string
  jobId: number
  jobItemId: number
  textPreview: string
}

export interface WatchFolder {
  folderId: number
  folderPath: string
  includeSubfolders: boolean
  fileFilter: string | null
  isEnabled: boolean
  note: string | null
  lastRunAt: string | null
  exists: boolean
}

export interface BrowseResult {
  currentPath: string | null
  parentPath: string | null
  directories: { name: string; fullPath: string }[]
  matchingFileCount: number
}

export interface RunProgress {
  jobId: number
  completed: number
  total: number
  success: number
  failed: number
  skipped: number
  percent: number
  currentFile: string | null
  message: string
  itemStatus: string | null
}

export interface RunResult {
  runId: string
  jobId: number
  status: string
  total: number
  success: number
  failed: number
  skipped: number
  totalPages: number
  totalChars: number
  elapsedSeconds: number
  summary: string
  log: string[]
  error: string | null
}

export interface RunSnapshot {
  runId: string
  title: string
  startedAt: string
  completed: boolean
  latest: RunProgress | null
  progress: RunProgress[]
  result: RunResult | null
}

export class ApiError extends Error {}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, {
    ...init,
    headers: {
      ...(init?.body && !(init.body instanceof FormData) ? { 'Content-Type': 'application/json' } : {}),
      ...init?.headers,
    },
  })

  if (!response.ok) {
    let message = `${response.status} ${response.statusText}`
    try {
      const body = await response.json()
      if (body?.error) message = body.error
      else if (body?.message) message = body.message
      else if (body?.title) message = body.title
    } catch {
      // JSON でないエラー応答はステータスだけ見せる
    }
    throw new ApiError(message)
  }

  if (response.status === 204) return undefined as T
  const text = await response.text()
  return (text ? JSON.parse(text) : undefined) as T
}

const json = (body: unknown): RequestInit => ({
  method: 'POST',
  body: JSON.stringify(body),
})

function query(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value === null || value === undefined || value === '') continue
    search.set(key, String(value))
  }
  const text = search.toString()
  return text ? `?${text}` : ''
}

export const api = {
  health: () => request<Health>('/api/health'),
  initializeDatabase: () => request<{ ok: boolean; message: string; log: string }>('/api/database/initialize', { method: 'POST' }),
  languages: () => request<Language[]>('/api/ocr/languages'),

  getSettings: () => request<Settings>('/api/settings'),
  saveSettings: (settings: Settings) =>
    request<Settings>('/api/settings', { method: 'PUT', body: JSON.stringify(settings) }),

  watchFolders: () => request<WatchFolder[]>('/api/watch-folders'),
  addWatchFolder: (body: { folderPath: string; includeSubfolders: boolean; fileFilter?: string | null; note?: string | null }) =>
    request<{ folderId: number }>('/api/watch-folders', json(body)),
  deleteWatchFolder: (id: number) => request<void>(`/api/watch-folders/${id}`, { method: 'DELETE' }),
  toggleWatchFolder: (id: number) => request<WatchFolder>(`/api/watch-folders/${id}/toggle`, { method: 'POST' }),

  browse: (path?: string | null) => request<BrowseResult>(`/api/browse${query({ path })}`),
  scanPreview: (body: { folderPath: string; includeSubfolders: boolean; extensionFilter?: string | null }) =>
    request<ScanPreview>('/api/scan/preview', json(body)),

  runFiles: (body: { paths: string[]; force: boolean; languageTag?: string | null }) =>
    request<{ runId: string; title: string }>('/api/jobs/files', json(body)),
  runFolder: (body: {
    folderPath: string
    includeSubfolders: boolean
    extensionFilter?: string | null
    force: boolean
    languageTag?: string | null
    watchFolderId?: number | null
  }) => request<{ runId: string; title: string }>('/api/jobs/folder', json(body)),
  rerun: (paths: string[]) => request<{ runId: string; title: string }>('/api/jobs/rerun', json({ paths, force: true })),
  upload: (form: FormData) =>
    request<{ runId: string; title: string; saved: string[]; rejected: string[] }>('/api/jobs/upload', {
      method: 'POST',
      body: form,
    }),

  run: (runId: string) => request<RunSnapshot>(`/api/runs/${runId}`),
  cancelRun: (runId: string) => request<{ canceled: boolean }>(`/api/runs/${runId}/cancel`, { method: 'POST' }),
  activeRuns: () => request<{ runId: string; title: string; startedAt: string; latest: RunProgress | null }[]>('/api/runs'),

  jobs: (params: {
    from?: string | null
    to?: string | null
    jobType?: string | null
    status?: string | null
    keyword?: string | null
    top?: number
  }) => request<Job[]>(`/api/jobs${query(params)}`),
  jobItems: (jobId: number) => request<JobItem[]>(`/api/jobs/${jobId}/items`),
  jobLogs: (jobId: number) => request<LogEntry[]>(`/api/jobs/${jobId}/logs`),

  itemText: (jobItemId: number) => request<{ text: string }>(`/api/items/${jobItemId}/text`),
  itemPages: (jobItemId: number) => request<PageResult[]>(`/api/items/${jobItemId}/pages`),
  pageText: (pageResultId: number) => request<{ text: string }>(`/api/pages/${pageResultId}/text`),

  documents: (params: { keyword?: string | null; status?: string | null; top?: number }) =>
    request<DocumentRow[]>(`/api/documents${query(params)}`),
  documentText: (documentId: number) => request<{ text: string }>(`/api/documents/${documentId}/text`),
  search: (params: { keyword: string; top?: number }) => request<SearchHit[]>(`/api/search${query(params)}`),

  purge: (days?: number) => request<{ deleted: number; before: string }>('/api/history/purge', json({ days })),

  // ダウンロード用 URL (ブラウザに直接開かせる)
  urls: {
    jobsCsv: (params: Record<string, string | number | null | undefined>) => `/api/jobs/export.csv${query(params)}`,
    jobItemsCsv: (jobId: number) => `/api/jobs/${jobId}/items/export.csv`,
    jobText: (jobId: number) => `/api/jobs/${jobId}/text.txt`,
    itemText: (jobItemId: number) => `/api/items/${jobItemId}/text.txt`,
    documentsCsv: (params: Record<string, string | number | null | undefined>) => `/api/documents/export.csv${query(params)}`,
    searchCsv: (params: Record<string, string | number | null | undefined>) => `/api/search/export.csv${query(params)}`,
    rawFile: (path: string) => `/api/files/raw${query({ path })}`,
  },
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / 1024 / 1024).toFixed(1)} MB`
  return `${(bytes / 1024 / 1024 / 1024).toFixed(2)} GB`
}

export function formatDate(value: string | null | undefined, withSeconds = true): string {
  if (!value) return '-'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return '-'

  const pad = (n: number) => String(n).padStart(2, '0')
  const base = `${date.getFullYear()}/${pad(date.getMonth() + 1)}/${pad(date.getDate())} ${pad(date.getHours())}:${pad(date.getMinutes())}`
  return withSeconds ? `${base}:${pad(date.getSeconds())}` : base
}

export function formatNumber(value: number): string {
  return value.toLocaleString('ja-JP')
}
