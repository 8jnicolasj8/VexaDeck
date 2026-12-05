import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { Button, Card, Label, SectionHeader } from '../ui/atoms';
import { api } from '../lib/api';

export function HomeSection() {
  const { overview, devices, config, activeMode, telemetry, setSection, refreshDevices, online, refreshTelemetry } =
    useStudio();
  const mode = activeMode();
  const connected = devices.filter((device) => device.connected).length;

  return (
    <div>
      <SectionHeader
        title={t('home.title')}
        subtitle={t('home.subtitle')}
        actions={
          <>
            <Button onClick={() => void refreshDevices()}>{t('system.refresh')}</Button>
            <Button tone="primary" onClick={() => setSection('designer')}>
              {t('home.qaDesign')}
            </Button>
          </>
        }
      />

      <div className="grid grid-cols-3 gap-4">
        <Card accent>
          <Label>{t('home.serverCard')}</Label>
          <div className="mt-2 flex items-center gap-2">
            <span
              className={`h-2 w-2 rounded-full ${online ? 'live-dot' : ''}`}
              style={{ background: online ? 'var(--vd-ok)' : 'var(--vd-danger)' }}
            />
            <span className="text-sm">{online ? t('system.connected') : t('system.disconnected')}</span>
          </div>
          <div className="mono mt-2 text-[11px] text-[var(--vd-muted)]">
            {t('home.runningSince', { ip: overview?.ip ?? '—' })}
          </div>
          <div className="mono mt-1 text-[10px] text-[var(--vd-muted)]">
            LAN {config?.server.httpPort} · HTTPS {config?.server.httpsPort} · Studio 47802
          </div>
        </Card>

        <Card>
          <Label>{t('home.devicesCard')}</Label>
          <div className="mt-2 text-2xl">{connected}</div>
          <div className="text-[11px] text-[var(--vd-muted)]">
            {t('home.devicesConnected', { n: connected })}
          </div>
          <div className="mt-2 space-y-1">
            {devices.slice(0, 3).map((device) => (
              <div key={device.id} className="flex items-center gap-2 text-[11px] text-[var(--vd-text-2)]">
                <span
                  className="h-1.5 w-1.5 rounded-full"
                  style={{ background: device.connected ? 'var(--vd-ok)' : 'var(--vd-muted)' }}
                />
                <span className="truncate">{device.name}</span>
                <span className="mono ml-auto text-[9px] text-[var(--vd-muted)]">{device.transport ?? 'lan'}</span>
              </div>
            ))}
            {devices.length === 0 ? (
              <div className="text-[11px] text-[var(--vd-muted)]">{t('home.noDevices')}</div>
            ) : null}
          </div>
        </Card>

        <Card>
          <Label>{t('home.modeCard')}</Label>
          <div className="mt-2 flex items-center gap-2">
            <span className="h-2.5 w-2.5 rounded-full" style={{ background: mode?.accent }} />
            <span className="text-sm">{mode?.name ?? t('common.none')}</span>
          </div>
          <div className="mt-2 text-[11px] text-[var(--vd-muted)]">
            {t('home.widgetsCount', { n: mode?.home.widgets?.length ?? 0 })} ·{' '}
            {t('home.boardsCount', { n: config?.boards.length ?? 0 })}
          </div>
          <div className="mt-3 flex gap-2">
            <Button onClick={() => setSection('modes')}>{t('nav.modes')}</Button>
            <Button onClick={() => setSection('boards')}>{t('nav.boards')}</Button>
          </div>
        </Card>
      </div>

      <div className="mt-4 grid grid-cols-2 gap-4">
        <Card>
          <Label>{t('home.telemetry')}</Label>
          <div className="mt-3 grid grid-cols-2 gap-3">
            {['cpu.load', 'cpu.temp', 'gpu.load', 'gpu.temp', 'ram.used', 'ping.app'].map((key) => (
              <div key={key} className="flex items-baseline justify-between border-b border-[var(--vd-hairline)] pb-1">
                <span className="mono text-[10px] uppercase text-[var(--vd-muted)]">{key}</span>
                <span className="mono text-xs">{telemetry[key]?.toFixed?.(1) ?? '—'}</span>
              </div>
            ))}
          </div>
          <div className="mt-3 flex gap-2">
            <Button onClick={() => void refreshTelemetry()}>{t('system.refresh')}</Button>
            <Button onClick={() => void api.testAlert({ severity: 'warn', text: 'Alerta de prueba desde Studio' })}>
              {t('home.qaAlert')}
            </Button>
          </div>
        </Card>

        <Card>
          <Label>{t('home.quickActions')}</Label>
          <div className="mt-3 grid gap-2">
            <QuickAction
              title={t('home.qaDesign')}
              body={t('home.qaDesignBody')}
              onClick={() => setSection('designer')}
            />
            <QuickAction
              title={t('home.qaPair')}
              body={t('home.qaPairBody')}
              onClick={() => setSection('devices')}
            />
            <QuickAction
              title={t('home.qaPreview')}
              body={t('home.qaPreviewBody')}
              onClick={() => useStudio.getState().setPreview(true)}
            />
          </div>
        </Card>
      </div>
    </div>
  );
}

function QuickAction({ title, body, onClick }: { title: string; body: string; onClick: () => void }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className="rounded-xl border border-[var(--vd-hairline)] px-3 py-2 text-left transition-colors hover:border-[var(--vd-surface-3)]"
    >
      <div className="text-xs text-[var(--vd-text)]">{title}</div>
      <div className="text-[10px] text-[var(--vd-muted)]">{body}</div>
    </button>
  );
}
