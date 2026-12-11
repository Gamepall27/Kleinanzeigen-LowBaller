import type { ReactNode } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import type { ThemeMode } from '../../shared/settings';
import styles from './styles.css?inline';

let sharedSheet: CSSStyleSheet | null | undefined;

function getSheet(): CSSStyleSheet | null {
  if (sharedSheet !== undefined) return sharedSheet;
  try {
    const sheet = new CSSStyleSheet();
    sheet.replaceSync(styles);
    sharedSheet = sheet;
  } catch {
    sharedSheet = null;
  }
  return sharedSheet;
}

export function isDark(theme: ThemeMode): boolean {
  if (theme === 'dark') return true;
  if (theme === 'light') return false;
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches;
}

export interface Mounted {
  host: HTMLElement;
  root: Root;
  container: HTMLElement;
}

/**
 * Renders React content inside a closed-style Shadow DOM, so page CSS cannot break the UI
 * and our CSS never touches the page. Only the host element is inserted into the page.
 */
export function mountInShadow(host: HTMLElement, content: ReactNode, theme: ThemeMode): Mounted {
  const shadow = host.attachShadow({ mode: 'open' });
  const sheet = getSheet();
  if (sheet) {
    shadow.adoptedStyleSheets = [sheet];
  } else {
    const style = document.createElement('style');
    style.textContent = styles;
    shadow.appendChild(style);
  }

  const container = document.createElement('div');
  container.className = isDark(theme) ? 'dark' : '';
  shadow.appendChild(container);

  const root = createRoot(container);
  root.render(content);
  return { host, root, container };
}

export function applyTheme(mounted: Mounted, theme: ThemeMode): void {
  mounted.container.className = isDark(theme) ? 'dark' : '';
}
