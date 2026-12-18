import type { EChartsOption } from 'echarts'
import * as echarts from 'echarts/core'
import { LineChart } from 'echarts/charts'
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components'
import { CanvasRenderer } from 'echarts/renderers'
import { useEffect, useMemo, useRef } from 'react'
import type { SpeedTestResult } from '../lib/api'
import { chartSummary, formatNumber } from './format'

echarts.use([LineChart, GridComponent, LegendComponent, TooltipComponent, CanvasRenderer])

export function QualityChart({ results }: { results: SpeedTestResult[] }) {
  const ref = useRef<HTMLDivElement>(null)
  const option = useMemo<EChartsOption>(() => {
    const css = getComputedStyle(document.documentElement)
    const color = (token: string) => css.getPropertyValue(token).trim()
    return {
      animation: false,
      tooltip: { trigger: 'axis', backgroundColor: color('--surface'), borderColor: color('--line'), textStyle: { color: color('--text'), fontFamily: 'JetBrains Mono Variable, monospace', fontSize: 13 } },
      legend: { bottom: 0, textStyle: { color: color('--muted'), fontFamily: 'JetBrains Mono Variable, monospace', fontSize: 13 } },
      grid: { left: 52, right: 54, top: 20, bottom: 44 },
      xAxis: { type: 'time', axisLabel: { color: color('--muted'), fontSize: 12 }, axisLine: { lineStyle: { color: color('--line') } } },
      yAxis: [
        { type: 'value', name: 'ms', axisLabel: { color: color('--muted'), fontSize: 12 }, splitLine: { lineStyle: { color: color('--line') } } },
        { type: 'value', name: '%', position: 'right', axisLabel: { color: color('--muted'), fontSize: 12 }, splitLine: { show: false } },
      ],
      series: [
        { name: 'Latency', type: 'line', smooth: true, showSymbol: false, lineStyle: { width: 2.5 }, itemStyle: { color: color('--yellow') }, data: results.filter((r) => r.latencyMs != null).map((r) => [r.timestamp, r.latencyMs]) },
        { name: 'Jitter', type: 'line', smooth: true, showSymbol: false, lineStyle: { width: 2.5, type: 'dashed' }, itemStyle: { color: color('--violet') }, data: results.filter((r) => r.jitterMs != null).map((r) => [r.timestamp, r.jitterMs]) },
        { name: 'Packet loss', type: 'line', smooth: true, showSymbol: false, lineStyle: { width: 2.5, type: 'dotted' }, yAxisIndex: 1, itemStyle: { color: color('--red') }, data: results.filter((r) => r.packetLossPercent != null).map((r) => [r.timestamp, r.packetLossPercent]) },
      ],
    }
  }, [results])

  useEffect(() => {
    if (!ref.current) return
    const chart = echarts.init(ref.current)
    chart.setOption(option)
    const resize = () => chart.resize()
    window.addEventListener('resize', resize)
    return () => { window.removeEventListener('resize', resize); chart.dispose() }
  }, [option])

  const lat = chartSummary(results, 'latencyMs')
  const jit = chartSummary(results, 'jitterMs')
  const summaryLabel = `Connection quality chart: latency latest ${formatNumber(lat.latest, 'ms')}, jitter latest ${formatNumber(jit.latest, 'ms')} over ${results.length} measurements.`

  return (
    <figure className="chart-figure" aria-label="Connection quality figure">
      <div ref={ref} className="chart" role="img" aria-label={summaryLabel} />
      <figcaption className="sr-only">
        <table>
          <caption>Connection quality measurement summary</caption>
          <thead>
            <tr>
              <th scope="col">Metric</th>
              <th scope="col">Samples</th>
              <th scope="col">Min</th>
              <th scope="col">Max</th>
              <th scope="col">Latest</th>
            </tr>
          </thead>
          <tbody>
            <tr>
              <th scope="row">Latency</th>
              <td>{lat.count}</td>
              <td>{formatNumber(lat.min, 'ms')}</td>
              <td>{formatNumber(lat.max, 'ms')}</td>
              <td>{formatNumber(lat.latest, 'ms')}</td>
            </tr>
            <tr>
              <th scope="row">Jitter</th>
              <td>{jit.count}</td>
              <td>{formatNumber(jit.min, 'ms')}</td>
              <td>{formatNumber(jit.max, 'ms')}</td>
              <td>{formatNumber(jit.latest, 'ms')}</td>
            </tr>
          </tbody>
        </table>
      </figcaption>
    </figure>
  )
}
