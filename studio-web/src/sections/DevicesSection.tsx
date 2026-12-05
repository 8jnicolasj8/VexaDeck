import { useEffect, useState } from 'react';
import { formatDate, t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import type { PairingInfo, UsbState } from '../lib/types';
import { Button, Card, Field, Label, SectionHeader, TextInput } from '../ui/atoms';

export function DevicesSection() {
  const { devices, refreshDevices, config, update, toast } = useStudio();
  const [pairing, setPairing] = useState<PairingInfo | null>(null);
  const [usb, setUsb] = useState<UsbState | null>(null);
  const [name, setName] = useState(config?.host.pcName ?? '');
  const [color, setColor] = useState(config?.host.pcColor ?? '#FF7A3D');

  useEffect(() => {
    void refreshDevices();
    void api.usb().then(setUsb).catch(() => setUsb(null));
  }, [refreshDevices]);

  useEffect(() => {
    setName(config?.host.pcName ?? '');
    setColor(config?.host.pcColor ?? '#FF7A3D');
  }, [config?.host.pcName, config?.host.pcColor]);

  const generate = async () => {
    try {
      setPairing(await api.pairing());
    } catch {
      toast(t('system.disconnected'), 'danger');
    }
  };

  const revoke = async (id: string) => {
    try {
      await api.revokeDevice(id);
      await refreshDevices();
      toast(t('devices.revoked'), 'ok');
    } catch {
      toast(t('system.disconnected'), 'danger');
    }
  };

  const saveIdentity = async () => {
    try {
      await api.saveHost({ pcName: name, pcColor: color });
      update((draft) => ({ ...draft, host: { ...draft.host, pcName: name, pcColor: color } }));
      toast(t('devices.identitySaved'), 'ok');
    } catch {
      toast(t('system.disconnected'), 'danger');
    }
  };

  return (
    <div>
      <SectionHeader
        title={t('devices.title')}
        subtitle={t('devices.subtitle')}
        actions={<Button onClick={() => void refreshDevices()}>{t('system.refresh')}</Button>}
      />

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <div className="flex items-center justify-between">
            <Label>{t('devices.pairing')}</Label>
            <Button onClick={() => void generate()}>{t('devices.newQr')}</Button>
          </div>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('devices.pairingBody')}</p>

          <div className="mt-3 grid place-items-center rounded-2xl border border-[var(--vd-hairline)] bg-[var(--vd-surface-2)] p-4">
            {pairing ? (
              <img src={pairing.qrDataUrl} alt={t('devices.qrAlt')} className="h-44 w-44 rounded-lg" />
            ) : (
              <div className="grid h-44 w-44 place-items-center text-center text-[11px] text-[var(--vd-muted)]">
                {t('devices.pairingBody')}
              </div>
            )}
          </div>

          {pairing ? (
            <>
              <div className="mono mt-2 truncate text-[10px] text-[var(--vd-text-2)]">{pairing.link}</div>
              <div className="mt-1 text-[10px] text-[var(--vd-muted)]">
                {t('devices.expires', { time: formatDate(pairing.expiresAt) })}
              </div>
              <p className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('devices.pairingHelp')}</p>
            </>
          ) : null}
        </Card>

        <div className="space-y-4">
          <Card>
            <Label>{t('devices.paired')}</Label>
            <div className="mt-2 space-y-1">
              {devices.map((device) => (
                <div
                  key={device.id}
                  className="flex items-center gap-2 rounded-xl border border-[var(--vd-hairline)] px-3 py-2"
                >
                  <span
                    className="h-2 w-2 rounded-full"
                    style={{ background: device.connected ? 'var(--vd-ok)' : 'var(--vd-muted)' }}
                  />
                  <div className="min-w-0 flex-1">
                    <div className="truncate text-xs text-[var(--vd-text)]">{device.name}</div>
                    <div className="text-[10px] text-[var(--vd-muted)]">
                      {device.connected ? t('devices.connectedNow') : formatDate(device.lastSeen)}
                      {device.transport ? ` · ${device.transport}` : ''} · v{device.protocol}
                    </div>
                  </div>
                  <Button tone="danger" onClick={() => void revoke(device.id)}>
                    {t('devices.revoke')}
                  </Button>
                </div>
              ))}
              {devices.length === 0 ? (
                <div className="text-[11px] text-[var(--vd-muted)]">{t('devices.noPaired')}</div>
              ) : null}
            </div>
          </Card>

          <Card>
            <Label>{t('devices.identity')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('devices.identityBody')}</p>
            <div className="mt-3 grid grid-cols-[1fr_100px] gap-3">
              <Field label={t('devices.pcName')}>
                <TextInput value={name} onChange={setName} />
              </Field>
              <Field label={t('devices.pcColor')}>
                <input
                  type="color"
                  value={color}
                  onChange={(event) => setColor(event.target.value)}
                  className="h-[30px] w-full p-0"
                />
              </Field>
            </div>
            <div className="mt-2 flex items-center gap-2">
              <Button tone="primary" onClick={() => void saveIdentity()}>
                {t('devices.saveIdentity')}
              </Button>
              <span className="mono text-[10px] text-[var(--vd-muted)]">{config?.host.serverId.slice(0, 8)}…</span>
            </div>
          </Card>

          <Card>
            <Label>{t('devices.usb')}</Label>
            <div className="mt-1 text-[11px] text-[var(--vd-text-2)]">
              {usb?.enabled ? t('devices.usbEnabled') : t('devices.usbDisabled')} ·{' '}
              {usb?.found ? t('devices.usbFound') : t('devices.usbNotFound')}
            </div>
            <p className="mt-1 text-[10px] text-[var(--vd-muted)]">{t('devices.usbBody')}</p>
            {usb?.devices?.length ? (
              <div className="mt-2 space-y-1">
                {usb.devices.map((device) => (
                  <div key={device.serial} className="mono flex gap-2 text-[10px] text-[var(--vd-text-2)]">
                    <span>{device.serial}</span>
                    <span className="text-[var(--vd-muted)]">{device.state}</span>
                  </div>
                ))}
              </div>
            ) : (
              <div className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('devices.usbNoDevices')}</div>
            )}
          </Card>
        </div>
      </div>
    </div>
  );
}
