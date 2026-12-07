import { useEffect, useRef, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import { Button, Card, Field, Label, SectionHeader, Select, TextInput, Toggle } from '../ui/atoms';

export function SystemSection() {
  const { config, overview, update, toast, log, online, load } = useStudio();
  const fileRef = useRef<HTMLInputElement>(null);
  const [mediaSource, setMediaSource] = useState(config?.media.source ?? 'auto');
  const [mediaApp, setMediaApp] = useState('');
  const [startup, setStartup] = useState<boolean | null>(null);
  const [trace, setTrace] = useState<boolean | null>(null);
  const [tracePath, setTracePath] = useState('');

  useEffect(() => {
    void api
      .startup()
      .then((state) => setStartup(state.enabled))
      .catch(() => setStartup(null));
    void api
      .context()
      .then((state) => setTrace(state.trace))
      .catch(() => setTrace(null));
  }, []);

  const toggleTrace = async (enabled: boolean) => {
    try {
      const result = await api.setContextTrace(enabled);
      setTrace(result.enabled);
      setTracePath(result.path);
      toast(enabled ? t('system.contextTraceOn') : t('system.contextTraceOff'), 'ok');
    } catch {
      toast(t('system.contextTraceError'), 'danger');
    }
  };

  const setAutoSwitch = (patch: { enabled?: boolean; fallback?: string }) => {
    update((draft) => ({
      ...draft,
      autoSwitch: {
        enabled: draft.autoSwitch?.enabled ?? true,
        fallback: draft.autoSwitch?.fallback ?? 'keepMode',
        ...patch,
      },
    }));
  };

  if (!config) return null;

  const toggleStartup = async (enabled: boolean) => {
    setStartup(enabled);
    try {
      const result = await api.setStartup(enabled);
      setStartup(result.enabled);
      toast(enabled ? t('system.startupOn') : t('system.startupOff'), result.ok ? 'ok' : 'danger');
    } catch {
      setStartup(!enabled);
      toast(t('system.startupFailed'), 'danger');
    }
  };

  const exportConfig = async () => {
    try {
      await api.exportConfig();
    } catch {
      toast(t('system.exportError'), 'danger');
    }
  };

  const saveMedia = async (source: string) => {
    setMediaSource(source);
    update((draft) => ({ ...draft, media: { source } }));
    try {
      await api.mediaSource(source);
      toast(t('system.mediaUpdated'), 'ok');
    } catch {
      toast(t('system.disconnected'), 'danger');
    }
  };

  const openFolder = async (target: 'data' | 'logs' | 'scripts' | 'icons') => {
    try {
      await api.openDataFolder(target);
    } catch {
      toast(t('system.disconnected'), 'danger');
    }
  };

  const importConfig = async (file: File) => {
    if (!window.confirm(`${t('system.importTitle')}\n\n${t('system.importBody')}`)) return;
    try {
      const text = await file.text();
      const parsed = JSON.parse(text) as typeof config;
      if (typeof parsed.version !== 'number' || !Array.isArray(parsed.modes)) {
        toast(t('system.importInvalid'), 'danger');
        return;
      }
      update(() => parsed);
      await api.saveConfig(parsed);
      toast(t('system.imported'), 'ok');
    } catch {
      toast(t('system.importError'), 'danger');
    }
  };

  return (
    <div>
      <SectionHeader
        title={t('system.title')}
        subtitle={t('system.subtitle')}
        actions={
          <Button onClick={() => void load()} tone={online ? 'secondary' : 'primary'}>
            {t('system.reconnect')}
          </Button>
        }
      />

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <Label>{t('system.ports')}</Label>
          <div className="mono mt-2 grid grid-cols-3 gap-2 text-[11px]">
            <div className="rounded-lg border border-[var(--vd-hairline)] p-2">
              <div className="text-[9px] text-[var(--vd-muted)]">{t('system.portHttp')}</div>
              {config.server.httpPort}
            </div>
            <div className="rounded-lg border border-[var(--vd-hairline)] p-2">
              <div className="text-[9px] text-[var(--vd-muted)]">{t('system.portHttps')}</div>
              {config.server.httpsPort}
            </div>
            <div className="rounded-lg border border-[var(--vd-hairline)] p-2">
              <div className="text-[9px] text-[var(--vd-muted)]">{t('system.portStudio')}</div>
              47802
            </div>
          </div>
          <div className="mono mt-2 text-[10px] text-[var(--vd-muted)]">{overview?.dataDir ?? t('system.dataPathMissing')}</div>
          <div className="mt-2 flex flex-wrap gap-1.5">
            <Button onClick={() => void openFolder('data')}>{t('system.openData')}</Button>
            <Button onClick={() => void openFolder('logs')}>{t('system.openLogs')}</Button>
            <Button onClick={() => void openFolder('scripts')}>{t('system.openScripts')}</Button>
            <Button onClick={() => void openFolder('icons')}>{t('system.openIcons')}</Button>
          </div>
          <div className="mt-3 border-t border-[var(--vd-hairline)] pt-3">
            <div className="flex items-center justify-between gap-3">
              <div className="min-w-0">
                <Label>{t('system.startup')}</Label>
                <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.startupBody')}</p>
              </div>
              <button
                type="button"
                onClick={() => void toggleStartup(!(startup ?? false))}
                disabled={startup === null}
                className="relative h-5 w-9 shrink-0 rounded-full border transition-colors disabled:opacity-40"
                style={{
                  background: startup ? 'var(--accent)' : 'var(--vd-surface-3)',
                  borderColor: startup ? 'var(--accent)' : 'var(--vd-hairline)',
                }}
                aria-label={t('system.startup')}
              >
                <span
                  className="absolute top-[2px] h-3.5 w-3.5 rounded-full transition-all"
                  style={{
                    left: startup ? 18 : 2,
                    background: startup ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
                  }}
                />
              </button>
            </div>
          </div>
        </Card>

        <Card>
          <Label>{t('system.media')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.mediaBody')}</p>
          <div className="mt-2 grid gap-2">
            <Select
              value={mediaSource === 'auto' || mediaSource === 'spotify' ? mediaSource : 'app'}
              onChange={(value) => void saveMedia(value === 'app' ? mediaApp || 'spotify.exe' : value)}
              options={[
                { value: 'auto', label: t('system.mediaAuto') },
                { value: 'spotify', label: t('system.mediaSpotify') },
                { value: 'app', label: t('system.mediaApp') },
              ]}
            />
            {mediaSource !== 'auto' && mediaSource !== 'spotify' ? (
              <Field label={t('system.mediaApp')}>
                <TextInput value={mediaApp || mediaSource} onChange={(value) => setMediaApp(value)} mono />
              </Field>
            ) : null}
          </div>
          <div className="mt-3 border-t border-[var(--vd-hairline)] pt-3">
            <Label>{t('system.backup')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.backupBody')}</p>
            <div className="mt-2 flex flex-wrap gap-1.5">
              <Button onClick={() => void exportConfig()}>{t('system.export')}</Button>
              <Button onClick={() => fileRef.current?.click()}>{t('system.import')}</Button>
              <input
                ref={fileRef}
                type="file"
                accept=".json,application/json"
                className="hidden"
                onChange={(event) => {
                  const file = event.target.files?.[0];
                  if (file) void importConfig(file);
                  event.target.value = '';
                }}
              />
            </div>
          </div>
        </Card>
      </div>

      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card>
          <Label>{t('system.autoSwitch')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.autoSwitchBody')}</p>
          <div className="mt-2">
            <Toggle
              checked={config.autoSwitch?.enabled ?? true}
              label={t('system.autoSwitchLabel')}
              onChange={(value) => setAutoSwitch({ enabled: value })}
            />
          </div>
          <div className="mt-3">
            <Field label={t('system.autoFallback')} hint={t('system.autoFallbackHint')}>
              <Select
                value={config.autoSwitch?.fallback ?? 'keepMode'}
                onChange={(value) => setAutoSwitch({ fallback: value })}
                options={[
                  { value: 'keepMode', label: t('system.fallbackKeep') },
                  { value: 'baseMode', label: t('system.fallbackBase') },
                ]}
              />
            </Field>
          </div>
          <div className="mt-3 border-t border-[var(--vd-hairline)] pt-3">
            <Toggle
              checked={trace === true}
              label={t('system.contextTrace')}
              onChange={(value) => void toggleTrace(value)}
            />
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.contextTraceBody')}</p>
            {tracePath ? <div className="mono mt-1 text-[10px] text-[var(--vd-muted)]">{tracePath}</div> : null}
          </div>
        </Card>

        <Card>
          <Label>{t('system.logs')}</Label>
          <div className="mt-2 max-h-[220px] space-y-1 overflow-y-auto">
            {log.map((entry) => (
              <div key={entry.id} className="flex gap-2 text-[10px]">
                <span className="mono text-[var(--vd-muted)]">
                  {new Date(entry.at).toLocaleTimeString('es-AR')}
                </span>
                <span
                  style={{
                    color:
                      entry.kind === 'error'
                        ? 'var(--vd-danger)'
                        : entry.kind === 'save'
                          ? 'var(--vd-ok)'
                          : 'var(--vd-text-2)',
                  }}
                >
                  {entry.text}
                </span>
              </div>
            ))}
            {log.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('system.logsEmpty')}</div>
            ) : null}
          </div>
        </Card>

        <Card>
          <Label>{t('system.about')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-text-2)]">{t('system.aboutBody')}</p>
          <div className="mono mt-2 text-[10px] text-[var(--vd-muted)]">
            {t('system.version')} {overview?.serverVersion ?? '2.0.0'} · {overview?.dataDir ? '' : ''}
          </div>
          <div className="mt-3 space-y-1 text-[10px] text-[var(--vd-muted)]">
            <div>{t('system.licenseGeist')}</div>
            <div>{t('system.licensePhosphor')}</div>
            <div>{t('system.licenseReact')}</div>
          </div>
          <div className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('system.studioPathBody')}</div>
        </Card>
      </div>
    </div>
  );
}
