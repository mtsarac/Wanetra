import type { EChartsOption } from 'echarts'
import * as echarts from 'echarts/core'
import { LineChart } from 'echarts/charts'
import { GridComponent, LegendComponent, TooltipComponent } from 'echarts/components'
import { CanvasRenderer } from 'echarts/renderers'
import { useEffect, useMemo, useRef } from 'react'
import type { SpeedTestResult } from '../lib/api'
import { chartSummary, formatNumber } from './format'

echarts.use([LineChart, GridComponent, LegendComponent, TooltipComponent, CanvasRenderer])

export function ThroughputChart({ results }: { results: SpeedTestResult[] }) {
  const ref = useRef<HTMLDivElement>(null)
  const option = useMemo<EChartsOption>(() => {
    const css = getComputedStyle(document.documentElement)
    const color = (token: string) => css.getPropertyValue(token).trim()
    return {
      animation: false,
      tooltip: { trigger: 'axis', backgroundColor: color('--surface'), borderColor: color('--line'), textStyle: { color: color('--text'), fontFamily: 'JetBrains Mono Variable, monospace', fontSize: 13 } },
      legend: { bottom: 0, textStyle: { color: color('--muted'), fontFamily: 'JetBrains Mono Variable, monospace', fontSize: 13 } },
      grid: { left: 52, right: 20, top: 20, bottom: 44 },
      xAxis: { type: 'time', axisLabel: { color: color('--muted'), fontSize: 12 }, axisLine: { lineStyle: { color: color('--line') } } },
      yAxis: { type: 'value', axisLabel: { color: color('--muted'), fontSize: 12 }, splitLine: { lineStyle: { color: color('--line') } } },
      series: [
        { name: 'Download', type: 'line', smooth: true, showSymbol: false, lineStyle: { width: 2.5 }, itemStyle: { color: color('--blue') }, data: results.filter((r) => r.downloadMbps != null).map((r) => [r.timestamp, r.downloadMbps]) },
        { name: 'Upload', type: 'line', smooth: true, showSymbol: false, lineStyle: { width: 2.5, type: 'dashed' }, itemStyle: { color: color('--green') }, data: results.filter((r) => r.uploadMbps != null).map((r) => [r.timestamp, r.uploadMbps]) },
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

  const dl = chartSummary(results, 'downloadMbps')
  const ul = chartSummary(results, 'uploadMbps')
  const summaryLabel = `Throughput chart: download latest ${formatNumber(dl.latest, 'Mbps')}, upload latest ${formatNumber(ul.latest, 'Mbps')} over ${results.length} measurements.`

  return (
    <figure className="chart-figure" aria-label="Throughput history figure">
      <div ref={ref} className="chart" role="img" aria-label={summaryLabel} />
      <figcaption className="sr-only">
        <table>
          <caption>Throughput measurement summary</caption>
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
              <th scope="row">Download</th>
              <td>{dl.count}</td>
              <td>{formatNumber(dl.min, 'Mbps')}</td>
              <td>{formatNumber(dl.max, 'Mbps')}</td>
              <td>{formatNumber(dl.latest, 'Mbps')}</td>
            </tr>
            <tr>
              <th scope="row">Upload</th>
              <td>{ul.count}</td>
              <td>{formatNumber(ul.min, 'Mbps')}</td>
              <td>{formatNumber(ul.max, 'Mbps')}</td>
              <td>{formatNumber(ul.latest, 'Mbps')}</td>
            </tr>
          </tbody>
        </table>
      </figcaption>
    </figure>
  )
}
