import { useEffect, useMemo, useRef, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import type { ActionKind, AppInfo, BoardConfig, ButtonConfig, PageConfig, ProcessInfo } from '../lib/types';
import { ICON_BANK } from '../data/iconBank';
import { Button, Field, IconGlyph, Label, NumberInput, Select, TextInput, Toggle } from '../ui/atoms';

// Toda la biblioteca de design/buttons (160 iconos), en el mismo orden que las planchas.
const iconChoices = ICON_BANK;

function emptyButton(col: number, row: number): ButtonConfig {
  return {
    id: `btn_${Math.random().toString(36).slice(2, 8)}`,
    type: 'action',
    label: t('common.none'),
    icon: { kind: 'lucide', value: 'bolt' },
    pos: { row, col, rowSpan: 1, colSpan: 1 },
    action: { kind: 'hotkey', params: { keys: [] } },
  };
}

export function BoardsSection() {
  const { config, update, toast, boardId, setBoard, pageId, setPage, selection, select, modeId, actionSchemas } = useStudio();
  const dragRef = useRef<{ id: string; col: number; row: number; x: number; y: number } | null>(null);
  const [ghost, setGhost] = useState<{ id: string; col: number; row: number } | null>(null);

  const board: BoardConfig | undefined = config?.boards.find((item) => item.id === boardId) ?? config?.boards[0];
  const page: PageConfig | undefined = board?.pages.find((item) => item.id === pageId) ?? board?.pages[0];
  const selectedButton =
    selection.kind === 'button' ? page?.buttons.find((button) => button.id === selection.buttonId) ?? null : null;
  const mode = config?.modes.find((item) => item.id === modeId);

  const actionOptions = useMemo(() => {
    const kinds: ActionKind[] = actionSchemas?.kinds ?? [];
    return kinds.map((kind) => ({ value: kind.kind, label: t(kind.labelKey) || kind.kind }));
  }, [actionSchemas]);

  if (!config || !board) {
    return <div className="text-xs text-[var(--vd-muted)]">{t('boards.noBoards')}</div>;
  }

  const patchBoard = (patch: Partial<BoardConfig>) => {
    update((draft) => ({
      ...draft,
      boards: draft.boards.map((item) => (item.id === board.id ? { ...item, ...patch } : item)),
    }));
  };

  const patchPage = (patch: Partial<PageConfig>) => {
    if (!page) return;
    patchBoard({
      pages: board.pages.map((item) => (item.id === page.id ? { ...item, ...patch } : item)),
    });
  };

  const patchButton = (id: string, patch: Partial<ButtonConfig>) => {
    if (!page) return;
    patchPage({
      buttons: page.buttons.map((button) => (button.id === id ? { ...button, ...patch } : button)),
    });
  };

  const addBoard = () => {
    const created: BoardConfig = {
      id: `board_${Math.random().toString(36).slice(2, 8)}`,
      name: `Botonera ${config.boards.length + 1}`,
      accent: mode?.accent ?? '#FF7A3D',
      grid: { cols: 8, rows: 3 },
      pages: [{ id: `page_${Math.random().toString(36).slice(2, 8)}`, name: t('boards.page'), buttons: [] }],
    };
    update((draft) => ({ ...draft, boards: [...draft.boards, created] }));
    setBoard(created.id);
    toast(t('boards.boardAdded'), 'ok');
  };

  const duplicateBoard = () => {
    const copy: BoardConfig = JSON.parse(JSON.stringify(board));
    copy.id = `board_${Math.random().toString(36).slice(2, 8)}`;
    copy.name = `${board.name} 2`;
    copy.pages = copy.pages.map((item) => ({
      ...item,
      id: `page_${Math.random().toString(36).slice(2, 8)}`,
      buttons: item.buttons.map((button) => ({ ...button, id: `btn_${Math.random().toString(36).slice(2, 8)}` })),
    }));
    update((draft) => ({ ...draft, boards: [...draft.boards, copy] }));
    setBoard(copy.id);
    toast(t('boards.boardDuplicated'), 'ok');
  };

  const removeBoard = () => {
    if (config.boards.length <= 1) {
      toast(t('boards.noBoards'), 'warn');
      return;
    }
    const fallback = config.boards.find((item) => item.id !== board.id);
    update((draft) => ({
      ...draft,
      boards: draft.boards.filter((item) => item.id !== board.id),
      defaultBoardId: draft.defaultBoardId === board.id ? fallback?.id ?? '' : draft.defaultBoardId,
      modes: draft.modes.map((item) => ({
        ...item,
        deck: {
          ...item.deck,
          defaultBoardId: item.deck.defaultBoardId === board.id ? fallback?.id ?? null : item.deck.defaultBoardId,
          appBoards: (item.deck.appBoards ?? []).filter((rule) => rule.boardId !== board.id),
        },
      })),
    }));
    if (fallback) setBoard(fallback.id);
    toast(t('boards.boardDeleted'), 'ok');
  };

  const addPage = () => {
    const created: PageConfig = {
      id: `page_${Math.random().toString(36).slice(2, 8)}`,
      name: `${t('boards.page')} ${board.pages.length + 1}`,
      buttons: [],
    };
    patchBoard({ pages: [...board.pages, created] });
    setPage(created.id);
    toast(t('boards.pageAdded'), 'ok');
  };

  const addButton = () => {
    if (!page) return;
    const cols = board.grid.cols;
    const rows = board.grid.rows;
    const free = (() => {
      for (let row = 0; row < rows; row += 1) {
        for (let col = 0; col < cols; col += 1) {
          const busy = page.buttons.some(
            (button) =>
              col >= button.pos.col &&
              col < button.pos.col + button.pos.colSpan &&
              row >= button.pos.row &&
              row < button.pos.row + button.pos.rowSpan,
          );
          if (!busy) return { col, row };
        }
      }
      return null;
    })();
    if (!free) {
      toast(t('boards.full'), 'warn');
      return;
    }
    const created = emptyButton(free.col, free.row);
    patchPage({ buttons: [...page.buttons, created] });
    select({ kind: 'button', boardId: board.id, pageId: page.id, buttonId: created.id });
    toast(t('boards.added'), 'ok');
  };

  const duplicateButton = (button: ButtonConfig) => {
    const copy: ButtonConfig = {
      ...JSON.parse(JSON.stringify(button)),
      id: `btn_${Math.random().toString(36).slice(2, 8)}`,
    };
    patchPage({ buttons: [...(page?.buttons ?? []), copy] });
    if (page) select({ kind: 'button', boardId: board.id, pageId: page.id, buttonId: copy.id });
  };

  const removeButton = (id: string) => {
    if (!page) return;
    patchPage({ buttons: page.buttons.filter((button) => button.id !== id) });
    select({ kind: 'none' });
    toast(t('boards.removed'), 'ok');
  };

  const commitMove = (button: ButtonConfig) => {
    const target = ghost;
    dragRef.current = null;
    setGhost(null);
    if (!target || !page) return;
    if (target.col === button.pos.col && target.row === button.pos.row) return;
    const occupied = page.buttons.find(
      (item) =>
        item.id !== button.id &&
        target.col >= item.pos.col &&
        target.col < item.pos.col + item.pos.colSpan &&
        target.row >= item.pos.row &&
        target.row < item.pos.row + item.pos.rowSpan,
    );
    if (occupied) {
      // Swap positions, like the phone does when reordering.
      patchButton(occupied.id, {
        pos: { ...occupied.pos, col: button.pos.col, row: button.pos.row },
      });
    }
    patchButton(button.id, {
      pos: { ...button.pos, col: Math.min(target.col, board.grid.cols - button.pos.colSpan), row: Math.min(target.row, board.grid.rows - button.pos.rowSpan) },
    });
  };

  const onKeyDown = (event: React.PointerEvent<HTMLDivElement>, button: ButtonConfig) => {
    select({ kind: 'button', boardId: board.id, pageId: page?.id ?? '', buttonId: button.id });
    (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
    dragRef.current = { id: button.id, col: button.pos.col, row: button.pos.row, x: event.clientX, y: event.clientY };
  };

  const onKeyMove = (event: React.PointerEvent<HTMLDivElement>, button: ButtonConfig, canvas: DOMRect | null) => {
    const drag = dragRef.current;
    if (!drag || drag.id !== button.id || !canvas) return;
    const cellW = canvas.width / board.grid.cols;
    const cellH = canvas.height / board.grid.rows;
    const col = Math.min(Math.max(drag.col + Math.round((event.clientX - drag.x) / cellW), 0), board.grid.cols - button.pos.colSpan);
    const row = Math.min(Math.max(drag.row + Math.round((event.clientY - drag.y) / cellH), 0), board.grid.rows - button.pos.rowSpan);
    setGhost({ id: button.id, col, row });
  };

  const keyKind = selectedButton?.action?.kind;
  const actionKind = actionSchemas?.kinds.find((kind) => kind.kind === keyKind);

  return (
    <div className="flex min-h-0 gap-4">
      <div className="w-[190px] shrink-0">
        <div className="flex items-center justify-between">
          <Label>{t('boards.list')}</Label>
          <Button onClick={addBoard}>+</Button>
        </div>
        <div className="mt-2 space-y-1">
          {config.boards.map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => setBoard(item.id)}
              className="flex w-full items-center gap-2 rounded-xl border px-2 py-1.5 text-left"
              style={{
                borderColor: item.id === board.id ? item.accent : 'var(--vd-hairline)',
                background: item.id === board.id ? 'color-mix(in srgb, ' + item.accent + ' 12%, transparent)' : 'transparent',
              }}
            >
              <span className="h-2 w-2 rounded-full" style={{ background: item.accent }} />
              <span className="truncate text-[11px]">{item.name}</span>
              {config.defaultBoardId === item.id ? (
                <span className="ml-auto text-[8px] text-[var(--vd-muted)]">{t('boards.default')}</span>
              ) : null}
            </button>
          ))}
        </div>
      </div>

      <div className="min-w-0 flex-1">
        <div className="mb-2 flex flex-wrap items-center gap-2">
          <TextInput value={board.name} onChange={(value) => patchBoard({ name: value })} />
          <div className="flex items-center gap-1">
            <span className="mono text-[10px] text-[var(--vd-muted)]">{t('boards.grid')}</span>
            <div className="w-14">
              <NumberInput value={board.grid.cols} min={1} max={12} onChange={(value) => patchBoard({ grid: { ...board.grid, cols: Math.min(Math.max(value, 1), 12) } })} />
            </div>
            <span className="text-[10px] text-[var(--vd-muted)]">×</span>
            <div className="w-14">
              <NumberInput value={board.grid.rows} min={1} max={6} onChange={(value) => patchBoard({ grid: { ...board.grid, rows: Math.min(Math.max(value, 1), 6) } })} />
            </div>
          </div>
          <div className="flex items-center gap-1">
            <span className="mono text-[10px] text-[var(--vd-muted)]">Modo</span>
            <div className="w-40">
              <Select
                value={board.modeId ?? ''}
                onChange={(value) => patchBoard({ modeId: value || null })}
                options={[
                  { value: '', label: 'Sin cambio de modo' },
                  ...config.modes.map((m) => ({ value: m.id, label: m.name })),
                ]}
              />
            </div>
          </div>
          <div className="ml-auto flex gap-1">
            <Button onClick={duplicateBoard}>{t('boards.duplicateBoard')}</Button>
            <Button tone="danger" onClick={removeBoard}>
              {t('boards.deleteBoard')}
            </Button>
          </div>
        </div>

        <div className="mb-2 flex items-center gap-1">
          {board.pages.map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => setPage(item.id)}
              className="rounded-full border px-2.5 py-0.5 text-[10px]"
              style={{
                borderColor: item.id === page?.id ? board.accent : 'var(--vd-hairline)',
                color: item.id === page?.id ? board.accent : 'var(--vd-text-2)',
              }}
            >
              {item.name}
            </button>
          ))}
          <Button onClick={addPage}>+ {t('boards.newPage')}</Button>
          {page ? (
            <Button tone="danger" onClick={() => {
              if (board.pages.length <= 1) return;
              const next = board.pages.filter((item) => item.id !== page.id);
              patchBoard({ pages: next });
              setPage(next[0].id);
              toast(t('boards.pageDeleted'), 'ok');
            }}>
              {t('boards.deletePage')}
            </Button>
          ) : null}
          <Button tone="primary" onClick={addButton}>
            {t('boards.addKey')}
          </Button>
        </div>

        <div
          className="dot-grid relative rounded-[28px] border border-[var(--vd-hairline)] bg-[var(--vd-bg)] p-3"
          style={{ aspectRatio: `${board.grid.cols} / ${board.grid.rows * 0.72}` }}
          onPointerMove={(event) => {
            const rect = event.currentTarget.getBoundingClientRect();
            const button = page?.buttons.find((item) => item.id === dragRef.current?.id);
            if (button) onKeyMove(event, button, rect);
          }}
        >
          <div
            className="grid h-full w-full gap-2"
            style={{ gridTemplateColumns: `repeat(${board.grid.cols}, 1fr)`, gridTemplateRows: `repeat(${board.grid.rows}, 1fr)` }}
          >
            {(page?.buttons ?? []).map((button) => {
              const pos = ghost?.id === button.id ? { ...button.pos, col: ghost.col, row: ghost.row } : button.pos;
              const selected = selection.kind === 'button' && selection.buttonId === button.id;
              return (
                <div
                  key={button.id}
                  onPointerDown={(event) => onKeyDown(event, button)}
                  onPointerUp={() => commitMove(button)}
                  className="keycap no-drag flex cursor-grab touch-none flex-col items-center justify-center gap-1 p-1 active:cursor-grabbing"
                  style={{
                    gridColumn: `${pos.col + 1} / span ${button.pos.colSpan}`,
                    gridRow: `${pos.row + 1} / span ${button.pos.rowSpan}`,
                    borderColor: selected ? board.accent : undefined,
                  }}
                >
                  <IconGlyph name={button.icon.value} kind={button.icon.kind} size={18} />
                  <span className="max-w-full truncate text-[9px] text-[var(--vd-text-2)]">{button.label}</span>
                  {button.pos.colSpan > 1 && button.pos.rowSpan > 1 ? (
                    <span className="mono text-[8px] text-[var(--vd-muted)]">
                      {button.type} · {button.pos.colSpan}×{button.pos.rowSpan}
                    </span>
                  ) : null}
                </div>
              );
            })}
          </div>
          {page && page.buttons.length === 0 ? (
            <div className="pointer-events-none absolute inset-0 grid place-items-center text-[11px] text-[var(--vd-muted)]">
              {t('boards.noKeys')}
            </div>
          ) : null}
        </div>
        <div className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('boards.gridHint')}</div>
      </div>

      <div className="w-[300px] shrink-0 overflow-y-auto">
        {selectedButton && page ? (
          <div className="card p-3">
            <div className="flex items-center justify-between">
              <Label>{t('boards.keySettings')}</Label>
              <div className="flex gap-1">
                <Button onClick={() => duplicateButton(selectedButton)}>{t('boards.duplicateKey')}</Button>
                <Button tone="danger" onClick={() => removeButton(selectedButton.id)}>
                  ×
                </Button>
              </div>
            </div>

            <div className="mt-3 space-y-2">
              <Field label={t('boards.keyLabel')}>
                <TextInput value={selectedButton.label} onChange={(value) => patchButton(selectedButton.id, { label: value })} />
              </Field>

              <Field label={t('boards.keyType')}>
                <Select
                  value={selectedButton.type}
                  onChange={(value) => patchButton(selectedButton.id, { type: value })}
                  options={[
                    { value: 'action', label: t('boards.typeAction') },
                    { value: 'toggle', label: t('boards.typeToggle') },
                    { value: 'slider', label: t('boards.typeSlider') },
                    { value: 'folder', label: t('boards.typeFolder') },
                  ]}
                />
              </Field>

              {selectedButton.type === 'folder' ? (
                <Field label={t('boards.folderPage')}>
                  <Select
                    value={selectedButton.folderPageId ?? ''}
                    onChange={(value) => patchButton(selectedButton.id, { folderPageId: value })}
                    options={[
                      { value: '', label: t('common.none') },
                      ...board.pages.map((item) => ({ value: item.id, label: item.name })),
                    ]}
                  />
                </Field>
              ) : (
                <>
                  <Field label={t('boards.action')}>
                    <Select
                      value={selectedButton.action?.kind ?? ''}
                      onChange={(value) => {
                        const schemaIcon = actionSchemas?.kinds.find((kind) => kind.kind === value)?.icon?.replace(/^lucide:/, '') ?? selectedButton.icon.value;
                        patchButton(selectedButton.id, {
                          action: { kind: value, params: {} },
                          icon: value === 'launch'
                            ? { kind: 'auto', value: 'auto' }
                            : { kind: 'lucide', value: schemaIcon },
                        });
                      }}
                      options={[{ value: '', label: t('boards.chooseAction') }, ...actionOptions]}
                    />
                  </Field>

                  {actionKind?.params?.map((param) => (
                    <ParamField
                      key={param.name}
                      param={param}
                      value={selectedButton.action?.params?.[param.name]}
                      onChange={(value) => {
                        const isLaunchPath = selectedButton.action?.kind === 'launch' && param.name === 'path';
                        patchButton(selectedButton.id, {
                          action: {
                            kind: selectedButton.action?.kind ?? '',
                            params: { ...(selectedButton.action?.params ?? {}), [param.name]: value },
                          },
                          ...(isLaunchPath ? { icon: { kind: 'auto', value: 'auto' } } : {}),
                        });
                      }}
                    />
                  ))}

                  {actionKind?.stateBinding ? (
                    <Field label={t('boards.stateBinding')}>
                      <TextInput
                        mono
                        value={selectedButton.stateBinding ?? ''}
                        onChange={(value) => patchButton(selectedButton.id, { stateBinding: value })}
                      />
                    </Field>
                  ) : (
                    <div className="text-[10px] text-[var(--vd-muted)]">{t('boards.noState')}</div>
                  )}
                </>
              )}

              <Field label={t('boards.icon')}>
                {selectedButton.action?.kind === 'launch' ? (
                  <div className="mb-1.5 flex items-center gap-2">
                    <Button
                      onClick={() => patchButton(selectedButton.id, { icon: { kind: 'auto', value: 'auto' } })}
                    >
                      Usar ícono de la app
                    </Button>
                    {selectedButton.icon.kind === 'exe' || selectedButton.icon.kind === 'auto' ? (
                      <span className="text-[10px] text-[var(--vd-muted)]">Ícono de la app activo</span>
                    ) : null}
                  </div>
                ) : null}
                <div className="flex max-h-44 flex-wrap gap-1 overflow-y-auto pr-1">
                  {iconChoices.map((icon) => (
                    <button
                      key={icon}
                      type="button"
                      title={icon}
                      onClick={() => patchButton(selectedButton.id, { icon: { kind: 'lucide', value: icon } })}
                      className="rounded-lg border p-1"
                      style={{
                        borderColor: selectedButton.icon.value === icon ? board.accent : 'var(--vd-hairline)',
                      }}
                    >
                      <IconGlyph name={icon} size={16} />
                    </button>
                  ))}
                </div>
              </Field>

              <div className="grid grid-cols-2 gap-2 border-t border-[var(--vd-hairline)] pt-2">
                <Field label={t('boards.positionCol')}>
                  <NumberInput
                    value={selectedButton.pos.col}
                    min={0}
                    max={board.grid.cols - 1}
                    onChange={(value) => patchButton(selectedButton.id, { pos: { ...selectedButton.pos, col: Math.max(0, Math.min(value, board.grid.cols - 1)) } })}
                  />
                </Field>
                <Field label={t('boards.positionRow')}>
                  <NumberInput
                    value={selectedButton.pos.row}
                    min={0}
                    max={board.grid.rows - 1}
                    onChange={(value) => patchButton(selectedButton.id, { pos: { ...selectedButton.pos, row: Math.max(0, Math.min(value, board.grid.rows - 1)) } })}
                  />
                </Field>
                <Field label={t('boards.spanCols')}>
                  <NumberInput
                    value={selectedButton.pos.colSpan}
                    min={1}
                    max={board.grid.cols}
                    onChange={(value) => patchButton(selectedButton.id, { pos: { ...selectedButton.pos, colSpan: Math.max(1, Math.min(value, board.grid.cols)) } })}
                  />
                </Field>
                <Field label={t('boards.spanRows')}>
                  <NumberInput
                    value={selectedButton.pos.rowSpan}
                    min={1}
                    max={board.grid.rows}
                    onChange={(value) => patchButton(selectedButton.id, { pos: { ...selectedButton.pos, rowSpan: Math.max(1, Math.min(value, board.grid.rows)) } })}
                  />
                </Field>
              </div>

              <Toggle
                label={t('boards.default')}
                checked={mode?.deck.defaultBoardId === board.id}
                onChange={(value) => {
                  update((draft) => ({
                    ...draft,
                    modes: draft.modes.map((item) =>
                      item.id === modeId ? { ...item, deck: { ...item.deck, defaultBoardId: value ? board.id : null } } : item,
                    ),
                  }));
                }}
              />
            </div>
          </div>
        ) : (
          <div className="card p-3">
            <Label>{t('boards.selectKey')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('boards.selectKeyBody')}</p>
            <p className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('boards.sliderHint')}</p>
          </div>
        )}
      </div>
    </div>
  );
}

/** Installed apps, running programs and a native .exe picker for `app-picker`. */
function AppPicker({ label, value, onChange }: { label: string; value: unknown; onChange: (value: unknown) => void }) {
  const { toast } = useStudio();
  const [apps, setApps] = useState<AppInfo[]>([]);
  const [busy, setBusy] = useState(false);
  const current = typeof value === 'string' ? value : '';

  useEffect(() => {
    void api.apps('all').then(setApps).catch(() => setApps([]));
  }, []);

  const options = useMemo(() => {
    const list = apps.map((app) => ({ value: app.launch, label: app.name }));
    if (current && !list.some((option) => option.value === current)) {
      list.unshift({ value: current, label: current });
    }
    return [{ value: '', label: t('common.none') }, ...list];
  }, [apps, current]);

  const browse = async () => {
    setBusy(true);
    try {
      const result = await api.pickFile('launch');
      if (result.success && result.path) onChange(result.path);
      else if (result.error) toast(result.error, 'warn');
    } catch {
      toast(t('toast.pickFileFailed'), 'warn');
    } finally {
      setBusy(false);
    }
  };

  return (
    <Field label={label} hint={current ? current : undefined}>
      <div className="flex gap-2">
        <Select
          value={current}
          onChange={onChange}
          options={options.length > 1 ? options : [{ value: '', label: t('actionEditor.noProcesses') }]}
        />
        <Button onClick={() => void browse()} disabled={busy} title={t('actionEditor.chooseFile')}>
          …
        </Button>
      </div>
    </Field>
  );
}

/** Running processes with a real name, for `process-picker`. */
function ProcessPicker({ label, value, onChange }: { label: string; value: unknown; onChange: (value: unknown) => void }) {
  const [processes, setProcesses] = useState<ProcessInfo[]>([]);
  const current = typeof value === 'string' ? value : '';

  useEffect(() => {
    void api.processes().then(setProcesses).catch(() => setProcesses([]));
  }, []);

  const options = useMemo(() => {
    const list = processes
      .filter((process) => process.name)
      .map((process) => ({
        value: process.name,
        label: process.title ? `${process.name} — ${process.title}` : process.name,
      }));
    if (current && !list.some((option) => option.value === current)) {
      list.unshift({ value: current, label: current });
    }
    return [{ value: '', label: t('common.none') }, ...list];
  }, [processes, current]);

  return (
    <Field label={label} hint={t('actionEditor.processPlaceholder')}>
      <Select value={current} onChange={onChange} options={options} />
    </Field>
  );
}

/** Board/profile selector for `profile-picker` params. */
function ProfilePicker({
  label,
  value,
  allowAuto,
  onChange,
}: {
  label: string;
  value: unknown;
  allowAuto?: boolean;
  onChange: (value: unknown) => void;
}) {
  const { config } = useStudio();
  const current = typeof value === 'string' ? value : '';
  const boards = config?.boards ?? [];

  const options = useMemo(() => {
    const list = boards.map((board) => ({ value: board.id, label: board.name || board.id }));
    if (allowAuto) {
      list.unshift({ value: 'auto', label: 'Automático (app activa)' });
    }
    if (current && !list.some((option) => option.value === current)) {
      list.push({ value: current, label: current });
    }
    return [{ value: '', label: t('common.none') }, ...list];
  }, [boards, allowAuto, current]);

  return (
    <Field label={label}>
      <Select value={current} onChange={onChange} options={options} />
    </Field>
  );
}

function ParamField({
  param,
  value,
  onChange,
}: {
  param: NonNullable<ActionKind['params']>[number];
  value: unknown;
  onChange: (value: unknown) => void;
}) {
  const label = t(param.labelKey);
  if (param.type === 'checkbox') {
    return <Toggle label={label} checked={value === true} onChange={onChange} />;
  }
  if (param.type === 'select' && param.options) {
    return (
      <Field label={label}>
        <Select
          value={String(value ?? param.default ?? '')}
          onChange={onChange}
          options={param.options.map((option) => ({ value: option.value, label: t(option.labelKey) }))}
        />
      </Field>
    );
  }
  if (param.type === 'number') {
    return (
      <Field label={label}>
        <NumberInput
          value={Number(value ?? param.default ?? 0)}
          min={param.min}
          max={param.max}
          step={param.step}
          onChange={onChange}
        />
      </Field>
    );
  }
  if (param.type === 'profile-picker') {
    return (
      <ProfilePicker
        label={label}
        value={value}
        allowAuto={param.allowAuto}
        onChange={onChange}
      />
    );
  }
  if (param.type === 'app-picker') {
    return <AppPicker label={label} value={value} onChange={onChange} />;
  }
  if (param.type === 'process-picker') {
    return <ProcessPicker label={label} value={value} onChange={onChange} />;
  }
  if (param.type === 'hotkey') {
    const keys = Array.isArray(value) ? (value as string[]) : [];
    return (
      <Field label={label} hint={t('actionEditor.hotkeyRecord')}>
        <TextInput mono value={keys.join('+')} onChange={(text) => onChange(text.split('+').map((key) => key.trim()).filter(Boolean))} />
      </Field>
    );
  }
  return (
    <Field label={label}>
      <TextInput
        value={typeof value === 'string' ? value : value === undefined ? '' : String(value)}
        onChange={onChange}
      />
    </Field>
  );
}
