import { useEffect, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import type { AppBoardRule, AppInfo, ContextReport, ProcessInfo } from '../lib/types';
import { Button, Card, Empty, Field, Label, SectionHeader, Select, TextInput } from '../ui/atoms';

/**
 * Global app → board map. Assignments no longer live inside a mode, so an app
 * switches the phone to the same board whichever mode is active.
 */
export function AppsSection() {
  const { config, update, toast } = useStudio();
  const [apps, setApps] = useState<AppInfo[]>([]);
  const [processes, setProcesses] = useState<ProcessInfo[]>([]);
  const [manual, setManual] = useState('');
  const [selectedBoard, setSelectedBoard] = useState('');
  const [report, setReport] = useState<ContextReport | null>(null);

  const refreshContext = () => {
    void api.context().then(setReport).catch(() => setReport(null));
  };

  useEffect(() => {
    void api.apps('all').then(setApps).catch(() => setApps([]));
    void api.processes().then(setProcesses).catch(() => setProcesses([]));
    refreshContext();
    const timer = window.setInterval(refreshContext, 2000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    setSelectedBoard((current) => current || config?.boards[0]?.id || '');
  }, [config?.boards]);

  if (!config) return null;

  const rules = config.appMap ?? [];

  const setRules = (next: AppBoardRule[]) => {
    update((draft) => ({ ...draft, appMap: next }));
  };

  const normalizeProcess = (value: string) => {
    const file = value.trim().split(/[\\/]/).pop() ?? '';
    const name = file.toLowerCase();
    if (!name) return '';
    return name.includes('.') ? name : `${name}.exe`;
  };

  const assign = (process: string) => {
    const name = normalizeProcess(process);
    if (!name) return;
    if (rules.some((rule) => rule.processes.some((item) => normalizeProcess(item) === name))) {
      toast(t('apps.duplicate'), 'warn');
      return;
    }
    setRules([...rules, { processes: [name], boardId: selectedBoard || config.defaultBoardId }]);
    setManual('');
    toast(t('apps.added'), 'ok');
  };

  const processNameForApp = (app: AppInfo) => {
    const launch = (app.launch || '').trim();
    if (launch.toLowerCase().endsWith('.exe')) {
      const file = launch.split(/[\\/]/).pop();
      if (file) return normalizeProcess(file);
    }
    return normalizeProcess(app.name);
  };

  const findRule = (processName: string) => {
    const target = normalizeProcess(processName);
    return rules.find((rule) => rule.processes.some((item) => normalizeProcess(item) === target));
  };

  const modeForBoard = (boardId: string) => {
    const modeId = config.boards.find((board) => board.id === boardId)?.modeId;
    return config.modes.find((mode) => mode.id === modeId)?.name ?? t('apps.noMode');
  };

  const active = report?.devices.find((device) => device.context)?.context ?? null;
  const activeBoard = active ? config.boards.find((board) => board.id === active.boardId) : null;
  const activeMode = active ? config.modes.find((mode) => mode.id === active.modeId) : null;

  const running = processes.filter((process) => !process.name.toLowerCase().includes('vexadeck')).slice(0, 40);

  const renderList = (items: { key: string; name: string; hint?: string | null }[], emptyKey: string) => (
    <div className="mt-2 max-h-[260px] space-y-1 overflow-y-auto">
      {items.map((item) => {
        const matched = findRule(item.name);
        const boardName = matched ? config.boards.find((b) => b.id === matched.boardId)?.name : null;
        return (
          <button
            key={item.key}
            type="button"
            onClick={() => assign(item.name)}
            className="flex w-full items-center gap-2 rounded-lg px-2 py-1 text-left hover:bg-[var(--vd-surface-2)]"
          >
            <span className="mono min-w-0 flex-1 truncate text-[11px]">{item.name}</span>
            {boardName ? (
              <span className="shrink-0 rounded-full border border-[var(--vd-hairline)] px-1.5 py-0.5 text-[9px] text-[var(--vd-text-2)]">
                {boardName}
              </span>
            ) : (
              <span className="truncate text-[9px] text-[var(--vd-muted)]">{item.hint}</span>
            )}
          </button>
        );
      })}
      {items.length === 0 ? <div className="text-[10px] text-[var(--vd-muted)]">{t(emptyKey)}</div> : null}
    </div>
  );

  return (
    <div>
      <SectionHeader
        title={t('apps.title')}
        subtitle={t('apps.subtitle')}
        actions={
          <Button
            onClick={() => {
              void api.apps('all').then(setApps).catch(() => setApps([]));
              void api.processes().then(setProcesses).catch(() => setProcesses([]));
              refreshContext();
              toast(t('apps.refresh'), 'info');
            }}
          >
            {t('apps.refresh')}
          </Button>
        }
      />

      <Card>
        <div className="flex flex-wrap items-center gap-2">
          <Label>{t('apps.context')}</Label>
          <span className="mono text-[10px] text-[var(--vd-muted)]">{report?.process || t('apps.contextNone')}</span>
          <span className="ml-auto flex items-center gap-1.5 text-[11px]">
            <span className="rounded-full border border-[var(--vd-hairline)] px-2 py-0.5">
              {activeBoard?.name ?? t('apps.contextNone')}
            </span>
            <span className="text-[var(--vd-muted)]">·</span>
            <span className="rounded-full border border-[var(--vd-hairline)] px-2 py-0.5">
              {activeMode?.name ?? t('apps.contextNone')}
            </span>
            {active?.reason ? (
              <span className="text-[9px] text-[var(--vd-muted)]">({active.reason})</span>
            ) : null}
          </span>
        </div>
      </Card>

      <div className="mt-4 grid gap-4 lg:grid-cols-[1fr_1.2fr]">
        <Card>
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
            <Field label={t('apps.manualProcess')} hint={t('apps.manualProcessHint')}>
              <div className="flex gap-2">
                <TextInput value={manual} onChange={setManual} mono placeholder="spotify.exe" />
                <Button tone="primary" onClick={() => assign(manual)}>
                  {t('apps.add')}
                </Button>
              </div>
            </Field>
            {selectedBoard ? (
              <div className="text-[10px] text-[var(--vd-muted)]">
                {t('apps.resultMode')}: {modeForBoard(selectedBoard)}
              </div>
            ) : null}
          </div>
        </Card>

        <Card>
          <Label>{t('apps.assignments')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('apps.assignmentsBody')}</p>

          <div className="mt-3 space-y-1.5">
            {rules.map((rule, index) => {
              const duplicate =
                rules.filter((other) => other.processes.some((p) => normalizeProcess(p) === normalizeProcess(rule.processes[0]))).length > 1;
              return (
                <div
                  key={`${rule.processes[0]}-${index}`}
                  className="flex items-center gap-2 rounded-xl border px-2.5 py-1.5"
                  style={{ borderColor: duplicate ? 'var(--vd-danger, #FF5C5C)' : 'var(--vd-hairline)' }}
                >
                  <span className="mono min-w-0 flex-1 truncate text-[11px] text-[var(--vd-text-2)]">
                    {rule.processes.join(', ')}
                  </span>
                  <span className="shrink-0 text-[9px] text-[var(--vd-muted)]">
                    → {modeForBoard(rule.boardId)}
                  </span>
                  <div className="w-40">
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
                  <Button tone="danger" onClick={() => setRules(rules.filter((_, i) => i !== index))}>
                    ×
                  </Button>
                </div>
              );
            })}
            {rules.length === 0 ? <Empty text={t('apps.noAssignments')} /> : null}
          </div>
        </Card>
      </div>

      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card>
          <Label>{t('apps.runningApps')}</Label>
          {renderList(
            running.map((process) => ({ key: String(process.id), name: process.name, hint: process.title })),
            'apps.noRunning',
          )}
        </Card>

        <Card>
          <Label>{t('apps.installed')}</Label>
          {renderList(
            apps.map((app) => ({ key: `${app.name}-${app.launch}`, name: processNameForApp(app), hint: app.source })),
            'apps.noInstalled',
          )}
        </Card>
      </div>
    </div>
  );
}
