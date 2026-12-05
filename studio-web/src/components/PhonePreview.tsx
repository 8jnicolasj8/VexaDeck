import { t } from '../lib/i18n';
import { useStudio } from '../lib/store';
import { IconGlyph } from '../ui/atoms';

/**
 * Studio's phone preview. It uses the same tokens and the same 12×6 / deck
 * grid math as the Android app (`design/LAYOUT.md`), so what you see here is
 * where things land on the phone.
 */
export function PhonePreview() {
  const { config, activeMode, telemetry } = useStudio();
  const mode = activeMode();
  if (!config || !mode) {
    return <div className="text-xs text-[var(--vd-muted)]">{t('modes.empty')}</div>;
  }

  const board =
    config.boards.find((item) => item.id === mode.deck.defaultBoardId) ??
    config.boards.find((item) => item.id === config.defaultBoardId) ??
    config.boards[0];
  const page = board?.pages[0];
  const accent = mode.accent;

  return (
    <div>
      <div className="mb-2 flex items-center justify-between">
        <div className="label">{t('designer.previewClean')}</div>
        <div className="mono text-[10px] text-[var(--vd-muted)]">{mode.name}</div>
      </div>

      <div
        className="dot-grid overflow-hidden rounded-[26px] border-4 border-[#050607] shadow-[0_20px_60px_rgba(0,0,0,0.55)]"
        style={{ background: mode.screen.oled ? '#000' : 'var(--vd-bg)', aspectRatio: '20 / 9' }}
      >
        <div className="flex h-full flex-col p-2" style={{ ['--accent' as string]: accent }}>
          <div className="flex h-6 items-center gap-2 text-[8px]">
            <span className="flex items-center gap-1 rounded-full border border-[var(--vd-hairline)] bg-[var(--vd-surface-1)] px-1.5 py-0.5">
              <span className="h-1 w-1 rounded-full" style={{ background: config.host.pcColor }} />
              <span className="uppercase tracking-wide text-[var(--vd-text-2)]">{config.host.pcName ?? 'PC'}</span>
            </span>
            <span className="flex items-center gap-0.5 rounded-full bg-[var(--vd-surface-1)] p-0.5">
              {config.modes.slice(0, 3).map((item) => (
                <span
                  key={item.id}
                  className="rounded-full px-1.5 py-0.5"
                  style={{
                    background: item.id === mode.id ? item.accent : 'transparent',
                    color: item.id === mode.id ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
                  }}
                >
                  {item.name}
                </span>
              ))}
            </span>
            <span className="ml-auto flex items-center gap-1 text-[var(--vd-muted)]">
              <span className="h-1 w-1 rounded-full bg-[var(--vd-ok)]" />
              <span className="mono">{telemetry['ping.app']?.toFixed(0) ?? 12} ms</span>
            </span>
          </div>

          <div className="mt-1 flex min-h-0 flex-1 gap-2">
            <div className="grid min-w-0 flex-1 gap-1.5" style={{ gridTemplateColumns: 'repeat(12, 1fr)', gridTemplateRows: 'repeat(6, 1fr)' }}>
              {(mode.home.widgets ?? []).map((widget) => (
                <div
                  key={widget.id}
                  className="overflow-hidden rounded-[10px] border border-[var(--vd-hairline)] bg-[var(--vd-surface-1)] p-1.5"
                  style={{
                    gridColumn: `${widget.pos.col + 1} / span ${widget.pos.w}`,
                    gridRow: `${widget.pos.row + 1} / span ${widget.pos.h}`,
                  }}
                >
                  <WidgetPreview type={widget.type} config={widget.config as Record<string, unknown> | null} accent={accent} />
                </div>
              ))}
            </div>

            <div className="hidden w-[42%] shrink-0 flex-col gap-1 md:flex">
              <div className="grid flex-1 gap-1" style={{ gridTemplateColumns: `repeat(${board?.grid.cols ?? 8}, 1fr)` }}>
                {(page?.buttons ?? []).slice(0, (board?.grid.cols ?? 8) * 2).map((button) => (
                  <div key={button.id} className="keycap flex aspect-square flex-col items-center justify-center gap-0.5">
                    <IconGlyph name={button.icon.value} size={11} />
                    <span className="w-full truncate text-center text-[6px] text-[var(--vd-text-2)]">{button.label}</span>
                  </div>
                ))}
              </div>
              <div className="flex justify-between border-t border-[var(--vd-hairline)] pt-1">
                {mode.telemetryBar.slice(0, 4).map((metric) => (
                  <div key={metric} className="flex flex-col gap-0.5">
                    <span className="mono text-[6px] text-[var(--vd-text-2)]">
                      {metric.replace('.', ' ')} {telemetry[metric]?.toFixed(0) ?? '—'}
                    </span>
                    <span className="h-[2px] w-8 rounded-full" style={{ background: accent, opacity: 0.7 }} />
                  </div>
                ))}
              </div>
            </div>
          </div>
        </div>
      </div>

      <div className="mt-2 text-[10px] text-[var(--vd-muted)]">
        {t('designer.gridInfo')} · {t('designer.sizeLabel', { w: mode.home.cols, h: mode.home.rows })}
      </div>
    </div>
  );
}

function WidgetPreview({
  type,
  config,
  accent,
}: {
  type: string;
  config: Record<string, unknown> | null;
  accent: string;
}) {
  switch (type) {
    case 'nowplaying':
      return (
        <div className="flex h-full gap-1.5">
          <div className="h-full w-[38%] rounded-[8px] bg-[var(--vd-surface-3)]" />
          <div className="flex min-w-0 flex-1 flex-col justify-center gap-0.5">
            <div className="truncate text-[8px] font-medium">{t('widget.trackTitle')}</div>
            <div className="truncate text-[7px] text-[var(--vd-text-2)]">{t('widget.trackArtist')}</div>
            <div className="mt-1 h-[2px] w-full rounded-full bg-[var(--vd-surface-3)]">
              <div className="h-[2px] w-1/3 rounded-full" style={{ background: accent }} />
            </div>
            <div className="mt-1 flex items-center gap-1.5 text-[var(--vd-text-2)]">
              <IconGlyph name="prev" size={8} />
              <span className="grid h-4 w-4 place-items-center rounded-full" style={{ background: accent, color: 'var(--vd-on-accent)' }}>
                <IconGlyph name="pause" size={8} />
              </span>
              <IconGlyph name="next" size={8} />
            </div>
          </div>
        </div>
      );
    case 'clock':
      return (
        <div className="flex h-full flex-col justify-center">
          <div className="mono text-[15px] leading-none">21:47</div>
          <div className="mt-0.5 text-[7px] text-[var(--vd-muted)]">jue 4 dic</div>
        </div>
      );
    case 'telemetry':
      return (
        <div className="flex h-full flex-col justify-center gap-1">
          {['GPU', 'CPU'].map((label, index) => (
            <div key={label} className="flex items-center gap-1">
              <span className="mono w-5 text-[6px] text-[var(--vd-text-2)]">{label}</span>
              <div className="flex flex-1 gap-[1px]">
                {Array.from({ length: 12 }).map((_, segment) => (
                  <span
                    key={segment}
                    className="h-1 flex-1 rounded-[1px]"
                    style={{
                      background: segment < 8 - index * 2 ? accent : 'var(--vd-surface-3)',
                      opacity: label === 'CPU' ? 0.85 : 1,
                    }}
                  />
                ))}
              </div>
              <span className="mono w-4 text-right text-[6px]">{index === 0 ? 67 : 42}%</span>
            </div>
          ))}
        </div>
      );
    case 'mixer':
      return (
        <div className="flex h-full items-end justify-around gap-1">
          {[60, 35, 75].map((value, index) => (
            <div key={index} className="flex h-full w-1.5 items-end rounded-full bg-[var(--vd-surface-3)]">
              <div className="w-full rounded-full" style={{ height: `${value}%`, background: accent }} />
            </div>
          ))}
        </div>
      );
    case 'activeapp':
      return (
        <div className="flex h-full flex-col justify-center">
          <div className="text-[7px] text-[var(--vd-muted)]">APP ACTIVA</div>
          <div className="truncate text-[8px]">VS Code</div>
          <div className="mt-0.5 flex items-center gap-1 text-[6px] text-[var(--vd-muted)]">
            <span className="h-1 w-1 rounded-full" style={{ background: 'var(--vd-ok)' }} /> AUTO
          </div>
        </div>
      );
    case 'quickkeys':
      return (
        <div className="grid h-full grid-cols-3 gap-1">
          {['copy', 'paste', 'terminal'].map((icon) => (
            <div key={icon} className="grid place-items-center rounded-md bg-[var(--vd-surface-2)]">
              <IconGlyph name={icon} size={9} />
            </div>
          ))}
        </div>
      );
    case 'audiooutput':
      return (
        <div className="flex h-full flex-col justify-center gap-0.5">
          <IconGlyph name="volume" size={9} />
          <div className="mono text-[10px]">62%</div>
          <div className="text-[6px] text-[var(--vd-muted)]">{t('widget.audioDefault')}</div>
        </div>
      );
    case 'clipboard':
      return (
        <div className="flex h-full flex-col justify-between">
          <div className="text-[6px] text-[var(--vd-muted)]">PORTAPAPELES</div>
          <div className="line-clamp-2 text-[7px] text-[var(--vd-text-2)]">
            {t('widget.clipboardSample')}
          </div>
          <div className="flex gap-1 text-[6px] text-[var(--vd-text-2)]">
            <IconGlyph name="copy" size={7} /> {t('widget.clipboardCopy')}
          </div>
        </div>
      );
    case 'timer':
      return (
        <div className="flex h-full flex-col justify-center">
          <div className="mono text-[12px]">{String(config?.minutes ?? 25)}:00</div>
          <div className="text-[6px] text-[var(--vd-muted)]">POMODORO</div>
        </div>
      );
    default:
      return <div className="text-[7px] text-[var(--vd-muted)]">{t('widget.unknown')}</div>;
  }
}
