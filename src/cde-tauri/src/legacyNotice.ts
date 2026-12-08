// Legacy .cde catalogs: the app never reads them. The sidecar lists their paths and this module words the notice that
// tells the user to convert them with cde-migrate. No React, no network: unit-tested in legacyNotice.test.ts.

import { REPO_URL } from "./buildInfo";

/** The Readme section on converting legacy catalogs. tauri.conf.json's shell scope allows exactly this link. */
export const MIGRATE_DOCS_URL = `${REPO_URL}#cde-migrate`;

/** The folder part of a path, for either separator. */
function dirName(path: string): string {
  const cut = Math.max(path.lastIndexOf("\\"), path.lastIndexOf("/"));
  return cut > 0 ? path.slice(0, cut) : path;
}

/**
 * The folder to give cde-migrate: the folder the catalogs were loaded from (it converts that folder and one level
 * down, as the load looked there), else the folder of the first legacy file.
 */
export function migrateFolder(legacy: readonly string[], catalogDir: string | null): string | null {
  if (catalogDir) return catalogDir;
  return legacy.length > 0 ? dirName(legacy[0]) : null;
}

/** The command to copy. */
export function migrateCommand(folder: string): string {
  return `cde-migrate "${folder}"`;
}

/** The notice's sentence, or null when there are no legacy files. */
export function legacyNoticeText(count: number): string | null {
  if (count <= 0) return null;
  const them = count === 1 ? "it" : "them";
  return `${count.toLocaleString("en-US")} legacy .cde ${count === 1 ? "catalog" : "catalogs"} not loaded. Convert ${them} to .cdex with cde-migrate, then reload:`;
}
