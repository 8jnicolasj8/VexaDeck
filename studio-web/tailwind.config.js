/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    extend: {
      colors: {
        app: 'var(--vd-bg)',
        panel: 'var(--vd-surface-1)',
        raised: 'var(--vd-surface-2)',
        elevated: 'var(--vd-surface-3)',
        line: 'var(--vd-hairline)',
        ink: 'var(--vd-text)',
        ink2: 'var(--vd-text-2)',
        muted: 'var(--vd-muted)',
        accent: 'var(--accent)',
        ok: 'var(--vd-ok)',
        warn: 'var(--vd-warn)',
        danger: 'var(--vd-danger)',
        info: 'var(--vd-info)',
        onaccent: 'var(--vd-on-accent)',
      },
      fontFamily: {
        sans: ['Geist', 'Segoe UI', 'system-ui', 'sans-serif'],
        mono: ['Geist Mono', 'Consolas', 'monospace'],
      },
      borderRadius: {
        key: '20px',
        card: '24px',
        panel: '28px',
      },
      spacing: {
        4.5: '1.125rem',
      },
      fontSize: {
        label: ['11px', { lineHeight: '14px', letterSpacing: '0.08em' }],
        metric: ['13px', { lineHeight: '16px' }],
      },
      transitionTimingFunction: {
        spring: 'cubic-bezier(0.22, 1, 0.36, 1)',
      },
    },
  },
  plugins: [],
};
