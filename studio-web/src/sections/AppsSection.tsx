import { useEffect, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import type { AppInfo, ProcessInfo } from '../lib/types';
import { Button, Card, Empty, Field, Label, SectionHeader, Select, TextInput } from '../ui/atoms';

export function AppsSection() {
  const { config, modeId, update, toast, actionSchemas } = useStudio();
  const [apps, setApps] = useState<AppInfo[]>([]);
  const [processes, setProcesses] = useState<ProcessInfo[]>([]);
  const [manual, setManual] = useState('');
  const [selectedBoard, setSelectedBoard] = useState('');
  const [selectedMode, setSelectedMode] = useState('');

  const mode = config?.modes.find((item) => item.id === modeId) ?? config?.modes[0] ?? null;

  useEffect(() => {
    void api.apps('all').then(setApps).catch(() => setApps([]));
    void api.processes().then(setProcesses).catch(() => setProcesses([]));
  }, []);

  useEffect(() => {
    setSelectedBoard(mode?.deck.appBoards?.[0]?.boardId ?? config?.boards[0]?.id ?? '');
  }, [mode?.id, config?.boards, mode?.deck.appBoards]);

  if (!config || !mode) return null;
  const rules = mode.deck.appBoards ?? [];

  const setRules = (next: typeof rules) => {
    update((draft) => ({
      ...draft,
      modes: draft.modes.map((item) => (item.id === mode.id ? { ...item, deck: { ...item.deck, appBoards: next } } : item)),
    }));
  };

  const assign = (process: string) => {
    const name = process.trim().toLowerCase();
    if (!name) return;
    if (rules.some((rule) => rule.processes.some((item) => item.toLowerCase() === name))) {
      toast(t('apps.duplicate'), 'warn');
      return;
    }
    setRules([
      ...rules,
      {
        processes: [name],
        boardId: selectedBoard || config.defaultBoardId,
        modeId: selectedMode || null,
      },
    ]);
    setManual('');
    toast(t('apps.added'), 'ok');
  };

  const processNameForApp = (app: AppInfo) => {
    const launch = (app.launch || '').trim();
    if (launch.toLowerCase().endsWith('.exe')) {
      const file = launch.split(/[\\/]/).pop();
      if (file) return file;
    }
    return app.name.toLowerCase().endsWith('.exe') ? app.name : `${app.name}.exe`;
  };

  const findRule = (processName: string) => {
    const target = processName.trim().toLowerCase();
    return rules.find((rule) => rule.processes.some((p) => p.trim().toLowerCase() === target));
  };

  const running = processes.filter((process) => !process.name.toLowerCase().includes('vexadeck')).slice(0, 40);

  return (
    <div>
      <SectionHeader
        title={t('apps.title')}
        subtitle={t('apps.subtitle', { name: mode.name })}
        actions={
          <Button
            onClick={() => {
              void api.apps('all').then(setApps).catch(() => setApps([]));
              void api.processes().then(setProcesses).catch(() => setProcesses([]));
              toast(t('apps.refresh'), 'info');
            }}
          >
            {t('apps.refresh')}
          </Button>
        }
      />

      <div className="grid gap-4 lg:grid-cols-[1fr_1.2fr]">
        <Card>
          <Label>{t('apps.defaultBoard')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('apps.defaultBoardBody')}</p>
          <div className="mt-2">
            <Select
              value={mode.deck.defaultBoardId ?? config.defaultBoardId}
              onChange={(value) =>
                update((draft) => ({
                  ...draft,
                  modes: draft.modes.map((item) =>
                    item.id === mode.id ? { ...item, deck: { ...item.deck, defaultBoardId: value } } : item,
                  ),
                }))
              }
              options={config.boards.map((board) => ({ value: board.id, label: board.name }))}
            />
          </div>

          <div className="mt-4 border-t border-[var(--vd-hairline)] pt-3">
            <Label>{t('apps.addApp')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('apps.addAppBody')}</p>
            <div className="mt-2 grid gap-2">
              <Field label={t('apps.board')}>
                <Select
                  value={selectedBoard}
                  onChange={setSelectedBoard}
                  options={config.boards.map((board) => ({ value: board.id, label: board.name }))}
                />
              </Field>
              <Field label="Modo al abrir (opcional)">
                <Select
                  value={selectedMode}
                  onChange={setSelectedMode}
                  options={[
                    { value: '', label: 'Sin cambio de modo' },
                    ...config.modes.map((m) => ({ value: m.id, label: m.name })),
                  ]}
                />
              </Field>
              <Field label={t('apps.manualProcess')} hint={t('apps.manualProcessHint')}>
                <div className="flex gap-2">
                  <TextInput value={manual} onChange={setManual} mono placeholder="spotify.exe" />
                  <Button tone="primary" onClick={() => assign(manual)}>
                    {t('apps.add')}
                  </Button>
                </div>
              </Field>
            </div>
          </div>
        </Card>

        <Card>
          <Label>{t('apps.assignments')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('apps.assignmentsBody')}</p>

          <div className="mt-3 space-y-1.5">
            {rules.map((rule, index) => (
              <div key={`${rule.processes[0]}-${index}`} className="flex items-center gap-2 rounded-xl border border-[var(--vd-hairline)] px-2.5 py-1.5">
                <span className="mono min-w-0 flex-1 truncate text-[11px] text-[var(--vd-text-2)]">
                  {rule.processes.join(', ')}
                </span>
                <div className="w-32">
                  <Select
                    value={rule.boardId}
                    onChange={(value) => {
                      const next = [...rules];
                      next[index] = { ...rule, boardId: value };
                      setRules(next);
                    }}
                    options={config.boards.map((board) => ({ value: board.id, label: board.name }))}
                  />
                </div>
                <div className="w-36">
                  <Select
                    value={rule.modeId ?? ''}
                    onChange={(value) => {
                      const next = [...rules];
                      next[index] = { ...rule, modeId: value || null };
                      setRules(next);
                    }}
                    options={[
                      { value: '', label: 'Sin cambio de modo' },
                      ...config.modes.map((m) => ({ value: m.id, label: m.name })),
                    ]}
                  />
                </div>
                <Button tone="danger" onClick={() => setRules(rules.filter((_, i) => i !== index))}>
                  ×
                </Button>
              </div>
            ))}
            {rules.length === 0 ? <Empty text={t('apps.noAssignments')} /> : null}
          </div>
        </Card>
      </div>

      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card>
          <Label>{t('apps.runningApps')}</Label>
          <div className="mt-2 max-h-[260px] space-y-1 overflow-y-auto">
            {running.map((process) => {
              const matched = findRule(process.name);
              const boardName = matched ? config.boards.find((b) => b.id === matched.boardId)?.name : null;
              const modeName = matched?.modeId ? config.modes.find((m) => m.id === matched.modeId)?.name : null;
              return (
                <button
                  key={process.id}
                  type="button"
                  onClick={() => assign(process.name)}
                  className="flex w-full items-center gap-2 rounded-lg px-2 py-1 text-left hover:bg-[var(--vd-surface-2)]"
                >
                  <span className="min-w-0 flex-1 truncate text-[11px]">{process.name}</span>
                  {boardName ? (
                    <span className="shrink-0 rounded-full border border-[var(--vd-hairline)] px-1.5 py-0.5 text-[9px] text-[var(--vd-text-2)]">
                      {modeName ? `${boardName} · ${modeName}` : boardName}
                    </span>
                  ) : (
                    <span className="truncate text-[9px] text-[var(--vd-muted)]">{process.title}</span>
                  )}
                </button>
              );
            })}
            {running.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('apps.noRunning')}</div>
            ) : null}
          </div>
        </Card>

        <Card>
          <Label>{t('apps.installed')}</Label>
          <div className="mt-2 max-h-[260px] space-y-1 overflow-y-auto">
            {apps.slice(0, 120).map((app) => {
              const procName = processNameForApp(app);
              const matched = findRule(procName);
              const boardName = matched ? config.boards.find((b) => b.id === matched.boardId)?.name : null;
              const modeName = matched?.modeId ? config.modes.find((m) => m.id === matched.modeId)?.name : null;
              return (
                <button
                  key={`${app.name}-${app.launch}`}
                  type="button"
                  onClick={() => assign(procName)}
                  className="flex w-full items-center gap-2 rounded-lg px-2 py-1 text-left hover:bg-[var(--vd-surface-2)]"
                >
                  <span className="min-w-0 flex-1 truncate text-[11px]">{app.name}</span>
                  {boardName ? (
                    <span className="shrink-0 rounded-full border border-[var(--vd-hairline)] px-1.5 py-0.5 text-[9px] text-[var(--vd-text-2)]">
                      {modeName ? `${boardName} · ${modeName}` : boardName}
                    </span>
                  ) : (
                    <span className="text-[9px] text-[var(--vd-muted)]">{app.source}</span>
                  )}
                </button>
              );
            })}
            {apps.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('apps.noInstalled')}</div>
            ) : null}
          </div>
        </Card>
      </div>
    </div>
  );
}
