import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { api, getHistory, type MetricBaseline } from '../lib/api'
import { Button } from '../components/ui/button'
import { ConnectionSummary } from '../connectivity/ConnectionSummary'
import { formatNumber, formatTime } from './format'
import { BaselineMetric, Metric } from './Metric'
import { QualityChart } from './QualityChart'
import { ThroughputChart } from './ThroughputChart'

type Range = '6H' | '24H' | '7D' | '30D' | '90D' | 'Custom'

const ranges: Record<Exclude<Range, 'Custom'>, number> = {
  '6H': 6 * 60 * 60 * 1000,
  '24H': 24 * 60 * 60 * 1000,
  '7D': 7 * 24 * 60 * 60 * 1000,
  '30D': 30 * 24 * 60 * 60 * 1000,
  '90D': 90 * 24 * 60 * 60 * 1000,
}

export default function DashboardPage() {
  const client = useQueryClient()
  const [range, setRange] = useState<Range>('24H')
  const [customFrom, setCustomFrom] = useState(() => new Date(Date.now() - 7 * 24 * 60 * 60 * 1000).toISOString().slice(0, 10))
  const [customTo, setCustomTo] = useState(() => new Date().toISOString().slice(0, 10))
  const latest = useQuery({ queryKey: ['latest'], queryFn: api.getLatest, retry: false })
  const status = useQuery({
    queryKey: ['status'],
    queryFn: api.getStatus,
    refetchInterval: (query) => query.state.data?.state === 'running' ? 2000 : false,
  })
  const schedule = useQuery({ queryKey: ['schedule'], queryFn: api.getSchedule })
  const baseline = useQuery({ queryKey: ['baseline'], queryFn: api.getBaseline })
  const activeAlert = useQuery({ queryKey: ['active-alert'], queryFn: api.getActiveAlert })
  const history = useQuery({
    queryKey: ['history', range, customFrom, customTo],
    queryFn: () => {
      const from = range === 'Custom' ? new Date(`${customFrom}T00:00:00`) : new Date(Date.now() - ranges[range])
      const to = range === 'Custom' ? new Date(`${customTo}T23:59:59.999`) : undefined
      return getHistory(from, to)
    },
  })
  const recent = useQuery({
    queryKey: ['recent-history'],
    queryFn: () => api.getHistoryPage({ page: 1, pageSize: 6, sort: 'desc' }),
  })
  const run = useMutation({
    mutationFn: api.runSpeedTest,
    onSuccess: () => client.invalidateQueries({ queryKey: ['status'] }),
  })
  const wasRunning = useRef(false)

  useEffect(() => {
    if (status.data?.state === 'running') {
      wasRunning.current = true
      return
    }
    if (!wasRunning.current) return
    wasRunning.current = false
    void client.invalidateQueries({ queryKey: ['latest'] })
    void client.invalidateQueries({ queryKey: ['history'] })
    void client.invalidateQueries({ queryKey: ['recent-history'] })
    void client.invalidateQueries({ queryKey: ['baseline'] })
    void client.invalidateQueries({ queryKey: ['active-alert'] })
    void client.invalidateQueries({ queryKey: ['status'] })
  }, [client, status.data?.state])

  const error = latest.error ?? status.error ?? schedule.error ?? baseline.error ?? activeAlert.error ?? history.error ?? recent.error ?? run.error
  const baselineUnavailable: MetricBaseline = { available: false, validSamples: 0, baselineMbps: null, latestMbps: null, percentChange: null }

  const runState = status.data?.state ?? 'idle'
  const chipClass = `status-chip ${runState === 'running' ? 'running' : runState === 'failed' ? 'failed' : ''}`
  const isRunning = runState === 'running' || run.isPending

  return (
    <main id="main-content" className="page-content dashboard-page">
      <header className="page-title">
        <div>
          <p className="kicker">Connection overview</p>
          <h1>Network pulse</h1>
        </div>
        <div className={chipClass} role="status" aria-live="polite">
          <i className={`status-dot ${runState === 'running' ? 'pulse' : runState === 'idle' ? 'on' : ''}`} aria-hidden="true" />
          <span>Test {runState}</span>
        </div>
      </header>
      {error && <div className="error" role="alert">{error instanceof Error ? error.message : 'Could not load dashboard data.'}</div>}
      {activeAlert.data && (
        <section className="active-alert" aria-live="polite">
          <div>
            <p className="kicker">Active degradation</p>
            <strong>{activeAlert.data.reason}</strong>
            <small>{activeAlert.data.notificationDeliveries.length ? activeAlert.data.notificationDeliveries.map((delivery) => `${delivery.provider}: ${delivery.status}`).join(' · ') : 'No provider notifications configured'}</small>
          </div>
          <div>
            <span>{activeAlert.data.status}</span>
            <small>Since {formatTime(activeAlert.data.startedAt)}</small>
          </div>
        </section>
      )}
      <ConnectionSummary />
      <section className="metrics" aria-label="Key connection metrics">
        <Metric label="Download" value={formatNumber(latest.data?.downloadMbps, 'Mbps')} tone="blue" />
        <Metric label="Upload" value={formatNumber(latest.data?.uploadMbps, 'Mbps')} tone="green" />
        <Metric label="Latency" value={formatNumber(latest.data?.latencyMs, 'ms')} tone="white" />
        <Metric label="Jitter" value={formatNumber(latest.data?.jitterMs, 'ms')} tone="violet" />
        <Metric label="Packet loss" value={formatNumber(latest.data?.packetLossPercent, '%')} tone="rose" />
        <div className="action-metric">
          <span>Last test · {formatTime(latest.data?.timestamp)}</span>
          <Button
            disabled={isRunning}
            aria-disabled={isRunning}
            onClick={() => {
              if (!isRunning) run.mutate()
            }}
          >
            {isRunning ? 'Running…' : 'Run speed test'}
          </Button>
        </div>
      </section>
      <section className="panel baseline">
        <div className="panel-head">
          <div>
            <p className="kicker">Seven-day baseline</p>
            <h2>Current vs baseline</h2>
          </div>
          <span className="muted">{baseline.isLoading ? 'Loading…' : 'Successful measurements only'}</span>
        </div>
        <div className="baseline-grid">
          <BaselineMetric label="Download" metric={baseline.data?.download ?? baselineUnavailable} />
          <BaselineMetric label="Upload" metric={baseline.data?.upload ?? baselineUnavailable} />
        </div>
      </section>
      <section className="workspace">
        <div className="panel chart-panel">
          <div className="panel-head">
            <div>
              <p className="kicker">Throughput</p>
              <h2>Speed history</h2>
            </div>
            <div className="range-tabs" role="group" aria-label="Time range">
              {([...Object.keys(ranges), 'Custom'] as Range[]).map((item) => (
                <Button
                  variant="ghost"
                  size="sm"
                  className={range === item ? 'selected' : ''}
                  key={item}
                  aria-pressed={range === item}
                  onClick={() => setRange(item)}
                >
                  {item}
                </Button>
              ))}
            </div>
          </div>
          {range === 'Custom' && (
            <div className="chart-dates">
              <label>
                <span>From</span>
                <input type="date" value={customFrom} max={customTo} onChange={(event) => setCustomFrom(event.target.value)} />
              </label>
              <label>
                <span>To</span>
                <input type="date" value={customTo} min={customFrom} onChange={(event) => setCustomTo(event.target.value)} />
              </label>
            </div>
          )}
          {history.isLoading ? (
            <div className="empty">Loading measurements…</div>
          ) : history.data?.length ? (
            <ThroughputChart results={history.data} />
          ) : (
            <div className="empty">No measurements in selected range.</div>
          )}
        </div>
        <aside className="panel schedule" aria-labelledby="schedule-heading">
          <p id="schedule-heading" className="kicker">Schedule</p>
          <div className="schedule-state">
            <i className={`status-dot ${schedule.data?.enabled ? 'on' : ''}`} aria-hidden="true" />
            <span>{schedule.data?.enabled ? 'Enabled' : 'Disabled'}</span>
          </div>
          <dl>
            <dt>Expression</dt>
            <dd>{schedule.data?.cronExpression ?? '—'}</dd>
            <dt>Timezone</dt>
            <dd>{schedule.data?.timezone ?? '—'}</dd>
            <dt>Next run</dt>
            <dd>{formatTime(schedule.data?.nextRuns[0])}</dd>
          </dl>
        </aside>
      </section>
      <section className="panel quality-panel">
        <div className="panel-head">
          <div>
            <p className="kicker">Connection quality</p>
            <h2>Latency and jitter</h2>
          </div>
          <span className="muted">{history.data?.length ?? 0} measurements in selected range · packet loss only reported by some engines</span>
        </div>
        {history.isLoading ? (
          <div className="empty">Loading measurements…</div>
        ) : history.data?.length ? (
          <QualityChart results={history.data} />
        ) : (
          <div className="empty">No measurements in selected range.</div>
        )}
      </section>
      <section className="panel recent">
        <div className="panel-head">
          <div>
            <p className="kicker">Recent measurements</p>
            <h2>Latest readings</h2>
          </div>
          <span className="muted">{latest.data ? `Updated ${formatTime(latest.data.timestamp)}` : '—'}</span>
        </div>
        {recent.isLoading ? (
          <div className="empty">Loading recent measurements…</div>
        ) : recent.data?.items.length ? (
          <div className="table-wrap" tabIndex={0} role="region" aria-label="Recent measurements table">
            <table>
              <caption className="sr-only">Recent speed test results</caption>
              <thead>
                <tr>
                  <th scope="col">Time</th>
                  <th scope="col">Download</th>
                  <th scope="col">Upload</th>
                  <th scope="col">Latency</th>
                  <th scope="col">Jitter</th>
                  <th scope="col">Result</th>
                </tr>
              </thead>
              <tbody>
                {recent.data.items.map((item) => (
                  <tr key={item.id}>
                    <td>{formatTime(item.timestamp)}</td>
                    <td>{formatNumber(item.downloadMbps, 'Mbps')}</td>
                    <td>{formatNumber(item.uploadMbps, 'Mbps')}</td>
                    <td>{formatNumber(item.latencyMs, 'ms')}</td>
                    <td>{formatNumber(item.jitterMs, 'ms')}</td>
                    <td className={item.success ? 'success' : 'failure'}>{item.success ? 'Success' : 'Failed'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <div className="empty">No tests have been recorded yet.</div>
        )}
      </section>
    </main>
  )
}
