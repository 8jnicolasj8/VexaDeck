import { useMemo, useRef, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import type { WidgetInstance } from '../lib/types';
import { Button, Field, IconGlyph, Label, NumberInput, SearchInput, Select, TextInput, Toggle } from '../ui/atoms';

const catalog = [
  { type: 'nowplaying', w: 6, h: 6 },
  { type: 'mixer', w: 3, h: 3 },
  { type: 'telemetry', w: 4, h: 3 },
  { type: 'clock', w: 3, h: 2 },
  { type: 'activeapp', w: 3, h: 2 },
  { type: 'quickkeys', w: 4, h: 3 },
  { type: 'audiooutput', w: 3, h: 3 },
  { type: 'clipboard', w: 3, h: 3 },
  { type: 'timer', w: 2, h: 3 },
];

const metricOptions = ['cpu.load', 'cpu.temp', 'gpu.load', 'gpu.temp', 'gpu.ram', 'ram.used', 'disk.usage', 'net.down', 'net.up', 'ping.app'];

function overlaps(a: WidgetInstance['pos'], b: WidgetInstance['pos']): boolean {
  return a.col < b.col + b.w && a.col + a.w > b.col && a.row < b.row + b.h && a.row + a.h > b.row;
}

function findSpot(widgets: WidgetInstance[], w: number, h: number, cols = 12, rows = 6) {
  for (let row = 0; row + h <= rows; row += 1) {
    for (let col = 0; col + w <= cols; col += 1) {
      const candidate = { col, row, w, h };
      if (widgets.every((widget) => !overlaps(candidate, widget.pos))) return candidate;
    }
  }
  return null;
}

export function DesignerSection() {
  const { config, modeId, update, selection, select, undo, redo, undoStack, toast } = useStudio();
  const [query, setQuery] = useState('');
  const [ratio, setRatio] = useState('20');
  const dragRef = useRef<{ id: string; startCol: number; startRow: number; pointerX: number; pointerY: number } | null>(null);
  const [dragPos, setDragPos] = useState<{ id: string; col: number; row: number } | null>(null);

  const mode = config?.modes.find((item) => item.id === modeId) ?? config?.modes[0] ?? null;
  const widgets = useMemo(() => mode?.home.widgets ?? [], [mode]);
  const selected = selection.kind === 'widget' ? widgets.find((widget) => widget.id === selection.id) ?? null : null;

  if (!config || !mode) return null;

  const cols = mode.home.cols || 12;
  const rows = mode.home.rows || 6;

  const rowsFiltered = catalog.filter((item) =>
    t(`widget.${item.type}`).toLowerCase().includes(query.toLowerCase()),
  );

  const patchWidget = (id: string, patch: Partial<WidgetInstance>, history = true) => {
    update(
      (draft) => ({
        ...draft,
        modes: draft.modes.map((item) =>
          item.id === mode.id
            ? {
                ...item,
                home: {
                  ...item.home,
                  widgets: (item.home.widgets ?? []).map((widget) =>
                    widget.id === id ? { ...widget, ...patch } : widget,
                  ),
                },
              }
            : item,
        ),
      }),
      { history },
    );
  };

  const patchWidgetConfig = (id: string, key: string, value: unknown) => {
    update((draft) => ({
      ...draft,
      modes: draft.modes.map((item) =>
        item.id === mode.id
          ? {
              ...item,
              home: {
                ...item.home,
                widgets: (item.home.widgets ?? []).map((widget) =>
                  widget.id === id ? { ...widget, config: { ...(widget.config ?? {}), [key]: value } } : widget,
                ),
              },
            }
          : item,
      ),
    }));
  };

  const addWidget = (type: string, w: number, h: number) => {
    if (widgets.length >= 24) {
      toast(t('designer.maxWidgets'), 'warn');
      return;
    }
    const spot = findSpot(widgets, Math.min(w, cols), Math.min(h, rows), cols, rows);
    if (!spot) {
      toast(t('designer.noSpace'), 'warn');
      return;
    }
    const widget: WidgetInstance = {
      id: `w_${Math.random().toString(36).slice(2, 8)}`,
      type,
      pos: spot,
      config: defaultConfig(type),
    };
    update(
      (draft) => ({
        ...draft,
        modes: draft.modes.map((item) =>
          item.id === mode.id ? { ...item, home: { ...item.home, widgets: [...(item.home.widgets ?? []), widget] } } : item,
        ),
      }),
      { history: true },
    );
    select({ kind: 'widget', id: widget.id });
    toast(t('designer.added'), 'ok');
  };

  const removeWidget = (id: string) => {
    update(
      (draft) => ({
        ...draft,
        modes: draft.modes.map((item) =>
          item.id === mode.id
            ? { ...item, home: { ...item.home, widgets: (item.home.widgets ?? []).filter((widget) => widget.id !== id) } }
            : item,
        ),
      }),
      { history: true },
    );
    select({ kind: 'none' });
    toast(t('designer.removed'), 'ok');
  };

  const duplicateWidget = (widget: WidgetInstance) => {
    const spot = findSpot(widgets, widget.pos.w, widget.pos.h, cols, rows);
    if (!spot) {
      toast(t('designer.noSpace'), 'warn');
      return;
    }
    const copy: WidgetInstance = {
      ...JSON.parse(JSON.stringify(widget)),
      id: `w_${Math.random().toString(36).slice(2, 8)}`,
      pos: spot,
    };
    update(
      (draft) => ({
        ...draft,
        modes: draft.modes.map((item) =>
          item.id === mode.id ? { ...item, home: { ...item.home, widgets: [...(item.home.widgets ?? []), copy] } } : item,
        ),
      }),
      { history: true },
    );
    select({ kind: 'widget', id: copy.id });
  };

  const onPointerDown = (event: React.PointerEvent<HTMLDivElement>, widget: WidgetInstance) => {
    select({ kind: 'widget', id: widget.id });
    const target = event.currentTarget;
    target.setPointerCapture(event.pointerId);
    dragRef.current = {
      id: widget.id,
      startCol: widget.pos.col,
      startRow: widget.pos.row,
      pointerX: event.clientX,
      pointerY: event.clientY,
    };
  };

  const onPointerMove = (event: React.PointerEvent<HTMLDivElement>, widget: WidgetInstance) => {
    const drag = dragRef.current;
    if (!drag || drag.id !== widget.id) return;
    const canvas = event.currentTarget.parentElement?.getBoundingClientRect();
    if (!canvas) return;
    const cellW = canvas.width / cols;
    const cellH = canvas.height / rows;
    const dCol = Math.round((event.clientX - drag.pointerX) / cellW);
    const dRow = Math.round((event.clientY - drag.pointerY) / cellH);
    setDragPos({
      id: widget.id,
      col: Math.min(Math.max(drag.startCol + dCol, 0), cols - widget.pos.w),
      row: Math.min(Math.max(drag.startRow + dRow, 0), rows - widget.pos.h),
    });
  };

  const commitDrag = (widget: WidgetInstance) => {
    const pos = dragPos;
    dragRef.current = null;
    setDragPos(null);
    if (!pos || pos.id !== widget.id) return;
    if (pos.col === widget.pos.col && pos.row === widget.pos.row) return;
    const candidate = { ...widget.pos, col: pos.col, row: pos.row };
    if (widgets.some((item) => item.id !== widget.id && overlaps(candidate, item.pos))) {
      toast(t('designer.collision'), 'warn');
      return;
    }
    patchWidget(widget.id, { pos: candidate });
  };

  return (
    <div className="flex min-h-0 gap-4">
      <div className="w-[210px] shrink-0">
        <Label>{t('designer.widgets')}</Label>
        <div className="mt-2">
          <SearchInput value={query} onChange={setQuery} />
        </div>
        <div className="mt-2 space-y-1.5 overflow-y-auto" style={{ maxHeight: 'calc(100vh - 240px)' }}>
          {rowsFiltered.map((item) => (
            <button
              key={item.type}
              type="button"
              onClick={() => addWidget(item.type, item.w, item.h)}
              className="flex w-full items-center gap-2 rounded-xl border border-[var(--vd-hairline)] bg-[var(--vd-surface-1)] px-2.5 py-2 text-left hover:border-[var(--vd-surface-3)]"
            >
              <IconGlyph name={item.type === 'nowplaying' ? 'music' : item.type === 'clock' ? 'clock' : item.type === 'telemetry' ? 'gauge' : item.type === 'mixer' ? 'sliders' : 'grid'} size={15} />
              <div className="min-w-0">
                <div className="truncate text-[11px]">{t(`widget.${item.type}`)}</div>
                <div className="mono text-[9px] text-[var(--vd-muted)]">{item.w}×{item.h}</div>
              </div>
            </button>
          ))}
          {rowsFiltered.length === 0 ? (
            <div className="text-[10px] text-[var(--vd-muted)]">{t('designer.paletteEmpty')}</div>
          ) : null}
        </div>
      </div>

      <div className="min-w-0 flex-1">
        <div className="mb-2 flex items-center gap-2">
          <Button onClick={undo} disabled={undoStack.length === 0} title={t('designer.undoHint')}>
            ↶ {t('designer.undo')}
          </Button>
          <Button onClick={redo} title={t('designer.redoHint')}>
            ↷ {t('designer.redo')}
          </Button>
          <span className="text-[10px] text-[var(--vd-muted)]">
            {t('designer.widgetCount', { n: widgets.length })}
          </span>
          <div className="ml-auto flex items-center gap-1 rounded-full border border-[var(--vd-hairline)] p-0.5">
            {['16', '19.5', '20'].map((value) => (
              <button
                key={value}
                type="button"
                onClick={() => setRatio(value)}
                className="rounded-full px-2 py-0.5 text-[10px]"
                style={{
                  background: ratio === value ? 'var(--accent)' : 'transparent',
                  color: ratio === value ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
                }}
              >
                {value === '16' ? t('designer.ratio16') : value === '19.5' ? t('designer.ratio195') : t('designer.ratio20')}
              </button>
            ))}
          </div>
        </div>

        <div
          className="dot-grid relative mx-auto overflow-hidden rounded-[28px] border border-[var(--vd-hairline)] bg-[var(--vd-bg)]"
          style={{
            aspectRatio: ratio === '16' ? '16 / 9' : ratio === '19.5' ? '19.5 / 9' : '20 / 9',
            maxHeight: 'calc(100vh - 210px)',
          }}
        >
          <div
            className="absolute inset-0 grid p-2"
            style={{ gridTemplateColumns: `repeat(${cols}, 1fr)`, gridTemplateRows: `repeat(${rows}, 1fr)` }}
          >
            {widgets.map((widget) => {
              const pos = dragPos?.id === widget.id ? { ...widget.pos, col: dragPos.col, row: dragPos.row } : widget.pos;
              const isSelected = selection.kind === 'widget' && selection.id === widget.id;
              return (
                <div
                  key={widget.id}
                  onPointerDown={(event) => onPointerDown(event, widget)}
                  onPointerMove={(event) => onPointerMove(event, widget)}
                  onPointerUp={() => commitDrag(widget)}
                  className="no-drag cursor-grab touch-none rounded-[18px] border bg-[var(--vd-surface-1)] p-2 active:cursor-grabbing"
                  style={{
                    gridColumn: `${pos.col + 1} / span ${pos.w}`,
                    gridRow: `${pos.row + 1} / span ${pos.h}`,
                    borderColor: isSelected ? 'var(--accent)' : 'var(--vd-hairline)',
                    margin: 2,
                  }}
                >
                  <div className="flex h-full flex-col justify-between overflow-hidden">
                    <div className="flex items-center gap-1">
                      <IconGlyph name={widget.type === 'nowplaying' ? 'music' : widget.type === 'clock' ? 'clock' : 'grid'} size={12} />
                      <span className="truncate text-[10px] text-[var(--vd-text-2)]">{t(`widget.${widget.type}`)}</span>
                    </div>
                    <div className="mono text-[9px] text-[var(--vd-muted)]">
                      {pos.w}×{pos.h}
                    </div>
                  </div>
                  {isSelected ? (
                    <div
                      className="absolute bottom-0 right-0 h-3 w-3 cursor-nwse-resize rounded-sm"
                      style={{ background: 'var(--accent)' }}
                      onPointerDown={(event) => {
                        event.stopPropagation();
                        const start = { w: widget.pos.w, h: widget.pos.h, x: event.clientX, y: event.clientY };
                        const move = (moveEvent: PointerEvent) => {
                          const rect = (event.currentTarget as HTMLElement).closest('.dot-grid')?.getBoundingClientRect();
                          if (!rect) return;
                          const dW = Math.round((moveEvent.clientX - start.x) / (rect.width / cols));
                          const dH = Math.round((moveEvent.clientY - start.y) / (rect.height / rows));
                          const w = Math.min(Math.max(start.w + dW, 1), cols - widget.pos.col);
                          const h = Math.min(Math.max(start.h + dH, 1), rows - widget.pos.row);
                          patchWidget(widget.id, { pos: { ...widget.pos, w, h } }, false);
                        };
                        const up = () => {
                          window.removeEventListener('pointermove', move);
                          window.removeEventListener('pointerup', up);
                        };
                        window.addEventListener('pointermove', move);
                        window.addEventListener('pointerup', up);
                      }}
                    />
                  ) : null}
                </div>
              );
            })}
          </div>
          {widgets.length === 0 ? (
            <div className="pointer-events-none absolute inset-0 grid place-items-center text-[11px] text-[var(--vd-muted)]">
              {t('designer.canvasHint')}
            </div>
          ) : null}
        </div>
        <div className="mt-2 text-center text-[10px] text-[var(--vd-muted)]">
          {t('designer.tip')} · {t('designer.autoSave')}
        </div>
      </div>

      <div className="w-[280px] shrink-0 overflow-y-auto">
        {selected ? (
          <div className="card p-3">
            <div className="flex items-center justify-between">
              <Label>{t(`widget.${selected.type}`)}</Label>
              <div className="flex gap-1">
                <Button onClick={() => duplicateWidget(selected)}>{t('designer.duplicate')}</Button>
                <Button tone="danger" onClick={() => removeWidget(selected.id)}>
                  {t('designer.remove')}
                </Button>
              </div>
            </div>

            <div className="mt-3 grid grid-cols-2 gap-2">
              <Field label={t('boards.positionCol')}>
                <NumberInput
                  value={selected.pos.col}
                  min={0}
                  max={cols - selected.pos.w}
                  onChange={(value) =>
                    patchWidget(selected.id, { pos: { ...selected.pos, col: Math.max(0, Math.min(value, cols - selected.pos.w)) } })
                  }
                />
              </Field>
              <Field label={t('boards.positionRow')}>
                <NumberInput
                  value={selected.pos.row}
                  min={0}
                  max={rows - selected.pos.h}
                  onChange={(value) =>
                    patchWidget(selected.id, { pos: { ...selected.pos, row: Math.max(0, Math.min(value, rows - selected.pos.h)) } })
                  }
                />
              </Field>
              <Field label={t('boards.spanCols')}>
                <NumberInput
                  value={selected.pos.w}
                  min={1}
                  max={cols - selected.pos.col}
                  onChange={(value) =>
                    patchWidget(selected.id, { pos: { ...selected.pos, w: Math.max(1, Math.min(value, cols - selected.pos.col)) } })
                  }
                />
              </Field>
              <Field label={t('boards.spanRows')}>
                <NumberInput
                  value={selected.pos.h}
                  min={1}
                  max={rows - selected.pos.row}
                  onChange={(value) =>
                    patchWidget(selected.id, { pos: { ...selected.pos, h: Math.max(1, Math.min(value, rows - selected.pos.row)) } })
                  }
                />
              </Field>
            </div>

            <div className="mt-3 space-y-2 border-t border-[var(--vd-hairline)] pt-3">
              <Label>{t('designer.config')}</Label>
              <WidgetConfig
                widget={selected}
                onChange={(key, value) => patchWidgetConfig(selected.id, key, value)}
              />
            </div>
          </div>
        ) : (
          <div className="card p-3">
            <Label>{t('designer.noSelection')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('designer.noSelectionBody')}</p>
            <div className="mt-2 text-[10px] text-[var(--vd-muted)]">
              {t('designer.gridInfo')} · {t('designer.snap')}
            </div>
          </div>
        )}
      </div>
    </div>
  );
}

function defaultConfig(type: string): Record<string, unknown> {
  switch (type) {
    case 'nowplaying':
      return { source: 'auto', showArt: true, showProgress: true, showShuffleRepeat: true, ambient: false };
    case 'clock':
      return { format: '24', seconds: false };
    case 'telemetry':
      return { metrics: ['cpu.load', 'cpu.temp', 'gpu.load', 'gpu.temp'], style: 'segmented' };
    case 'mixer':
      return { channels: [] };
    case 'timer':
      return { minutes: 25, mode: 'countdown' };
    default:
      return {};
  }
}

function WidgetConfig({
  widget,
  onChange,
}: {
  widget: WidgetInstance;
  onChange: (key: string, value: unknown) => void;
}) {
  const config = (widget.config ?? {}) as Record<string, unknown>;
  switch (widget.type) {
    case 'nowplaying':
      return (
        <div className="space-y-2">
          <Field label={t('widget.source')}>
            <Select
              value={String(config.source ?? 'auto')}
              onChange={(value) => onChange('source', value)}
              options={[
                { value: 'auto', label: t('widget.sourceAuto') },
                { value: 'spotify', label: t('widget.sourceSpotify') },
              ]}
            />
          </Field>
          <Toggle label={t('widget.showArt')} checked={config.showArt !== false} onChange={(value) => onChange('showArt', value)} />
          <Toggle
            label={t('widget.showProgress')}
            checked={config.showProgress !== false}
            onChange={(value) => onChange('showProgress', value)}
          />
          <Toggle
            label={t('widget.showShuffleRepeat')}
            checked={config.showShuffleRepeat !== false}
            onChange={(value) => onChange('showShuffleRepeat', value)}
          />
        </div>
      );
    case 'clock':
      return (
        <div className="space-y-2">
          <Field label={t('widget.format')}>
            <Select
              value={String(config.format ?? '24')}
              onChange={(value) => onChange('format', value)}
              options={[
                { value: '24', label: t('widget.format24') },
                { value: '12', label: t('widget.format12') },
              ]}
            />
          </Field>
          <Toggle label={t('widget.showSeconds')} checked={config.seconds === true} onChange={(value) => onChange('seconds', value)} />
        </div>
      );
    case 'telemetry': {
      const metrics = (config.metrics as string[] | undefined) ?? [];
      return (
        <div className="space-y-2">
          <Label>{t('widget.metricsBody')}</Label>
          <div className="flex flex-wrap gap-1">
            {metricOptions.map((metric) => {
              const selected = metrics.includes(metric);
              return (
                <button
                  key={metric}
                  type="button"
                  onClick={() => {
                    const next = selected ? metrics.filter((item) => item !== metric) : [...metrics, metric].slice(0, 4);
                    onChange('metrics', next);
                  }}
                  className="mono rounded-full border px-1.5 py-0.5 text-[9px]"
                  style={{
                    borderColor: selected ? 'var(--accent)' : 'var(--vd-hairline)',
                    color: selected ? 'var(--accent)' : 'var(--vd-muted)',
                  }}
                >
                  {metric}
                </button>
              );
            })}
          </div>
          <Field label={t('widget.metricStyle')}>
            <Select
              value={String(config.style ?? 'segmented')}
              onChange={(value) => onChange('style', value)}
              options={[
                { value: 'segmented', label: t('widget.styleSegmented') },
                { value: 'smooth', label: t('widget.styleSmooth') },
                { value: 'numbers', label: t('widget.styleNumbers') },
              ]}
            />
          </Field>
        </div>
      );
    }
    case 'mixer': {
      const channels = (config.channels as string[] | undefined) ?? [];
      return (
        <div className="space-y-2">
          <Label>{t('widget.channels')}</Label>
          <div className="space-y-1">
            {channels.map((channel, index) => (
              <div key={`${channel}-${index}`} className="flex items-center gap-1">
                <TextInput
                  value={channel}
                  onChange={(value) => {
                    const next = [...channels];
                    next[index] = value;
                    onChange('channels', next);
                  }}
                  mono
                />
                <Button tone="danger" onClick={() => onChange('channels', channels.filter((_, i) => i !== index))}>
                  ×
                </Button>
              </div>
            ))}
            <Button onClick={() => onChange('channels', [...channels, 'spotify.exe'].slice(0, 4))}>
              {t('widget.addChannel')}
            </Button>
          </div>
        </div>
      );
    }
    case 'timer':
      return (
        <Field label={t('widget.minutes')}>
          <NumberInput
            value={Number(config.minutes ?? 25)}
            min={1}
            max={180}
            onChange={(value) => onChange('minutes', value)}
          />
        </Field>
      );
    default:
      return <p className="text-[10px] text-[var(--vd-muted)]">{t('widget.configEmpty')}</p>;
  }
}
