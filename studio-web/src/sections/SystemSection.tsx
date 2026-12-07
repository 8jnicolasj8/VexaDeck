import { useEffect, useRef, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import { Button, Card, Field, Label, SectionHeader, Select, TextInput, Toggle } from '../ui/atoms';
import type { ContextLive } from '../lib/types';

const stageColor: Record<string, string> = {
  E1: 'var(--vd-ok)',
  E2: 'var(--accent)',
  E3: '#8b5cf6',
  E4: 'var(--vd-ok)',
};

function ContextLiveCard({
  live,
  process,
  processes,
  onProcess,
  onSimulate,
}: {
  live: ContextLive | null;
  process: string;
  processes: string[];
  onProcess: (value: string) => void;
  onSimulate: () => void;
}) {
  const stale = (live?.devices ?? []).filter((device) => !device.contextCap);
  const options = (processes.length > 0 ? processes : ['code.exe', 'chrome.exe', 'spotify.exe']).map((value) => ({
    value,
    label: value,
  }));

  return (
    <Card>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <Label>{t('system.liveContext')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('system.liveContextBody')}</p>
        </div>
        <div className="flex items-end gap-2">
          <div className="w-[180px]">
            <Select value={process} onChange={onProcess} options={options} />
          </div>
          <Button onClick={onSimulate}>{t('system.liveSimulate')}</Button>
        </div>
      </div>

      {!live ? (
        <div className="mt-3 text-[10px] text-[var(--vd-muted)]">{t('system.disconnected')}</div>
      ) : (
        <>
          <div className="mono mt-3 flex flex-wrap gap-x-5 gap-y-1 text-[10px] text-[var(--vd-muted)]">
            <span>epoch {live.epoch}</span>
            <span>
              {t('system.liveHook')}: {live.watcher.hookInstalled ? t('system.liveYes') : t('system.liveNo')} ·{' '}
              {t('system.liveEvents')} {live.watcher.events}
            </span>
            <span>
              {t('system.livePoll')}: {live.watcher.pollFallback ? t('system.liveYes') : t('system.liveNo')}
            </span>
            <span>
              {t('system.liveTrace')}: {live.trace ? t('system.liveYes') : t('system.liveNo')}
            </span>
            {live.watcher.lastError ? <span style={{ color: 'var(--vd-danger)' }}>{live.watcher.lastError}</span> : null}
          </div>

          {stale.length > 0 ? (
            <div className="mt-2 rounded-lg border border-[var(--vd-danger)] px-3 py-2 text-[10px]" style={{ color: 'var(--vd-danger)' }}>
              {t('system.liveStaleDevice', { count: stale.length })}
            </div>
          ) : null}

          <div className="mt-3 grid gap-2 lg:grid-cols-2">
            {live.devices.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('system.liveNoDevices')}</div>
            ) : (
              live.devices.map((device) => (
                <div key={device.deviceId} className="rounded-lg border border-[var(--vd-hairline)] p-2 text-[10px]">
                  <div className="mono" style={{ color: 'var(--vd-text)' }}>
                    {device.deviceId} · conn {device.connection}
                  </div>
                  <div className="mono text-[var(--vd-muted)]">
                    {t('system.liveVersion')}: {device.clientVersion || t('system.liveUnknown')} · caps:{' '}
                    {device.caps.join(',') || '—'}
                  </div>
                  <div className="mono text-[var(--vd-muted)]">
                    {t('system.liveQueue')}: {device.queue} · {t('system.liveDropped')}: {device.droppedTelemetry}
                  </div>
                  <div className="mono text-[var(--vd-muted)]">
                    {t('system.liveAck')}:{' '}
                    {device.lastAck
                      ? `seq ${device.lastAck.seq} · ${device.lastAck.applied ? 'applied' : 'descartado'}${device.lastAck.reason ? ` · ${device.lastAck.reason}` : ''}`
                      : '—'}
                  </div>
                  <div className="mono" style={{ color: 'var(--vd-text-2)' }}>
                    {device.context
                      ? `${device.context.boardId} · ${device.context.modeId} · seq ${device.context.seq} (${device.context.reason})`
                      : '—'}
                  </div>
                </div>
              ))
            )}
          </div>

          <div className="mt-3 max-h-[220px] space-y-0.5 overflow-y-auto border-t border-[var(--vd-hairline)] pt-2">
            {live.events.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('system.liveNoEvents')}</div>
            ) : (
              live.events
                .slice()
                .reverse()
                .map((event, index) => (
                  <div key={`${event.at}-${event.corr}-${index}`} className="mono flex gap-2 text-[10px]">
                    <span className="text-[var(--vd-muted)]">{new Date(event.at).toLocaleTimeString('es-AR')}</span>
                    <span
                      className="w-[52px] shrink-0"
                      style={{ color: stageColor[event.stage.slice(0, 2)] ?? 'var(--vd-muted)' }}
                    >
                      {event.stage}
                    </span>
                    <span style={{ color: event.ok ? 'var(--vd-text-2)' : 'var(--vd-danger)' }}>
                      {event.corr ? `corr ${event.corr} ` : ''}
                      {event.text}
                    </span>
                  </div>
                ))
            )}
          </div>
        </>
      )}
    </Card>
  );
}

export function SystemSection() {
  const { config, overview, update, toast, log, online, load } = useStudio();
  const fileRef = useRef<HTMLInputElement>(null);
  const [mediaSource, setMediaSource] = useState(config?.media.source ?? 'auto');
  const [mediaApp, setMediaApp] = useState('');
  const [startup, setStartup] = useState<boolean | null>(null);
  const [trace, setTrace] = useState<boolean | null>(null);
  const [tracePath, setTracePath] = useState('');
  const [live, setLive] = useState<ContextLive | null>(null);
  const [simulate, setSimulate] = useState('code.exe');

  // The live panel polls the Core: one timeline for E1 → E4.
  useEffect(() => {
    let alive = true;
    const load = () => {
      void api
        .contextLive()
        .then((next) => {
          if (alive) setLive(next);
        })
        .catch(() => {
          if (alive) setLive(null);
        });
    };
    load();
    const timer = window.setInterval(load, 2000);
    return () => {
      alive = false;
      window.clearInterval(timer);
    };
  }, []);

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

      <div className="mt-4">
        <ContextLiveCard
          live={live}
          process={simulate}
          onProcess={setSimulate}
          processes={Array.from(new Set((config.appMap ?? []).flatMap((rule) => rule.processes)))}
          onSimulate={async () => {
            try {
              await api.simulateContext(simulate);
              toast(t('system.liveSimulated', { process: simulate }), 'ok');
            } catch {
              toast(t('system.disconnected'), 'danger');
            }
          }}
        />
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
