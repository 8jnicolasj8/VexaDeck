import { create } from 'zustand';
import { api } from './api';
import { t } from './i18n';
import type {
  ActionSchemas,
  AlertConfig,
  AppConfig,
  AppInfo,
  DeviceConfig,
  ModeConfig,
  Overview,
  SectionId,
  Selection,
  ToastMessage,
} from './types';

const HISTORY_LIMIT = 50;

interface StudioState {
  ready: boolean;
  online: boolean;
  error: string | null;
  config: AppConfig | null;
  overview: Overview | null;
  devices: DeviceConfig[];
  apps: AppInfo[];
  actionSchemas: ActionSchemas | null;
  telemetry: Record<string, number>;
  section: SectionId;
  modeId: string | null;
  boardId: string | null;
  pageId: string | null;
  selection: Selection;
  preview: boolean;
  saving: boolean;
  dirty: boolean;
  toasts: ToastMessage[];
  log: { id: string; at: number; kind: 'save' | 'error' | 'info' | 'action'; text: string }[];
  undoStack: AppConfig[];
  redoStack: AppConfig[];

  load: () => Promise<void>;
  setSection: (section: SectionId) => void;
  setMode: (modeId: string) => void;
  setBoard: (boardId: string) => void;
  setPage: (pageId: string) => void;
  select: (selection: Selection) => void;
  setPreview: (value: boolean) => void;
  update: (fn: (draft: AppConfig) => AppConfig, options?: { history?: boolean }) => void;
  undo: () => void;
  redo: () => void;
  save: () => Promise<void>;
  refreshTelemetry: () => Promise<void>;
  refreshDevices: () => Promise<void>;
  toast: (message: string, tone?: ToastMessage['tone']) => void;
  dismissToast: (id: string) => void;
  activeMode: () => ModeConfig | null;
}

let saveTimer: ReturnType<typeof setTimeout> | null = null;

function clone(config: AppConfig): AppConfig {
  return JSON.parse(JSON.stringify(config)) as AppConfig;
}

function logEntry(kind: 'save' | 'error' | 'info' | 'action', text: string) {
  return { id: crypto.randomUUID(), at: Date.now(), kind, text };
}

export const useStudio = create<StudioState>((set, get) => ({
  ready: false,
  online: false,
  error: null,
  config: null,
  overview: null,
  devices: [],
  apps: [],
  actionSchemas: null,
  telemetry: {},
  section: 'home',
  modeId: null,
  boardId: null,
  pageId: null,
  selection: { kind: 'none' },
  preview: false,
  saving: false,
  dirty: false,
  toasts: [],
  log: [],
  undoStack: [],
  redoStack: [],

  load: async () => {
    try {
      const [overview, config, devices, schemas] = await Promise.all([
        api.overview(),
        api.config(),
        api.devices().catch(() => []),
        api.actionSchemas().catch(() => null),
      ]);
      const modeId = get().modeId ?? config.modes[0]?.id ?? null;
      const boardId = get().boardId ?? config.boards[0]?.id ?? null;
      const pageId =
        get().pageId ??
        config.boards.find((board) => board.id === boardId)?.pages[0]?.id ??
        null;
      set({
        ready: true,
        online: true,
        error: null,
        overview,
        config,
        devices,
        actionSchemas: schemas,
        modeId,
        boardId,
        pageId,
      });
      void get().refreshTelemetry();
    } catch (error) {
      set({
        ready: true,
        online: false,
        error: error instanceof Error ? error.message : String(error),
      });
    }
  },

  setSection: (section) => set({ section, selection: { kind: 'none' } }),
  setMode: (modeId) => {
    const config = get().config;
    const mode = config?.modes.find((item) => item.id === modeId);
    const defaultBoard = mode?.deck.defaultBoardId ?? config?.defaultBoardId ?? null;
    set({ modeId, boardId: defaultBoard ?? get().boardId, selection: { kind: 'none' } });
  },
  setBoard: (boardId) => {
    const board = get().config?.boards.find((item) => item.id === boardId);
    set({ boardId, pageId: board?.pages[0]?.id ?? null, selection: { kind: 'none' } });
  },
  setPage: (pageId) => set({ pageId, selection: { kind: 'none' } }),
  select: (selection) => set({ selection }),
  setPreview: (value) => set({ preview: value }),

  update: (fn, options) => {
    const current = get().config;
    if (!current) return;
    const before = current;
    const next = fn(clone(current));
    next.revision = before.revision;
    const history = options?.history ?? false;
    set({
      config: next,
      dirty: true,
      undoStack: history ? [...get().undoStack, before].slice(-HISTORY_LIMIT) : get().undoStack,
      redoStack: history ? [] : get().redoStack,
    });
    if (saveTimer) clearTimeout(saveTimer);
    saveTimer = setTimeout(() => {
      void get().save();
    }, 300);
  },

  undo: () => {
    const stack = get().undoStack;
    const previous = stack[stack.length - 1];
    if (!previous || !get().config) return;
    set({
      config: previous,
      undoStack: stack.slice(0, -1),
      redoStack: [get().config as AppConfig, ...get().redoStack].slice(0, HISTORY_LIMIT),
      dirty: true,
    });
    void get().save();
  },

  redo: () => {
    const stack = get().redoStack;
    const next = stack[0];
    if (!next || !get().config) return;
    set({
      config: next,
      redoStack: stack.slice(1),
      undoStack: [...get().undoStack, get().config as AppConfig].slice(-HISTORY_LIMIT),
      dirty: true,
    });
    void get().save();
  },

  save: async () => {
    const config = get().config;
    if (!config || get().saving) return;
    set({ saving: true });
    try {
      const result = await api.saveConfig(config);
      set((state) => ({
        saving: false,
        dirty: false,
        online: true,
        config:
          state.config && result.configRevision
            ? { ...state.config, revision: result.configRevision }
            : state.config,
        log: [logEntry('save', t('common.saveChanges')), ...state.log].slice(0, 40),
      }));
      if (result.warnings?.length) {
        get().toast(result.warnings.join(' · '), 'warn');
      }
    } catch (error) {
      set((state) => ({
        saving: false,
        online: false,
        log: [logEntry('error', String(error)), ...state.log].slice(0, 40),
      }));
      get().toast(t('system.importError'), 'danger');
    }
  },

  refreshTelemetry: async () => {
    try {
      const values = await api.telemetry();
      set({ telemetry: values, online: true });
    } catch {
      set({ online: false });
    }
  },

  refreshDevices: async () => {
    try {
      const [devices, overview] = await Promise.all([api.devices(), api.overview()]);
      set({ devices, overview });
    } catch {
      set({ online: false });
    }
  },

  toast: (message, tone = 'info') =>
    set((state) => ({
      toasts: [...state.toasts, { id: crypto.randomUUID(), tone, title: message }].slice(-4),
    })),

  dismissToast: (id) => set((state) => ({ toasts: state.toasts.filter((item) => item.id !== id) })),

  activeMode: () => {
    const { config, modeId } = get();
    if (!config) return null;
    return config.modes.find((mode) => mode.id === modeId) ?? config.modes[0] ?? null;
  },
}));

/** Alert rules live inside the AppConfig document. */
export function withAlerts(config: AppConfig, alerts: AlertConfig[]): AppConfig {
  return { ...config, alerts };
}
