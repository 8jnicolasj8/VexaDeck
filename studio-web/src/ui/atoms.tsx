import type { ReactNode } from 'react';
import { ICON_BANK } from '../data/iconBank';
import {
  ArrowsClockwise,
  Camera,
  CaretDown,
  Check,
  Clock,
  Copy,
  CursorClick,
  DiscordLogo,
  FloppyDisk,
  Folder,
  GameController,
  Gauge,
  Gear,
  GitBranch,
  Hammer,
  Keyboard,
  Lightning,
  Lock,
  MagnifyingGlass,
  Microphone,
  Monitor,
  MusicNote,
  Pause,
  Play,
  Plus,
  Power,
  Repeat,
  Shuffle,
  SkipBack,
  SkipForward,
  Sliders,
  SpeakerHigh,
  SpotifyLogo,
  Terminal,
  Trash,
  WarningCircle,
  WifiHigh,
  X,
  type Icon,
} from '@phosphor-icons/react';

const icons: Record<string, Icon> = {
  power: Power,
  mic: Microphone,
  microphone: Microphone,
  lock: Lock,
  camera: Camera,
  screenshot: Camera,
  album: MusicNote,
  music: MusicNote,
  spotify: SpotifyLogo,
  discord: DiscordLogo,
  terminal: Terminal,
  git: GitBranch,
  build: Hammer,
  paste: Copy,
  copy: Copy,
  volume: SpeakerHigh,
  settings: Gear,
  folder: Folder,
  game: GameController,
  gamepad: GameController,
  bolt: Lightning,
  lightning: Lightning,
  save: FloppyDisk,
  grid: Keyboard,
  monitor: Monitor,
  clock: Clock,
  gauge: Gauge,
  sliders: Sliders,
  keyboard: Keyboard,
  wifi: WifiHigh,
  refresh: ArrowsClockwise,
  cursor: CursorClick,
  play: Play,
  pause: Pause,
  next: SkipForward,
  prev: SkipBack,
  shuffle: Shuffle,
  repeat: Repeat,
  warning: WarningCircle,
  check: Check,
  trash: Trash,
  plus: Plus,
  close: X,
  caret: CaretDown,
};

/**
 * La biblioteca de botones (design/buttons) vive en public/icons/buttons y se
 * sirve desde /studio/icons/buttons. Tiene prioridad sobre el vector.
 */
const bankIcons = new Set(ICON_BANK);

export function IconGlyph({
  name,
  kind,
  size = 18,
  className,
}: {
  name: string;
  kind?: string;
  size?: number;
  className?: string;
}) {
  const isImage =
    kind === 'exe' ||
    kind === 'image' ||
    name.startsWith('/icons/') ||
    name.startsWith('data:') ||
    name.startsWith('http://') ||
    name.startsWith('https://');
  if (isImage && name && name !== 'auto') {
    return (
      <img
        src={name}
        alt=""
        width={size}
        height={size}
        className={`shrink-0 rounded object-contain ${className ?? ''}`}
        style={{ width: size, height: size }}
      />
    );
  }
  const key = name.replace(/^lucide:/, '').toLowerCase();
  if (bankIcons.has(key)) {
    return (
      <img
        src={`/studio/icons/buttons/${key}.png`}
        alt=""
        width={size}
        height={size}
        className={`shrink-0 object-contain ${className ?? ''}`}
        style={{ width: size, height: size }}
      />
    );
  }
  const Glyph = icons[key] ?? MusicNote;
  return <Glyph size={size} weight="regular" className={className} />;
}

export function Button({
  children,
  onClick,
  tone = 'secondary',
  disabled,
  title,
  type = 'button',
}: {
  children: ReactNode;
  onClick?: () => void;
  tone?: 'primary' | 'secondary' | 'ghost' | 'danger';
  disabled?: boolean;
  title?: string;
  type?: 'button' | 'submit';
}) {
  const base =
    'inline-flex items-center gap-1.5 rounded-full text-xs font-medium px-3.5 py-1.5 transition-colors disabled:opacity-40 disabled:cursor-not-allowed';
  const tones: Record<string, string> = {
    primary: 'bg-[var(--accent)] text-[var(--vd-on-accent)] hover:brightness-110',
    secondary:
      'border border-[var(--vd-hairline)] text-[var(--vd-text-2)] hover:text-[var(--vd-text)] hover:border-[var(--vd-surface-3)]',
    ghost: 'text-[var(--vd-text-2)] hover:text-[var(--vd-text)]',
    danger:
      'border border-[var(--vd-danger)]/50 text-[var(--vd-danger)] hover:bg-[var(--vd-danger)]/10',
  };
  return (
    <button type={type} onClick={onClick} disabled={disabled} title={title} className={`${base} ${tones[tone]}`}>
      {children}
    </button>
  );
}

export function Card({
  children,
  className = '',
  accent = false,
}: {
  children: ReactNode;
  className?: string;
  accent?: boolean;
}) {
  return (
    <div
      className={`card p-4 ${className}`}
      style={accent ? { borderColor: 'color-mix(in srgb, var(--accent) 55%, transparent)' } : undefined}
    >
      {children}
    </div>
  );
}

export function Label({ children }: { children: ReactNode }) {
  return <div className="label">{children}</div>;
}

export function Field({
  label,
  children,
  hint,
}: {
  label: string;
  children: ReactNode;
  hint?: string;
}) {
  return (
    <label className="flex flex-col gap-1.5">
      <span className="label">{label}</span>
      {children}
      {hint ? <span className="text-[10px] text-[var(--vd-muted)]">{hint}</span> : null}
    </label>
  );
}

export function TextInput({
  value,
  onChange,
  placeholder,
  mono,
}: {
  value: string;
  onChange: (value: string) => void;
  placeholder?: string;
  mono?: boolean;
}) {
  return (
    <input
      value={value}
      placeholder={placeholder}
      onChange={(event) => onChange(event.target.value)}
      className={mono ? 'mono w-full' : 'w-full'}
    />
  );
}

export function NumberInput({
  value,
  onChange,
  min,
  max,
  step = 1,
}: {
  value: number;
  onChange: (value: number) => void;
  min?: number;
  max?: number;
  step?: number;
}) {
  return (
    <input
      type="number"
      className="mono w-full"
      value={Number.isFinite(value) ? value : 0}
      min={min}
      max={max}
      step={step}
      onChange={(event) => {
        const next = Number(event.target.value);
        if (!Number.isNaN(next)) onChange(next);
      }}
    />
  );
}

export function Select({
  value,
  onChange,
  options,
}: {
  value: string;
  onChange: (value: string) => void;
  options: { value: string; label: string }[];
}) {
  return (
    <select value={value} onChange={(event) => onChange(event.target.value)} className="w-full">
      {options.map((option) => (
        <option key={option.value} value={option.value}>
          {option.label}
        </option>
      ))}
    </select>
  );
}

export function Toggle({
  checked,
  onChange,
  label,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
  label: string;
}) {
  return (
    <button
      type="button"
      onClick={() => onChange(!checked)}
      className="flex w-full items-center justify-between gap-3 text-left"
      aria-pressed={checked}
    >
      <span className="text-xs text-[var(--vd-text-2)]">{label}</span>
      <span
        className="relative h-5 w-9 shrink-0 rounded-full border transition-colors"
        style={{
          background: checked ? 'var(--accent)' : 'var(--vd-surface-3)',
          borderColor: checked ? 'var(--accent)' : 'var(--vd-hairline)',
        }}
      >
        <span
          className="absolute top-[2px] h-3.5 w-3.5 rounded-full transition-all"
          style={{
            left: checked ? 18 : 2,
            background: checked ? 'var(--vd-on-accent)' : 'var(--vd-text-2)',
          }}
        />
      </span>
    </button>
  );
}

export function SectionHeader({
  title,
  subtitle,
  actions,
}: {
  title: string;
  subtitle?: string;
  actions?: ReactNode;
}) {
  return (
    <div className="mb-4 flex items-start justify-between gap-4">
      <div>
        <h1 className="text-lg font-semibold text-[var(--vd-text)]">{title}</h1>
        {subtitle ? <p className="mt-1 text-xs text-[var(--vd-muted)]">{subtitle}</p> : null}
      </div>
      {actions ? <div className="flex items-center gap-2">{actions}</div> : null}
    </div>
  );
}

export function Empty({ text }: { text: string }) {
  return (
    <div className="grid place-items-center rounded-2xl border border-dashed border-[var(--vd-hairline)] p-6 text-xs text-[var(--vd-muted)]">
      {text}
    </div>
  );
}

export function SearchInput({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  return (
    <div className="relative">
      <MagnifyingGlass
        size={14}
        className="pointer-events-none absolute left-2.5 top-1/2 -translate-y-1/2 text-[var(--vd-muted)]"
      />
      <input
        value={value}
        onChange={(event) => onChange(event.target.value)}
        className="w-full pl-7"
        placeholder="Buscar…"
      />
    </div>
  );
}
