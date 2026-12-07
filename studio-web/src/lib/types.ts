// Shapes mirror the v3 JSON model exposed by the Core (see docs/STUDIO-API.md).

export interface IconConfig {
  kind: string;
  value: string;
  source?: string | null;
}

export interface ActionConfig {
  kind: string;
  params?: Record<string, unknown> | null;
}

export interface PositionConfig {
  row: number;
  col: number;
  rowSpan: number;
  colSpan: number;
}

export type ButtonType = 'action' | 'toggle' | 'slider' | 'folder';

export interface ButtonConfig {
  id: string;
  type: ButtonType | string;
  label: string;
  icon: IconConfig;
  pos: PositionConfig;
  action?: ActionConfig | null;
  stateBinding?: string | null;
  folderPageId?: string | null;
}

export interface PageConfig {
  id: string;
  name: string;
  buttons: ButtonConfig[];
}

export interface GridConfig {
  cols: number;
  rows: number;
}

export interface MatchConfig {
  processes: string[];
}

export interface BoardConfig {
  id: string;
  name: string;
  accent: string;
  grid: GridConfig;
  gridPortrait?: GridConfig | null;
  match?: MatchConfig | null;
  modeId?: string | null;
  pages: PageConfig[];
}

export interface WidgetPos {
  col: number;
  row: number;
  w: number;
  h: number;
}

export interface WidgetInstance {
  id: string;
  type: string;
  pos: WidgetPos;
  config?: Record<string, unknown> | null;
}

export interface HomeConfig {
  cols: number;
  rows: number;
  widgets?: WidgetInstance[] | null;
}

export interface AppBoardRule {
  processes: string[];
  boardId: string;
}

export interface DeckConfig {
  defaultBoardId?: string | null;
}

export interface AutoSwitchConfig {
  enabled: boolean;
  fallback: 'keepMode' | 'baseMode' | string;
}

/** One device's context, as decided by the Core. */
export interface ContextInfo {
  seq: number;
  boardId: string;
  modeId: string;
  process?: string | null;
  reason?: string | null;
  pinned: boolean;
  epoch?: string;
}

/** E4: what the phone confirmed after drawing. */
export interface ContextAck {
  seq: number;
  epoch: string;
  applied: boolean;
  boardId: string;
  modeId: string;
  reason?: string | null;
}

export interface ContextLiveEvent {
  at: string;
  corr: string;
  stage: string;
  text: string;
  ok: boolean;
}

export interface ContextWatcherReport {
  hookInstalled: boolean;
  events: number;
  lastEventAt: string | null;
  pollFallback: boolean;
  lastError: string | null;
}

export interface ContextLiveDevice {
  deviceId: string;
  connection: string;
  clientVersion: string;
  caps: string[];
  contextCap: boolean;
  queue: number;
  droppedTelemetry: number;
  sent: number;
  lastAck: ContextAck | null;
  context: ContextInfo | null;
}

/** GET /api/admin/context/live: E1 → E4 as it happens. */
export interface ContextLive {
  process: string | null;
  trace: boolean;
  tracePath: string;
  epoch: string;
  serverVersion: string;
  watcher: ContextWatcherReport;
  devices: ContextLiveDevice[];
  events: ContextLiveEvent[];
}

export interface ContextReport {
  process: string | null;
  trace: boolean;
  devices: { deviceId: string; context: ContextInfo | null }[];
}

export interface ScreenConfig {
  oled: boolean;
  dimAfterMin: number;
}

export interface ModeConfig {
  id: string;
  name: string;
  icon: string;
  accent: string;
  home: HomeConfig;
  deck: DeckConfig;
  telemetryBar: string[];
  screen: ScreenConfig;
}

export interface AlertConfig {
  id: string;
  metric: string;
  op: string;
  value: number;
  forSeconds: number;
  cooldownSec: number;
  severity: 'info' | 'warn' | 'critical' | string;
  vibrate: boolean;
  banner: boolean;
}

export interface ScriptConfig {
  id: string;
  name: string;
  file: string;
}

export interface HostConfig {
  serverId: string;
  pcName?: string | null;
  pcColor: string;
  pcIcon: string;
  usbEnabled: boolean;
  adbPath?: string | null;
  approvedUsbSerials: string[];
  wolEnabled: boolean;
  wolPort: number;
}

export interface DeviceConfig {
  id: string;
  name: string;
  createdAt?: string;
  lastSeen?: string | null;
  protocol: number;
  transport?: string | null;
  platform?: string | null;
  activeModeId?: string | null;
  connected: boolean;
}

export interface AppConfig {
  version: number;
  server: { httpPort: number; httpsPort: number; telemetryIntervalMs: number };
  host: HostConfig;
  revision: number;
  devices: DeviceConfig[];
  defaultBoardId: string;
  boards: BoardConfig[];
  defaultModeId: string;
  modes: ModeConfig[];
  media: { source: string };
  telemetry?: unknown;
  alerts: AlertConfig[];
  scripts: ScriptConfig[];
  disabledBoards: string[];
  /** Global app → board map: one process belongs to one board. */
  appMap?: AppBoardRule[] | null;
  autoSwitch?: AutoSwitchConfig;
}

export interface Overview {
  config: AppConfig;
  ip: string;
  ports: number[];
  connectedDevices: number;
  dataDir: string;
  running: boolean;
  serverVersion: string;
}

export interface HealthInfo {
  status: string;
  version: string;
}

export interface PairingInfo {
  link: string;
  qrDataUrl: string;
  expiresAt: string;
  serverId: string;
  pcName: string;
}

export interface NetworkAdapter {
  name: string;
  description: string;
  mac: string;
  addresses: string[];
  isVirtual: boolean;
}

export interface HostInfo {
  host: HostConfig;
  adapters: NetworkAdapter[];
  ident: {
    app: string;
    serverId: string;
    pcName: string;
    pcColor: string;
    pcIcon: string;
    version: string;
    addresses: string[];
    httpPort: number;
    httpsPort: number;
    mac?: string | null;
    wolPort: number;
    wake: boolean;
  };
  serverId: string;
  version: string;
}

export interface UsbDevice {
  serial: string;
  state: string;
  model: string;
  approved: boolean;
  hasReverse: boolean;
}

export interface UsbState {
  found: boolean;
  path?: string | null;
  version?: string | null;
  enabled: boolean;
  running: boolean;
  devices: UsbDevice[];
  apkPath?: string | null;
  lastError?: string | null;
}

export interface AppInfo {
  name: string;
  launch: string;
  source: string;
  aumid?: string | null;
}

export interface ProcessInfo {
  id: number;
  name: string;
  title: string;
  path: string;
  icon?: string | null;
}

export interface AudioDevice {
  id: string;
  name: string;
  flow: string;
  isDefault: boolean;
}

export type ParamType =
  | 'hotkey'
  | 'text'
  | 'textarea'
  | 'select'
  | 'checkbox'
  | 'number'
  | 'process-picker'
  | 'app-picker'
  | 'script-picker'
  | 'page-picker'
  | 'profile-picker'
  | 'audio-device-picker'
  | 'audio-device-multi'
  | string;

export interface ActionOption {
  value: string;
  labelKey: string;
}

export interface ActionParam {
  name: string;
  type: ParamType;
  labelKey: string;
  required?: boolean;
  default?: unknown;
  placeholderKey?: string;
  helpKey?: string;
  warnKey?: string;
  pattern?: string;
  maxLength?: number;
  maxKeys?: number;
  min?: number;
  max?: number;
  step?: number;
  counter?: boolean;
  allowCreate?: boolean;
  allowAuto?: boolean;
  options?: ActionOption[];
  showIf?: { param: string; equals: string };
}

export interface ActionPreset {
  group: string;
  labelKey: string;
  keys: string[];
}

export interface ActionKind {
  kind: string;
  category: string;
  labelKey: string;
  icon: string;
  params?: ActionParam[];
  presets?: ActionPreset[];
  helpKey?: string;
  slider?: { min: number; max: number; step: number; stateBinding?: string };
  stateBinding?: { param?: string; map?: Record<string, string> };
}

export interface ActionCategory {
  id: string;
  labelKey: string;
}

export interface ActionSchemas {
  version: number;
  categories: ActionCategory[];
  kinds: ActionKind[];
}

export interface ScriptInfo {
  id: string;
  name: string;
  file: string;
}

export interface ToastMessage {
  id: string;
  tone: 'ok' | 'warn' | 'danger' | 'info';
  title: string;
  message?: string;
}

export interface ActivityItem {
  id: string;
  at: number;
  kind: 'save' | 'error' | 'action' | 'info';
  text: string;
}

export type SectionId =
  | 'home'
  | 'devices'
  | 'modes'
  | 'designer'
  | 'boards'
  | 'apps'
  | 'telemetry'
  | 'system';

export type Selection =
  | { kind: 'none' }
  | { kind: 'widget'; id: string }
  | { kind: 'mode'; id: string }
  | { kind: 'board'; boardId: string }
  | { kind: 'button'; boardId: string; pageId: string; buttonId: string }
  | { kind: 'alert'; id: string }
  | { kind: 'metric'; id: string };

export interface Threshold {
  warn: number;
  danger: number;
}
