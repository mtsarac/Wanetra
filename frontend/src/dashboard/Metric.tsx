import type { MetricBaseline } from '../lib/api'
import { formatNumber } from './format'

export function Metric({ label, value, tone }: { label: string; value: string; tone: string }) {
  return (
    <div className="metric">
      <span>{label}</span>
      <strong className={tone}>{value}</strong>
    </div>
  )
}

export function BaselineMetric({ label, metric }: { label: string; metric: MetricBaseline }) {
  return (
    <div className="baseline-metric">
      <span>{label}</span>
      {metric.available ? (
        <>
          <strong>{formatNumber(metric.latestMbps, 'Mbps')}</strong>
          <small>Baseline {formatNumber(metric.baselineMbps, 'Mbps')} · {metric.percentChange == null ? '—' : `${metric.percentChange >= 0 ? '+' : ''}${metric.percentChange.toFixed(1)}%`}</small>
        </>
      ) : (
        <small>Collecting baseline data · {metric.validSamples}/10 samples</small>
      )}
    </div>
  )
}
