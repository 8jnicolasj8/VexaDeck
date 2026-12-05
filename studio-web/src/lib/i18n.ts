import { esAR } from '../i18n/es-AR';

/**
 * Minimal i18n: every visible string lives in es-AR.ts. `t` interpolates
 * {placeholders}; a missing key is reported once in the console so a typo is
 * visible during development instead of shipping a raw key.
 */
const missing = new Set<string>();

export function t(key: string, vars?: Record<string, string | number>): string {
  let value = esAR[key];
  if (value === undefined) {
    if (!missing.has(key)) {
      missing.add(key);
      console.warn(`[i18n] missing key: ${key}`);
    }
    value = key;
  }
  if (!vars) return value;
  return value.replace(/\{(\w+)\}/g, (_, name: string) => String(vars[name] ?? `{${name}}`));
}

export function formatDate(value: string | null | undefined): string {
  if (!value) return t('common.none');
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return t('common.none');
  return date.toLocaleString('es-AR', { dateStyle: 'short', timeStyle: 'short' });
}
