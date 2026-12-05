import { useEffect, useState } from 'react';
import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { api } from '../lib/api';
import type { AlertConfig } from '../lib/types';
import { Button, Card, Field, Label, NumberInput, SectionHeader, Select, TextInput, Toggle } from '../ui/atoms';

const metrics = [
  'cpu.load',
  'cpu.temp',
  'gpu.load',
  'gpu.temp',
  'gpu.vram',
  'ram.used',
  'disk.usage',
  'net.down',
  'net.up',
  'ping.app',
];

const THRESHOLD_KEY = 'vexadeck.studio.thresholds';

type Thresholds = Record<string, { warn: number; danger: number }>;

function loadThresholds(): Thresholds {
  try {
    return JSON.parse(localStorage.getItem(THRESHOLD_KEY) ?? '{}') as Thresholds;
  } catch {
    return {};
  }
}

function newRule(): AlertConfig {
  return {
    id: `alert_${Math.random().toString(36).slice(2, 8)}`,
    metric: 'cpu.temp',
    op: '>',
    value: 85,
    forSeconds: 5,
    cooldownSec: 30,
    severity: 'critical',
    vibrate: true,
    banner: true,
  };
}

export function TelemetrySection() {
  const { config, modeId, update, telemetry, toast, selection, select } = useStudio();
  const [thresholds, setThresholds] = useState<Thresholds>({});
  const [testText, setTestText] = useState('');
  const [testSeverity, setTestSeverity] = useState('warn');

  useEffect(() => {
    setThresholds(loadThresholds());
  }, []);

  const mode = config?.modes.find((item) => item.id === modeId) ?? config?.modes[0] ?? null;
  if (!config || !mode) return null;

  const selectedMetric = selection.kind === 'metric' ? selection.id : mode.telemetryBar[0] ?? null;
  const selectedRule = selection.kind === 'alert' ? config.alerts.find((rule) => rule.id === selection.id) ?? null : null;

  const patchBar = (bar: string[]) => {
    update((draft) => ({
      ...draft,
      modes: draft.modes.map((item) => (item.id === mode.id ? { ...item, telemetryBar: bar.slice(0, 6) } : item)),
    }));
  };

  const patchRules = (rules: AlertConfig[]) => {
    update((draft) => ({ ...draft, alerts: rules }));
  };

  const saveThresholds = (next: Thresholds) => {
    setThresholds(next);
    localStorage.setItem(THRESHOLD_KEY, JSON.stringify(next));
  };

  return (
    <div>
      <SectionHeader
        title={t('telemetry.title')}
        subtitle={t('telemetry.subtitle', { name: mode.name })}
        actions={
          <Button
            tone="primary"
            onClick={async () => {
              try {
                await api.testAlert({
                  severity: testSeverity,
                  text: testText || t('telemetry.testTextPlaceholder'),
                });
                toast(t('telemetry.testSent'), 'ok');
              } catch {
                toast(t('system.disconnected'), 'danger');
              }
            }}
          >
            {t('telemetry.test')}
          </Button>
        }
      />

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <div className="flex items-center justify-between">
            <Label>{t('telemetry.bar')}</Label>
            <span className="mono text-[10px] text-[var(--vd-muted)]">
              {t('telemetry.barCount', { n: mode.telemetryBar.length })}
            </span>
          </div>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('telemetry.barBody')}</p>

          <div className="mt-3 space-y-1.5">
            {mode.telemetryBar.map((metric, index) => (
              <div
                key={metric}
                className="flex items-center gap-2 rounded-xl border px-2 py-1.5"
                style={{
                  borderColor: selectedMetric === metric ? 'var(--accent)' : 'var(--vd-hairline)',
                }}
              >
                <button
                  type="button"
                  onClick={() => select({ kind: 'metric', id: metric })}
                  className="mono min-w-0 flex-1 truncate text-left text-[11px]"
                >
                  {metric}
                </button>
                <span className="mono text-[10px] text-[var(--vd-text-2)]">
                  {telemetry[metric] !== undefined ? telemetry[metric].toFixed(1) : '—'}
                </span>
                <Button
                  onClick={() => {
                    if (index === 0) return;
                    const next = [...mode.telemetryBar];
                    [next[index - 1], next[index]] = [next[index], next[index - 1]];
                    patchBar(next);
                  }}
                >
                  ↑
                </Button>
                <Button
                  onClick={() => {
                    if (index === mode.telemetryBar.length - 1) return;
                    const next = [...mode.telemetryBar];
                    [next[index + 1], next[index]] = [next[index], next[index + 1]];
                    patchBar(next);
                  }}
                >
                  ↓
                </Button>
                <Button tone="danger" onClick={() => patchBar(mode.telemetryBar.filter((item) => item !== metric))}>
                  ×
                </Button>
              </div>
            ))}
            {mode.telemetryBar.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('telemetry.emptyBar')}</div>
            ) : null}
          </div>

          <div className="mt-2 flex flex-wrap gap-1">
            {metrics
              .filter((metric) => !mode.telemetryBar.includes(metric))
              .map((metric) => (
                <button
                  key={metric}
                  type="button"
                  onClick={() => {
                    if (mode.telemetryBar.length >= 6) {
                      toast(t('telemetry.maxSix'), 'warn');
                      return;
                    }
                    patchBar([...mode.telemetryBar, metric]);
                  }}
                  className="mono rounded-full border border-[var(--vd-hairline)] px-2 py-0.5 text-[9px] text-[var(--vd-muted)] hover:text-[var(--vd-text-2)]"
                >
                  + {metric}
                </button>
              ))}
          </div>
        </Card>

        <Card>
          <Label>{t('telemetry.thresholds')}</Label>
          <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('telemetry.thresholdsBody')}</p>
          {selectedMetric ? (
            <div className="mt-3 grid grid-cols-2 gap-3">
              <Field label={t('telemetry.warn')}>
                <NumberInput
                  value={thresholds[selectedMetric]?.warn ?? 70}
                  min={0}
                  max={100}
                  onChange={(value) =>
                    saveThresholds({
                      ...thresholds,
                      [selectedMetric]: { warn: value, danger: thresholds[selectedMetric]?.danger ?? 90 },
                    })
                  }
                />
              </Field>
              <Field label={t('telemetry.danger')}>
                <NumberInput
                  value={thresholds[selectedMetric]?.danger ?? 90}
                  min={0}
                  max={100}
                  onChange={(value) =>
                    saveThresholds({
                      ...thresholds,
                      [selectedMetric]: { warn: thresholds[selectedMetric]?.warn ?? 70, danger: value },
                    })
                  }
                />
              </Field>
            </div>
          ) : (
            <p className="mt-2 text-[10px] text-[var(--vd-muted)]">{t('telemetry.noMetricSelected')}</p>
          )}

          <div className="mt-4 border-t border-[var(--vd-hairline)] pt-3">
            <Label>{t('telemetry.testTitle')}</Label>
            <div className="mt-2 grid grid-cols-[1fr_120px] gap-2">
              <TextInput value={testText} onChange={setTestText} placeholder={t('telemetry.testTextPlaceholder')} />
              <Select
                value={testSeverity}
                onChange={setTestSeverity}
                options={[
                  { value: 'info', label: t('telemetry.severityInfo') },
                  { value: 'warn', label: t('telemetry.severityWarn') },
                  { value: 'critical', label: t('telemetry.severityCritical') },
                ]}
              />
            </div>
          </div>
        </Card>
      </div>

      <Card className="mt-4">
        <div className="flex items-center justify-between">
          <div>
            <Label>{t('telemetry.rules')}</Label>
            <p className="mt-1 text-[11px] text-[var(--vd-muted)]">{t('telemetry.rulesBody')}</p>
          </div>
          <Button
            tone="primary"
            onClick={() => {
              const rule = newRule();
              patchRules([...config.alerts, rule]);
              select({ kind: 'alert', id: rule.id });
              toast(t('telemetry.ruleAdded'), 'ok');
            }}
          >
            {t('telemetry.addRule')}
          </Button>
        </div>

        <div className="mt-3 grid gap-4 lg:grid-cols-2">
          <div className="space-y-1">
            {config.alerts.map((rule) => (
              <button
                key={rule.id}
                type="button"
                onClick={() => select({ kind: 'alert', id: rule.id })}
                className="flex w-full items-center gap-2 rounded-xl border px-2.5 py-1.5 text-left"
                style={{
                  borderColor: selectedRule?.id === rule.id ? 'var(--accent)' : 'var(--vd-hairline)',
                }}
              >
                <span
                  className="h-2 w-2 rounded-full"
                  style={{
                    background:
                      rule.severity === 'critical'
                        ? 'var(--vd-danger)'
                        : rule.severity === 'warn'
                          ? 'var(--vd-warn)'
                          : 'var(--vd-info)',
                  }}
                />
                <span className="mono flex-1 text-[11px]">
                  {rule.metric} {rule.op} {rule.value}
                </span>
                <span className="text-[9px] text-[var(--vd-muted)]">
                  {t('telemetry.ruleSummary', { metric: rule.metric, op: rule.op, value: rule.value, seconds: rule.forSeconds })}
                </span>
              </button>
            ))}
            {config.alerts.length === 0 ? (
              <div className="text-[10px] text-[var(--vd-muted)]">{t('telemetry.noRules')}</div>
            ) : null}
          </div>

          {selectedRule ? (
            <div className="rounded-2xl border border-[var(--vd-hairline)] p-3">
              <div className="flex items-center justify-between">
                <Label>{t('telemetry.editRule')}</Label>
                <Button
                  tone="danger"
                  onClick={() => {
                    patchRules(config.alerts.filter((rule) => rule.id !== selectedRule.id));
                    select({ kind: 'none' });
                    toast(t('telemetry.ruleDeleted'), 'ok');
                  }}
                >
                  {t('telemetry.deleteRule')}
                </Button>
              </div>
              <div className="mt-2 grid grid-cols-2 gap-2">
                <Field label={t('telemetry.metric')}>
                  <Select
                    value={selectedRule.metric}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, metric: value } : rule)))
                    }
                    options={metrics.map((metric) => ({ value: metric, label: metric }))}
                  />
                </Field>
                <Field label={t('telemetry.op')}>
                  <Select
                    value={selectedRule.op}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, op: value } : rule)))
                    }
                    options={[
                      { value: '>', label: '>' },
                      { value: '>=', label: '≥' },
                      { value: '<', label: '<' },
                      { value: '<=', label: '≤' },
                    ]}
                  />
                </Field>
                <Field label={t('telemetry.value')}>
                  <NumberInput
                    value={selectedRule.value}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, value } : rule)))
                    }
                  />
                </Field>
                <Field label={t('telemetry.forSeconds')}>
                  <NumberInput
                    value={selectedRule.forSeconds}
                    min={0}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, forSeconds: value } : rule)))
                    }
                  />
                </Field>
                <Field label={t('telemetry.cooldown')}>
                  <NumberInput
                    value={selectedRule.cooldownSec}
                    min={0}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, cooldownSec: value } : rule)))
                    }
                  />
                </Field>
                <Field label={t('telemetry.severity')}>
                  <Select
                    value={selectedRule.severity}
                    onChange={(value) =>
                      patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, severity: value } : rule)))
                    }
                    options={[
                      { value: 'info', label: t('telemetry.severityInfo') },
                      { value: 'warn', label: t('telemetry.severityWarn') },
                      { value: 'critical', label: t('telemetry.severityCritical') },
                    ]}
                  />
                </Field>
              </div>
              <div className="mt-2 space-y-1">
                <Toggle
                  label={t('telemetry.vibrate')}
                  checked={selectedRule.vibrate}
                  onChange={(value) =>
                    patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, vibrate: value } : rule)))
                  }
                />
                <Toggle
                  label={t('telemetry.banner')}
                  checked={selectedRule.banner}
                  onChange={(value) =>
                    patchRules(config.alerts.map((rule) => (rule.id === selectedRule.id ? { ...rule, banner: value } : rule)))
                  }
                />
              </div>
            </div>
          ) : (
            <div className="text-[10px] text-[var(--vd-muted)]">{t('telemetry.unsavedRule')}</div>
          )}
        </div>
      </Card>
    </div>
  );
}
