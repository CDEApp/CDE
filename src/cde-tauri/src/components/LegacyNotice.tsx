import { useState } from "react";
import { legacyNoticeText, MIGRATE_DOCS_URL, migrateCommand, migrateFolder } from "../legacyNotice";
import { openLink } from "../openLink";

interface Props {
  /** Full paths of the legacy .cde files the last load found (from /catalogs). */
  legacy: readonly string[];
  /** The folder catalogs were loaded from. */
  catalogDir: string | null;
}

/** The legacy .cde files are not loaded: say so, with the cde-migrate command to copy and a link to the docs. */
export function LegacyNotice({ legacy, catalogDir }: Props) {
  const [dismissedFor, setDismissedFor] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  const [linkError, setLinkError] = useState<string | null>(null);

  const text = legacyNoticeText(legacy.length);
  const folder = migrateFolder(legacy, catalogDir);
  // A new list of files (after a reload) shows the notice again.
  const key = legacy.join("\n");
  if (!text || !folder || dismissedFor === key) return null;
  const command = migrateCommand(folder);

  const copy = () => {
    navigator.clipboard.writeText(command).then(
      () => setCopied(true),
      () => setCopied(false),
    );
  };

  const openDocs = (e: React.MouseEvent) => {
    e.preventDefault();
    void openLink(MIGRATE_DOCS_URL, "migration docs").then(setLinkError);
  };

  return (
    <div className="stale-banner legacy-notice" role="status">
      <span>{text}</span>
      <code title="Run this in a terminal">{command}</code>
      <button onClick={copy} title="Copy the command to the clipboard">
        {copied ? "Copied" : "Copy"}
      </button>
      <a href={MIGRATE_DOCS_URL} onClick={openDocs}>
        Docs
      </a>
      {linkError && <span role="alert">{linkError}</span>}
      <button onClick={() => setDismissedFor(key)} title="Hide this notice">
        Dismiss
      </button>
    </div>
  );
}
