import { CatalogsResponse } from "../api/types";
import { mb } from "../format";
import { staleNotice } from "../freshness";
import { type ResultsSummary, summaryText } from "../selectionSummary";

interface Props {
  catalogs: CatalogsResponse | null;
  resultCount: number;
  /** The selected rows, or all results when none are selected; null before any results. */
  summary?: ResultsSummary | null;
  searchTiming: string;
  /** Queued and running jobs; the count links to the Jobs tab, where they can be cancelled. */
  activeJobCount?: number;
  onShowJobs?: () => void;
  /** Catalogs older than the stale threshold; 0 hides the notice. */
  staleCount?: number;
  staleAfterDays?: number;
  onRescanStale?: () => void;
}

/** Status bar parity: results, entries loaded, catalogs loaded, memory, timing; plus background job progress. */
export function StatusBar({
  catalogs,
  resultCount,
  summary = null,
  searchTiming,
  activeJobCount = 0,
  onShowJobs,
  staleCount = 0,
  staleAfterDays = 0,
  onRescanStale,
}: Props) {
  const staleText = staleNotice(staleCount, staleAfterDays);
  return (
    <div className="statusbar">
      <span>Results: {resultCount.toLocaleString()}</span>
      {summary && summary.count > 0 && (
        <span title="Folder sizes are not added to the total, since a folder size already contains its files.">
          {summaryText(summary)}
        </span>
      )}
      <span>Entries loaded: {(catalogs?.totalEntries ?? 0).toLocaleString()}</span>
      <span>Catalogs loaded: {catalogs?.catalogsLoaded ?? 0}</span>
      <span>Memory: {catalogs ? mb(catalogs.memoryBytes) : "-"}</span>
      <span>{searchTiming}</span>
      {staleText && (
        <span className="rescan-status">
          {staleText}
          <button onClick={() => onRescanStale?.()} title="Rescan every catalog older than the stale threshold, in the background">
            Rescan stale
          </button>
        </span>
      )}
      {activeJobCount > 0 && (
        <span className="rescan-status">
          <span>Jobs running</span>
          <button className="link" onClick={() => onShowJobs?.()} title="Show the Jobs tab">
            {activeJobCount}
          </button>
        </span>
      )}
    </div>
  );
}
