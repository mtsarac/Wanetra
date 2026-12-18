import type { SpeedTestResult } from '../lib/api'

export function formatNumber(value: number | null | undefined, unit: string) {
  return value == null ? '—' : `${value.toFixed(1)} ${unit}`
}

export function formatTime(value: string | null | undefined) {
  return value ? new Date(value).toLocaleString([], { dateStyle: 'short', timeStyle: 'short' }) : '—'
}

export function chartSummary(results: SpeedTestResult[], key: 'downloadMbps' | 'uploadMbps' | 'latencyMs' | 'jitterMs' | 'packetLossPercent') {
  const values = results.map((r) => r[key]).filter((v): v is number => v != null)
  if (!values.length) return { count: 0, min: null, max: null, latest: null }
  const min = Math.min(...values)
  const max = Math.max(...values)
  const latest = values[values.length - 1]
  return { count: values.length, min, max, latest }
}
