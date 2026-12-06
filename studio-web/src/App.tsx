import { useEffect, useState } from 'react';
import { t } from './lib/i18n';
import { useStudio } from './lib/store';
import type { SectionId } from './lib/types';
import { Button, IconGlyph } from './ui/atoms';
import { HomeSection } from './sections/HomeSection';
import { DevicesSection } from './sections/DevicesSection';
import { ModesSection } from './sections/ModesSection';
import { DesignerSection } from './sections/DesignerSection';
import { BoardsSection } from './sections/BoardsSection';
import { AppsSection } from './sections/AppsSection';
import { TelemetrySection } from './sections/TelemetrySection';
import { SystemSection } from './sections/SystemSection';
import { PhonePreview } from './components/PhonePreview';

const nav: { id: SectionId; icon: string }[] = [
  { id: 'home', icon: 'grid' },
  { id: 'devices', icon: 'monitor' },
  { id: 'modes', icon: 'sliders' },
  { id: 'designer', icon: 'grid' },
  { id: 'boards', icon: 'keyboard' },
  { id: 'apps', icon: 'game' },
  { id: 'telemetry', icon: 'gauge' },
  { id: 'system', icon: 'settings' },
];

const navKey: Record<SectionId, string> = {
  home: 'nav.home',
  devices: 'nav.devices',
  modes: 'nav.modes',
  designer: 'nav.designer',
  boards: 'nav.boards',
  apps: 'nav.apps',
  telemetry: 'nav.telemetry',
  system: 'nav.system',
};

export function App() {
  const {
    ready,
    online,
    error,
    config,
    section,
    modeId,
    setSection,
    setMode,
    load,
    undo,
    redo,
    save,
    preview,
    setPreview,
    dirty,
    saving,
    toasts,
    dismissToast,
    overview,
  } = useStudio();
  const [collapsed, setCollapsed] = useState(false);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    const timer = setInterval(() => {
      void useStudio.getState().refreshTelemetry();
    }, 1500);
    return () => clearInterval(timer);
  }, []);

  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      const mod = event.ctrlKey || event.metaKey;
      if (!mod) return;
      const key = event.key.toLowerCase();
      if (key === 's') {
        event.preventDefault();
        void save();
      } else if (key === 'z' && !event.shiftKey) {
        event.preventDefault();
        undo();
      } else if ((key === 'z' && event.shiftKey) || key === 'y') {
        event.preventDefault();
        redo();
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [save, undo, redo]);

  const modes = config?.modes ?? [];
  const activeMode = modes.find((mode) => mode.id === modeId) ?? modes[0] ?? null;
  const accent = activeMode?.accent ?? 'var(--vd-accent)';

  return (
    <div
      className="flex h-full w-full"
      style={{ ['--accent' as string]: accent }}
    >
      <aside
        className="flex shrink-0 flex-col border-r border-[var(--vd-hairline)] bg-[var(--vd-surface-1)]"
        style={{ width: collapsed ? 64 : 220, transition: 'width 160ms ease' }}
      >
        <div className="flex items-center gap-2 px-4 py-4">
          <img
            src="/studio/brand/logo.png"
            alt="VexaDeck"
            width={28}
            height={28}
            className="h-7 w-7 shrink-0 object-contain"
          />
          {!collapsed ? (
            <div className="min-w-0">
              <div className="truncate text-sm font-semibold">{t('app.studio')}</div>
              <div className="mono text-[9px] text-[var(--vd-muted)]">v{overview?.serverVersion ?? '2.0.0'}</div>
            </div>
          ) : null}
        </div>

        <nav className="flex flex-1 flex-col gap-1 px-2">
          {nav.map((item) => {
            const active = section === item.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => setSection(item.id)}
                className="flex items-center gap-2.5 rounded-xl px-2.5 py-2 text-left text-xs transition-colors"
                style={{
                  background: active ? 'color-mix(in srgb, var(--accent) 14%, transparent)' : 'transparent',
                  color: active ? 'var(--accent)' : 'var(--vd-text-2)',
                }}
                title={t(navKey[item.id])}
              >
                <IconGlyph name={item.icon} size={16} />
                {!collapsed ? <span className="truncate">{t(navKey[item.id])}</span> : null}
              </button>
            );
          })}
        </nav>

        <div className="border-t border-[var(--vd-hairline)] p-3">
          <div className="flex items-center gap-2">
            <span
              className={`h-2 w-2 rounded-full ${online ? 'live-dot' : ''}`}
              style={{ background: online ? 'var(--vd-ok)' : 'var(--vd-danger)' }}
            />
            {!collapsed ? (
              <div className="min-w-0">
                <div className="truncate text-[10px] text-[var(--vd-text-2)]">
                  {online ? t('system.connected') : t('system.disconnected')}
                </div>
                <div className="mono truncate text-[9px] text-[var(--vd-muted)]">
                  {config?.host?.pcName ?? 'PC'}
                </div>
              </div>
            ) : null}
          </div>
          <button
            type="button"
            onClick={() => setCollapsed((value) => !value)}
            className="mt-2 text-[10px] text-[var(--vd-muted)] hover:text-[var(--vd-text-2)]"
          >
            {collapsed ? '»' : t('nav.collapse')}
          </button>
        </div>
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex h-14 shrink-0 items-center gap-4 border-b border-[var(--vd-hairline)] px-5">
          <div className="min-w-0 text-xs text-[var(--vd-muted)]">
            <span className="text-[var(--vd-text-2)]">{t(navKey[section])}</span>
            {activeMode ? (
              <>
                <span className="px-1.5">/</span>
                <span>{activeMode.name}</span>
              </>
            ) : null}
          </div>

          <div className="flex items-center gap-1 rounded-full border border-[var(--vd-hairline)] bg-[var(--vd-surface-2)] p-0.5">
            {modes.map((mode) => {
              const active = mode.id === activeMode?.id;
              return (
                <button
                  key={mode.id}
                  type="button"
                  onClick={() => setMode(mode.id)}
                  className="rounded-full px-3 py-1 text-[11px] font-medium"
                  style={{
                    background: active ? mode.accent : 'transparent',
                    color: active ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
                  }}
                >
                  {mode.name}
                </button>
              );
            })}
            <button
              type="button"
              onClick={() => setSection('modes')}
              className="px-2 text-[var(--vd-text-2)]"
              title={t('modes.new')}
            >
              +
            </button>
          </div>

          <div className="ml-auto flex items-center gap-3">
            <span className="mono text-[10px] text-[var(--vd-muted)]">
              {saving ? t('common.loading') : dirty ? '••' : '✓'}
            </span>
            <Button onClick={() => void save()} tone="primary" disabled={!dirty || saving}>
              <IconGlyph name="save" size={14} />
              {t('common.saveChanges')}
            </Button>
            <button
              type="button"
              onClick={() => setPreview(!preview)}
              className="flex items-center gap-2 text-[10px] text-[var(--vd-text-2)]"
            >
              {t('designer.previewClean')}
              <span
                className="relative h-5 w-9 rounded-full border"
                style={{
                  background: preview ? 'var(--accent)' : 'var(--vd-surface-3)',
                  borderColor: preview ? 'var(--accent)' : 'var(--vd-hairline)',
                }}
              >
                <span
                  className="absolute top-[2px] h-3.5 w-3.5 rounded-full transition-all"
                  style={{
                    left: preview ? 18 : 2,
                    background: preview ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
                  }}
                />
              </span>
            </button>
          </div>
        </header>

        {!ready ? (
          <div className="grid flex-1 place-items-center text-xs text-[var(--vd-muted)]">
            {t('common.loading')}
          </div>
        ) : !config ? (
          <div className="grid flex-1 place-items-center">
            <div className="card max-w-md p-6 text-center">
              <div className="text-sm text-[var(--vd-text)]">{t('system.disconnected')}</div>
              <p className="mt-2 text-xs text-[var(--vd-muted)]">{error}</p>
              <div className="mt-4 flex justify-center">
                <Button onClick={() => void load()} tone="primary">
                  {t('system.reconnect')}
                </Button>
              </div>
            </div>
          </div>
        ) : (
          <div className="flex min-h-0 flex-1">
            <main className="min-w-0 flex-1 overflow-y-auto p-5">
              {section === 'home' ? <HomeSection /> : null}
              {section === 'devices' ? <DevicesSection /> : null}
              {section === 'modes' ? <ModesSection /> : null}
              {section === 'designer' ? <DesignerSection /> : null}
              {section === 'boards' ? <BoardsSection /> : null}
              {section === 'apps' ? <AppsSection /> : null}
              {section === 'telemetry' ? <TelemetrySection /> : null}
              {section === 'system' ? <SystemSection /> : null}
            </main>

            {preview ? (
              <aside className="w-[560px] shrink-0 overflow-y-auto border-l border-[var(--vd-hairline)] bg-[var(--vd-bg)] p-5">
                <PhonePreview />
              </aside>
            ) : null}
          </div>
        )}
      </div>

      <div className="pointer-events-none fixed bottom-4 right-4 z-50 flex w-80 flex-col gap-2">
        {toasts.map((toast) => (
          <button
            key={toast.id}
            type="button"
            onClick={() => dismissToast(toast.id)}
            className="pointer-events-auto rounded-xl border border-[var(--vd-hairline)] bg-[var(--vd-surface-3)] px-3 py-2 text-left text-[11px] text-[var(--vd-text)]"
          >
            {toast.title}
          </button>
        ))}
      </div>
    </div>
  );
}
