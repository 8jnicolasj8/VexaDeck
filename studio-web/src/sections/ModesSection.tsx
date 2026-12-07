import { useEffect, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import type { ModeConfig } from '../lib/types';
import { Button, Card, Field, Label, NumberInput, SectionHeader, Select, TextInput, Toggle } from '../ui/atoms';
import { api } from '../lib/api';

const accents = ['#FF7A3D', '#9B87FF', '#3DDBC4', '#5AA9FF', '#E3C39A'];

function newMode(name: string, accent: string): ModeConfig {
  return {
    id: `mode_${Math.random().toString(36).slice(2, 9)}`,
    name,
    icon: 'monitor',
    accent,
    home: {
      cols: 12,
      rows: 6,
      widgets: [
        {
          id: `w_${Math.random().toString(36).slice(2, 8)}`,
          type: 'nowplaying',
          pos: { col: 0, row: 0, w: 6, h: 6 },
          config: { source: 'auto', showArt: true, showProgress: true, showShuffleRepeat: true, ambient: false },
        },
        {
          id: `w_${Math.random().toString(36).slice(2, 8)}`,
          type: 'clock',
          pos: { col: 6, row: 0, w: 6, h: 3 },
          config: { format: '24', seconds: false },
        },
      ],
    },
    deck: { defaultBoardId: null },
    telemetryBar: ['cpu.load', 'cpu.temp', 'gpu.load', 'gpu.temp', 'ram.used', 'ping.app'],
    screen: { oled: false, dimAfterMin: 5 },
  };
}

export function ModesSection() {
  const { config, modeId, setMode, update, toast, select, setSection } = useStudio();
  const [creating, setCreating] = useState(false);
  const [name, setName] = useState('');

  if (!config) return null;
  const mode = config.modes.find((item) => item.id === modeId) ?? config.modes[0];
  const boards = config.boards;
  const [hex, setHex] = useState(mode?.accent ?? '');
  useEffect(() => setHex(mode?.accent ?? ''), [mode?.accent]);

  const applyHex = (value: string) => {
    setHex(value);
    const candidate = value.trim().startsWith('#') ? value.trim() : `#${value.trim()}`;
    if (/^#[0-9a-fA-F]{6}$/.test(candidate)) patchMode({ accent: candidate.toUpperCase() });
  };

  const patchMode = (patch: Partial<ModeConfig>) => {
    if (!mode) return;
    update((draft) => ({
      ...draft,
      modes: draft.modes.map((item) => (item.id === mode.id ? { ...item, ...patch } : item)),
    }));
  };

  const create = () => {
    const created = newMode(name.trim() || `Modo ${config.modes.length + 1}`, accents[config.modes.length % accents.length]);
    update((draft) => ({ ...draft, modes: [...draft.modes, created] }));
    setMode(created.id);
    setName('');
    setCreating(false);
    toast(t('modes.created'), 'ok');
  };

  const duplicate = () => {
    if (!mode) return;
    const copy: ModeConfig = JSON.parse(JSON.stringify(mode));
    copy.id = `mode_${Math.random().toString(36).slice(2, 9)}`;
    copy.name = `${mode.name} 2`;
    update((draft) => ({ ...draft, modes: [...draft.modes, copy] }));
    setMode(copy.id);
    toast(t('modes.duplicated'), 'ok');
  };

  const remove = () => {
    if (!mode || config.modes.length <= 1) {
      toast(t('modes.cantDeleteLast'), 'warn');
      return;
    }
    update((draft) => ({
      ...draft,
      modes: draft.modes.filter((item) => item.id !== mode.id),
      // A board cannot point at a mode that no longer exists.
      boards: draft.boards.map((board) => (board.modeId === mode.id ? { ...board, modeId: null } : board)),
      defaultModeId: draft.defaultModeId === mode.id ? draft.modes.find((item) => item.id !== mode.id)?.id ?? '' : draft.defaultModeId,
    }));
    setMode(config.modes.find((item) => item.id !== mode.id)?.id ?? '');
    toast(t('modes.deleted'), 'ok');
  };

  return (
    <div>
      <SectionHeader
        title={t('modes.title')}
        subtitle={t('modes.subtitle')}
        actions={
          <>
            <Button onClick={() => setCreating(true)}>{t('modes.new')}</Button>
            <Button
              tone="primary"
              onClick={async () => {
                if (!mode) return;
                try {
                  await api.previewMode(mode.id);
                  toast(t('modes.activateTitle', { name: mode.name }), 'ok');
                } catch {
                  toast(t('modes.activateNoDevices'), 'warn');
                }
              }}
            >
              {t('modes.activate')}
            </Button>
          </>
        }
      />

      {creating ? (
        <Card className="mb-4">
          <Label>{t('modes.createTitle')}</Label>
          <div className="mt-2 flex items-end gap-3">
            <div className="flex-1">
              <Field label={t('modes.name')}>
                <TextInput value={name} onChange={setName} placeholder="Gaming" />
              </Field>
            </div>
            <Button tone="primary" onClick={create}>
              {t('common.create')}
            </Button>
            <Button onClick={() => setCreating(false)}>{t('common.cancel')}</Button>
          </div>
        </Card>
      ) : null}

      <div className="grid gap-4 lg:grid-cols-2">
        <div className="space-y-2">
          {config.modes.map((item) => {
            const active = item.id === mode?.id;
            return (
              <button
                key={item.id}
                type="button"
                onClick={() => setMode(item.id)}
                className="flex w-full items-center gap-3 rounded-2xl border px-4 py-3 text-left transition-colors"
                style={{
                  borderColor: active ? item.accent : 'var(--vd-hairline)',
                  background: active ? 'color-mix(in srgb, ' + item.accent + ' 10%, var(--vd-surface-1))' : 'var(--vd-surface-1)',
                }}
              >
                <span className="h-3 w-3 rounded-full" style={{ background: item.accent }} />
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-2 text-sm">
                    {item.name}
                    {config.defaultModeId === item.id ? (
                      <span className="rounded-full border border-[var(--vd-hairline)] px-1.5 py-0.5 text-[9px] text-[var(--vd-muted)]">
                        {t('modes.default')}
                      </span>
                    ) : null}
                  </div>
                  <div className="text-[10px] text-[var(--vd-muted)]">
                    {t('modes.widgets', { n: item.home.widgets?.length ?? 0 })} ·{' '}
                    {t('modes.appBoards', { n: config.boards.filter((board) => board.modeId === item.id).length })}
                  </div>
                </div>
                <span className="text-[10px] text-[var(--vd-muted)]">{item.telemetryBar.length}/6</span>
              </button>
            );
          })}
          {config.modes.length === 0 ? <div className="text-xs text-[var(--vd-muted)]">{t('modes.empty')}</div> : null}
        </div>

        {mode ? (
          <Card>
            <div className="flex items-center justify-between">
              <Label>{t('modes.properties')}</Label>
              <div className="flex gap-2">
                <Button onClick={duplicate}>{t('modes.duplicate')}</Button>
                <Button tone="danger" onClick={remove}>
                  {t('common.delete')}
                </Button>
              </div>
            </div>

            <div className="mt-3 grid gap-3">
              <Field label={t('modes.name')}>
                <TextInput value={mode.name} onChange={(value) => patchMode({ name: value })} />
              </Field>

              <Field label={t('modes.accent')}>
                <div className="flex flex-wrap items-center gap-2">
                  {accents.map((color) => (
                    <button
                      key={color}
                      type="button"
                      onClick={() => patchMode({ accent: color })}
                      className="h-6 w-6 rounded-full border-2"
                      style={{
                        background: color,
                        borderColor: mode.accent === color ? 'var(--vd-text)' : 'transparent',
                      }}
                      aria-label={color}
                    />
                  ))}
                  {/* Selector libre: rueda de color + HEX exacto. */}
                  <input
                    type="color"
                    value={/^#[0-9a-fA-F]{6}$/.test(mode.accent) ? mode.accent : '#FF7A3D'}
                    onChange={(event) => patchMode({ accent: event.target.value.toUpperCase() })}
                    className="h-6 w-6 cursor-pointer rounded-full border border-[var(--vd-hairline)] bg-transparent p-0"
                    aria-label={t('modes.accentCustom')}
                    title={t('modes.accentCustom')}
                  />
                  <input
                    value={hex}
                    onChange={(event) => applyHex(event.target.value)}
                    placeholder="#FF7A3D"
                    spellCheck={false}
                    maxLength={7}
                    className="mono w-[84px] rounded-lg border border-[var(--vd-hairline)] bg-transparent px-2 py-1 text-[11px] uppercase text-[var(--vd-text)] outline-none focus:border-[var(--accent)]"
                    aria-label={t('modes.accentHex')}
                  />
                </div>
              </Field>

              <div className="grid grid-cols-2 gap-3">
                <Field label={t('modes.defaultBoard')}>
                  <Select
                    value={mode.deck.defaultBoardId ?? ''}
                    onChange={(value) =>
                      patchMode({ deck: { ...mode.deck, defaultBoardId: value || null } })
                    }
                    options={[
                      { value: '', label: config.defaultBoardId },
                      ...boards.map((board) => ({ value: board.id, label: board.name })),
                    ]}
                  />
                </Field>
                <Field label={t('modes.dim')}>
                  <NumberInput
                    value={mode.screen.dimAfterMin}
                    min={0}
                    max={30}
                    onChange={(value) =>
                      patchMode({ screen: { ...mode.screen, dimAfterMin: Math.max(0, value) } })
                    }
                  />
                </Field>
              </div>

              <Toggle
                label={t('modes.oled')}
                checked={mode.screen.oled}
                onChange={(value) => patchMode({ screen: { ...mode.screen, oled: value } })}
              />

              <div>
                <Label>{t('modes.telemetryBar')}</Label>
                <div className="mt-1 flex flex-wrap gap-1.5">
                  {['cpu.load', 'cpu.temp', 'gpu.load', 'gpu.temp', 'gpu.ram', 'ram.used', 'net.down', 'net.up', 'ping.app'].map(
                    (metric) => {
                      const index = mode.telemetryBar.indexOf(metric);
                      const selected = index >= 0;
                      return (
                        <button
                          key={metric}
                          type="button"
                          onClick={() => {
                            const next = selected
                              ? mode.telemetryBar.filter((item) => item !== metric)
                              : [...mode.telemetryBar, metric].slice(0, 6);
                            patchMode({ telemetryBar: next });
                          }}
                          className="mono rounded-full border px-2 py-0.5 text-[10px]"
                          style={{
                            borderColor: selected ? mode.accent : 'var(--vd-hairline)',
                            color: selected ? mode.accent : 'var(--vd-muted)',
                          }}
                        >
                          {metric}
                        </button>
                      );
                    },
                  )}
                </div>
                <div className="mt-1 text-[10px] text-[var(--vd-muted)]">
                  {t('modes.telemetryCount', { n: mode.telemetryBar.length })}
                </div>
              </div>

              <div className="flex flex-wrap gap-2 border-t border-[var(--vd-hairline)] pt-3">
                <Button
                  onClick={() => {
                    update((draft) => ({ ...draft, defaultModeId: mode.id }));
                    toast(t('modes.defaultSet', { name: mode.name }), 'ok');
                  }}
                >
                  {t('modes.makeDefault')}
                </Button>
                <Button
                  onClick={() => {
                    select({ kind: 'mode', id: mode.id });
                    setSection('designer');
                  }}
                >
                  {t('modes.openDesigner')}
                </Button>
              </div>
            </div>
          </Card>
        ) : null}
      </div>
    </div>
  );
}
