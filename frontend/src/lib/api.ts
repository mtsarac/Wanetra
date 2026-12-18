import type { components } from './api-schema'

type ApiSchemas = components['schemas']

export type SpeedTestResult = ApiSchemas['SpeedTestResultResponse']

export type SpeedTestStatus = ApiSchemas['SpeedTestStatusResponse']

export type SpeedTestHistoryPage = ApiSchemas['SpeedTestHistoryResponse']

export type HistoryQuery = {
  from?: Date
  to?: Date
  success?: boolean
  page?: number
  pageSize?: number
  sort?: 'asc' | 'desc'
}

export type Schedule = ApiSchemas['ScheduleResponse']

export type AlertRule = ApiSchemas['AlertRuleResponse']

export type AlertRuleUpdate = ApiSchemas['AlertRuleUpdateRequest']

export type NotificationDelivery = ApiSchemas['NotificationDeliveryResponse']

export type DegradationEvent = ApiSchemas['DegradationEventResponse']

export type SettingType = 'choice' | 'integer' | 'boolean' | 'text'
export type SettingGroup = 'speedtest' | 'retention' | 'probes' | 'lan'
export type SettingSource = 'default' | 'stored' | 'environment'
export type SettingLockReason = 'environment' | 'restricted'

export type Setting = ApiSchemas['SettingResponse']

export type SettingsResponse = ApiSchemas['SettingsListResponse']

export type SettingUpdates = Record<string, string | number | boolean | null>

export type MetricBaseline = ApiSchemas['MetricBaseline']

export type Baseline = ApiSchemas['BaselineSnapshot']

export type ActiveAlert = ApiSchemas['ActiveAlertResponse']

export type NotificationConfiguration = ApiSchemas['NotificationConfigurationResponse']

export type NotificationConfigurationList = ApiSchemas['NotificationConfigurationListResponse']

export type NotificationTestTarget =
  | Pick<ApiSchemas['NotificationTestRequest'], 'id'>
  | Pick<ApiSchemas['NotificationTestRequest'], 'provider' | 'configurationJson'>

export type ProbeKind = 'icmp' | 'tcp' | 'dns' | 'http'
export type ProbeRole = 'gateway' | 'internet' | 'dns' | 'custom'

export type ProbeTarget = Omit<ApiSchemas['ProbeTargetResponse'], 'kind' | 'role'> & {
  kind: ProbeKind
  role: ProbeRole
}

export type ProbeTargetInput = Omit<ProbeTarget, 'id' | 'createdAt' | 'deviceId'>

export type LayerState = 'up' | 'down' | 'unknown'
export type OutageScope = 'localNetwork' | 'wan' | 'dns'
export type ConnectivityState = 'healthy' | 'degraded' | 'outage' | 'unknown' | 'disabled'

export type ProbeTargetStatus = ApiSchemas['ProbeTargetStatusResponse']

export type Outage = Omit<ApiSchemas['OutageResponse'], 'scope'> & { scope: OutageScope }

export type ConnectivityStatus = Omit<
  ApiSchemas['ConnectivityStatusResponse'],
  'state' | 'scope' | 'layers' | 'activeOutage'
> & {
  state: ConnectivityState
  scope: OutageScope | null
  layers: { gateway: LayerState; internet: LayerState; dns: LayerState }
  activeOutage: Outage | null
}

export type ProbePoint = ApiSchemas['ProbePointResponse']

export type ProbeSeries = ApiSchemas['ProbeSeriesResponse']

export type UptimeRange = '24h' | '7d' | '30d' | '90d'

export type Uptime = ApiSchemas['UptimeResponse']

export type Device = ApiSchemas['DeviceResponse']

export type DeviceUpdate = ApiSchemas['DeviceUpdateRequest']

export type DeviceEvent = ApiSchemas['DeviceEventResponse']

export type ScanRun = ApiSchemas['ScanRunResponse']

export type LanStatus = ApiSchemas['LanStatusResponse']

type ApiError = Partial<ApiSchemas['ApiError']>

export const UNAUTHORIZED_EVENT = 'wanetra:unauthorized'
const CSRF_HEADER = 'X-Wanetra-Request'

export class ApiRequestError extends Error {
  readonly status: number
  readonly code: string | null

  constructor(message: string, status: number, code: string | null) {
    super(message)
    this.name = 'ApiRequestError'
    this.status = status
    this.code = code
  }
}

export type AuthStatus = {
  authEnabled: boolean
  envLocked: boolean
  setupRequired: boolean
  accountExists: boolean
  authenticated: boolean
  username: string | null
  metricsTokenConfigured: boolean
}

async function apiFetch(url: string, init?: RequestInit): Promise<Response> {
  const method = init?.method?.toUpperCase() ?? 'GET'
  const headers = new Headers(init?.headers)
  if (method !== 'GET' && method !== 'HEAD') headers.set(CSRF_HEADER, '1')

  const response = await fetch(url, { ...init, headers })
  if (response.status === 401 && !url.startsWith('/api/auth/')) {
    window.dispatchEvent(new Event(UNAUTHORIZED_EVENT))
  }
  return response
}

async function failure(response: Response): Promise<ApiRequestError> {
  const body = await response.json().catch(() => null) as ApiError | null
  return new ApiRequestError(body?.message ?? `Request failed (${response.status})`, response.status, body?.code ?? null)
}

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await apiFetch(url, init)

  if (!response.ok) throw await failure(response)

  if (response.status === 204) return undefined as T
  const body = await response.text()
  return body.trim() === '' ? undefined as T : JSON.parse(body) as T
}

function sendJson<T>(method: 'POST' | 'PUT', url: string, body?: unknown): Promise<T> {
  return request<T>(url, {
    method,
    headers: { 'Content-Type': 'application/json' },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
}

const postJson = <T>(url: string, body?: unknown) => sendJson<T>('POST', url, body)

async function getLatest(): Promise<SpeedTestResult | null> {
  const response = await apiFetch('/api/speedtests/latest')
  if (response.status === 404) return null
  if (!response.ok) throw await failure(response)
  return response.json() as Promise<SpeedTestResult>
}

export const api = {
  getLanStatus: () => request<LanStatus>('/api/lan/status'),
  startLanScan: () => postJson<{ status: string }>('/api/lan/scan'),
  getDevices: () => request<Device[]>('/api/devices'),
  updateDevice: (id: number, update: DeviceUpdate) => sendJson<Device>('PUT', `/api/devices/${id}`, update),
  deleteDevice: (id: number) => request<void>(`/api/devices/${id}`, { method: 'DELETE' }),
  markAllDevicesKnown: () => postJson<{ updated: number }>('/api/devices/mark-all-known'),
  getDeviceEvents: (id: number, count = 20) => request<DeviceEvent[]>(`/api/devices/${id}/events?count=${count}`),
  getConnectivity: () => request<ConnectivityStatus>('/api/probes/status'),
  getProbeTargets: () => request<ProbeTarget[]>('/api/probes/targets'),
  createProbeTarget: (input: ProbeTargetInput) => postJson<ProbeTarget>('/api/probes/targets', input),
  updateProbeTarget: (id: number, input: ProbeTargetInput) =>
    sendJson<ProbeTarget>('PUT', `/api/probes/targets/${id}`, input),
  deleteProbeTarget: (id: number) => request<void>(`/api/probes/targets/${id}`, { method: 'DELETE' }),
  getProbeSeries: (targetId: number, from: Date, to: Date) => {
    const params = new URLSearchParams({
      targetId: String(targetId),
      from: from.toISOString(),
      to: to.toISOString(),
    })
    return request<ProbeSeries>(`/api/probes/series?${params}`)
  },
  getOutages: (count = 20) => request<Outage[]>(`/api/outages?count=${count}`),
  getUptime: (range: UptimeRange) => request<Uptime>(`/api/uptime?range=${range}`),
  getAuthStatus: () => request<AuthStatus>('/api/auth/status'),
  setupAuth: (setupCode: string, username: string, password: string) =>
    postJson<AuthStatus>('/api/auth/setup', { setupCode, username, password } satisfies ApiSchemas['SetupRequest']),
  login: (username: string, password: string) =>
    postJson<AuthStatus>('/api/auth/login', { username, password } satisfies ApiSchemas['LoginRequest']),
  logout: () => postJson<void>('/api/auth/logout'),
  changePassword: (currentPassword: string, newPassword: string) =>
    postJson<void>('/api/auth/change-password', { currentPassword, newPassword } satisfies ApiSchemas['ChangePasswordRequest']),
  disableAuth: (password: string) =>
    postJson<void>('/api/auth/disable', { password } satisfies ApiSchemas['DisableAuthRequest']),
  enableAuth: () => postJson<void>('/api/auth/enable'),
  createMetricsToken: () => postJson<{ token: string }>('/api/auth/metrics-token'),
  revokeMetricsToken: () => request<void>('/api/auth/metrics-token', { method: 'DELETE' }),
  getLatest,
  getStatus: () => request<SpeedTestStatus>('/api/speedtests/status'),
  getSchedule: () => request<Schedule>('/api/schedule'),
  updateSchedule: (schedule: ApiSchemas['ScheduleUpdateRequest']) =>
    request<Schedule>('/api/schedule', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(schedule),
    }),
  getBaseline: () => request<Baseline>('/api/baseline'),
  getSettings: () => request<SettingsResponse>('/api/settings'),
  updateSettings: (values: SettingUpdates) =>
    request<SettingsResponse>('/api/settings', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ values }),
    }),
  getAlertRule: async () => {
    const response = await apiFetch('/api/alerts/rule')
    if (response.status === 404) return null
    if (!response.ok) throw await failure(response)
    return response.json() as Promise<AlertRule>
  },
  saveAlertRule: (rule: AlertRuleUpdate) =>
    request<AlertRule>('/api/alerts/rule', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(rule),
    }),
  getActiveAlert: async () => {
    const response = await apiFetch('/api/alerts/active')
    if (response.status === 404) return null
    if (!response.ok) throw await failure(response)
    return response.json() as Promise<ActiveAlert>
  },
  getDegradationEvents: (count = 20) => request<DegradationEvent[]>(`/api/alerts/events?count=${count}`),
  runSpeedTest: () => request<{ status: string }>('/api/speedtests/run', { method: 'POST' }),
  getNotifications: () => request<NotificationConfigurationList>('/api/notifications'),
  saveNotifications: (configurations: ApiSchemas['NotificationConfigurationUpdateRequest'][]) =>
    request<NotificationConfigurationList>('/api/notifications', {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ configurations }),
    }),
  testNotification: (target: NotificationTestTarget) =>
    request<void>('/api/notifications/test', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(target),
    }),
  getHistoryPage: (query: HistoryQuery = {}) => {
    const params = new URLSearchParams({
      page: String(query.page ?? 1),
      pageSize: String(query.pageSize ?? 50),
      sort: query.sort ?? 'desc',
    })
    if (query.from) params.set('from', query.from.toISOString())
    if (query.to) params.set('to', query.to.toISOString())
    if (query.success != null) params.set('success', String(query.success))
    return request<SpeedTestHistoryPage>(`/api/speedtests?${params}`)
  },
}

export async function getHistory(from: Date, to?: Date): Promise<SpeedTestResult[]> {
  const query: HistoryQuery = { from, to, sort: 'asc', page: 1, pageSize: 200 }
  const firstPage = await api.getHistoryPage(query)
  const results = [...firstPage.items]

  for (let page = 2; page <= firstPage.totalPages; page++) {
    const nextPage = await api.getHistoryPage({ ...query, page })
    results.push(...nextPage.items)
  }

  return results
}
