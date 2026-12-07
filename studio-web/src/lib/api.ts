import type {
  ActionSchemas,
  AppConfig,
  AppInfo,
  AudioDevice,
  ContextLive,
  ContextReport,
  DeviceConfig,
  HealthInfo,
  HostInfo,
  Overview,
  PairingInfo,
  ProcessInfo,
  ScriptInfo,
  UsbState,
} from './types';

/** Studio always talks to the Core on loopback; both share the origin. */
const base = '';

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`${base}${path}`, {
    headers: { 'Content-Type': 'application/json', ...(init?.headers ?? {}) },
    ...init,
  });
  if (!response.ok) {
    const text = await response.text().catch(() => '');
    throw new Error(text || `HTTP ${response.status}`);
  }
  if (response.status === 204) return undefined as T;
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const api = {
  health: () => request<HealthInfo>('/api/health'),
  overview: () => request<Overview>('/api/admin/overview'),
  config: () => request<AppConfig>('/api/admin/config'),
  saveConfig: (config: AppConfig) =>
    request<{ ok: boolean; warnings?: string[]; configRevision?: number }>('/api/admin/config', {
      method: 'POST',
      body: JSON.stringify(config),
    }),
  telemetry: () => request<Record<string, number>>('/api/admin/telemetry'),
  context: () => request<ContextReport>('/api/admin/context'),
  contextLive: () => request<ContextLive>('/api/admin/context/live'),
  simulateContext: (process: string) =>
    request<{ ok: boolean; process: string; epoch: string }>('/api/admin/context/simulate', {
      method: 'POST',
      body: JSON.stringify({ process }),
    }),
  setContextTrace: (enabled: boolean) =>
    request<{ ok: boolean; enabled: boolean; path: string }>('/api/admin/context/trace', {
      method: 'POST',
      body: JSON.stringify({ enabled }),
    }),
  devices: () => request<DeviceConfig[]>('/api/admin/devices'),
  apps: (source: 'all' | 'running' | 'installed' = 'all') =>
    request<AppInfo[]>(`/api/admin/apps?source=${source}`),
  processes: () => request<ProcessInfo[]>('/api/admin/processes'),
  actionSchemas: () => request<ActionSchemas>('/api/admin/action-schemas'),
  pickFile: (kind: 'launch' | 'script' = 'launch') =>
    request<{ success: boolean; path?: string; name?: string; fullPath?: string; cancelled?: boolean; error?: string }>(
      '/api/admin/pick-file',
      { method: 'POST', body: JSON.stringify({ kind }) },
    ),
  scripts: () => request<ScriptInfo[]>('/api/admin/scripts'),
  host: () => request<HostInfo>('/api/admin/host'),
  saveHost: (patch: Partial<HostInfo['host']>) =>
    request<{ ok: boolean }>('/api/admin/host', { method: 'POST', body: JSON.stringify(patch) }),
  regenerateHost: () => request<{ serverId: string }>('/api/admin/host/regenerate', { method: 'POST' }),
  pairing: () => request<PairingInfo>('/api/admin/pairing/android'),
  revokeDevice: (id: string) =>
    request<void>(`/api/admin/devices/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  previewMode: (modeId: string) =>
    request<{ ok: boolean }>('/api/admin/mode/preview', {
      method: 'POST',
      body: JSON.stringify({ modeId }),
    }),
  testAlert: (payload: { severity?: string; text?: string; metric?: string; value?: number }) =>
    request<{ ok: boolean }>('/api/admin/alert/test', { method: 'POST', body: JSON.stringify(payload) }),
  mediaSource: (source: string) =>
    request<{ ok: boolean }>('/api/admin/media/source', {
      method: 'POST',
      body: JSON.stringify({ source }),
    }),
  audioDevices: (flow: 'output' | 'input' = 'output') =>
    request<AudioDevice[]>(`/api/admin/audio-devices?flow=${flow}`),
  usb: () => request<UsbState>('/api/admin/usb'),
  openDataFolder: (target: 'data' | 'logs' | 'scripts' | 'icons') =>
    request<{ ok: boolean }>('/api/admin/system/open-folder', {
      method: 'POST',
      body: JSON.stringify({ target }),
    }),
  showWindow: () => request<{ ok: boolean }>('/api/admin/show-window', { method: 'POST' }),
  exportUrl: () => '/api/admin/config/export',
  /** Downloads the configuration as vexadeck-config.json. */
  exportConfig: async () => {
    const response = await fetch('/api/admin/config/export');
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    const blob = await response.blob();
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'vexadeck-config.json';
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 2000);
  },
  startup: () => request<{ enabled: boolean; path: string }>('/api/admin/startup'),
  setStartup: (enabled: boolean) =>
    request<{ ok: boolean; enabled: boolean }>('/api/admin/startup', {
      method: 'POST',
      body: JSON.stringify({ enabled }),
    }),
};
