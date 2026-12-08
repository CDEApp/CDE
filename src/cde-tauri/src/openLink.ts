import { open } from "@tauri-apps/plugin-shell";

/**
 * Open `url` in the system browser, never in the webview. Resolves with a message when it could not be opened inside
 * Tauri, so the caller can show it; outside Tauri (plain browser dev) it falls back to a new tab and resolves null.
 */
export async function openLink(url: string, what: string): Promise<string | null> {
  try {
    await open(url);
    return null;
  } catch (err) {
    if (!("__TAURI_INTERNALS__" in window)) {
      window.open(url, "_blank", "noopener,noreferrer");
      return null;
    }
    console.error(`Failed to open the ${what} link`, err);
    return `Could not open the link: ${err instanceof Error ? err.message : String(err)}`;
  }
}
