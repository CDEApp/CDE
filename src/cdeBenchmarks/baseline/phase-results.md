# Phase Results vs Baseline

> **Historical (issue #234).** This note describes the legacy `.cde` tree format and its MessagePack and FlatSharp readers, which no longer exist in the code. The commands and figures are kept as a record and do not reproduce.

Tracks the measured delta of each optimization phase against the committed Phase 0 baseline
(`footprint-baseline.csv`, `search-baseline.md`). Same fixture, same harness, every phase.

---

## Phase 1 — free non-breaking wins (no format change)

**Changes shipped**
- **S3** — `FindService` (the CLI `cde find` path) now runs the synchronous `FindOptions.Find`
  instead of the work-stealing `FindAsync`. The async path ran every entry through an
  `async Task<bool>` state machine plus `Task.Yield()`/`Task.Delay(0)` every 500/2000 entries.
  (`src/cdeLib/FindService.cs`)
- **R1a** — `FileEntryCount` / `DirEntryCount` changed `long → uint` on `DirEntry`, `RootEntry`,
  `ICommonEntry`. Values were already `(uint)`-truncated at assignment, so semantics are
  unchanged; in-memory only, no catalog format impact.

**Re-sequenced (not done in Phase 1)**
- **S1** (path-build allocation, the ~973 MB below) → moved to **Phase 2**, where carrying the
  running path down the traversal stack makes it allocation-free without duplicated work.
- **S2** (`SearchValues` name prefilter) → dropped as low value: name search is already ~35 ms,
  and its remaining 52 MB is the `DirEntry.Path` getter re-joining the split extension, which a
  prefilter would not remove.

### Search (1,000,000-entry fixture)

| Query | Baseline (async) | Phase 1 (sync) | Speedup |
|-------|-----------------:|---------------:|--------:|
| substring, name, no match | 1746 ms | **36.3 ms** | 48× |
| substring, name, ~8% (.txt) | 1722 ms | **35.4 ms** | 49× |
| substring, path, no match | 1755 ms | **235.6 ms** | 7.4× |
| substring, path, ~8% (.txt) | 1774 ms | **243.0 ms** | 7.3× |
| regex, name, no match | 1817 ms | **59.6 ms** | 30× |
| regex, path, ~8% (`\.txt$`) | 1828 ms | **253.1 ms** | 7.2× |

Allocation is unchanged by Phase 1 (name 52.7 MB, path 972.7 MB) — that is S1, targeted in Phase 2.
The retained `LEGACY-async*` benchmarks still measure ~1710–1764 ms, confirming the old path.

### Footprint (retained managed heap)

| Entries | Hashes | Baseline B/entry | Phase 1 B/entry | Saved |
|--------:|:------:|-----------------:|----------------:|------:|
| 1,000,000 | no | 211.94 | **203.94** | 8.00 B/entry |

Exactly the predicted 8 bytes/entry (two `long`→`uint`). At 1M entries: 202.1 MB → 194.5 MB managed.

### Correctness
- `cdeLibTest`: 126 passed, 0 failed (7 skipped).
- Full solution (`cde.slnx`) builds clean.
- Note: `cdeLibSpec` / `cdeLibSpec2` are legacy `net48` projects incompatible with the `net10`
  library and do not restore — pre-existing, unrelated to this work, not in the solution.

---

## Phase 2 — allocation-free path search (S1), no format change

**Changes shipped**
- Reimplemented `EntryHelper.MakeFullPath` as a single pass that walks the `ParentCommonEntry`
  chain into the shared `StringBuilder`, instead of the old recursion that allocated a fresh
  full-path string at every ancestor level. All path-building callers (find, dupes, GUI, dump)
  benefit. (`src/cdeLib/Entities/EntryHelper.cs`)
- Added `EntryHelper.FullPathContains` — builds the path into a pooled `char[]` and matches over a
  `Span<char>` (`MemoryExtensions.Contains`), allocating no result string. Wired into the find
  substring path matcher. (`src/cdeLib/Entities/EntryHelper.cs`, `src/cdeLib/FindOptions.cs`)

**Re-sequencing note:** the original Phase 2 also dropped `ParentCommonEntry` (~8 B/entry). Code
evidence shows `.FullPath` / `GetListFromRoot` are called only on **directories** or via
`PairDirEntry` (which carries an explicit parent) — files never need a standalone parent pointer.
The cdeWin GUI depends heavily on directory parent pointers, so removing the field from *all*
entries is a large, risky GUI refactor for the same 8 B that R1a already delivered safely. The
parent pointer can only be reclaimed from **files**, which requires the file/dir type split — so
`ParentCommonEntry` removal folds into **Phase 3**, validated by the split.

### Search (1,000,000-entry fixture) — cumulative

| Query | Baseline | Phase 1 | Phase 2 | Alloc (base → P2) |
|-------|---------:|--------:|--------:|------------------:|
| substring, path, no match | 1755 ms | 236 ms | **101.6 ms** | 978.7 MB → **52.7 MB** |
| substring, path, ~8% (.txt) | 1774 ms | 243 ms | **96.4 ms** | 978.7 MB → **52.7 MB** |
| regex, path, ~8% (`\.txt$`) | 1828 ms | 253 ms | **136 ms** | 1349 MB → **265 MB** |

Path-search allocation cut ~94.6% (residual 52.7 MB is the per-file `DirEntry.Path` extension
rejoin, same as name search). Name-search numbers are unchanged from Phase 1.

### Correctness
- `cdeLibTest`: 126 passed (incl. all `EntryHelper` / `GetListFromRoot` / `RootEntry` path tests
  that assert exact path strings — confirms the single-pass build is identical).
- Full solution builds clean.

---

## Phase 3 — lean files via `ExtraData` side-object (no format change)

**Change shipped**
- `DirEntry` moves its directory-only fields (`Children` + the two summary counts) into a
  lazily-allocated private `ExtraData` object, allocated only for directories. A file — the vast
  majority of entries — now carries a single 8-byte `_extra` reference (null) instead of an
  always-null `Children` ref plus two count fields. `Hash` deliberately stays **inline** (moving it
  off-entry forces every hashed file to allocate an `ExtraData` whose header costs more than the
  16-byte `Hash16`, a net regression for hashed catalogs — measured at +16 B/entry). No catalog
  format change: `Children` keeps Key 3 via the property; counts are `[IgnoreMember]`.
  (`src/cdeLib/Entities/DirEntry.cs`)

### Footprint (retained managed heap, 1M fixture, ~10:1 file:dir)

| Catalog | Phase 1 (post-R1a) | Phase 3 | Saved |
|---------|-------------------:|--------:|------:|
| no hashes | 203.94 | **198.85** | 5.09 B/entry |
| hashed | (≈209 post-R1a) | **203.98** | no regression |

Round-trip verified: the serialized `.cde` is **byte-identical** to the baseline (36,668,199 bytes),
confirming the format is unchanged. Find shows no CPU regression (name 36.7 ms, path 95.0 ms).

### Honest accounting of the win vs the planned split
The original Phase 3 was a polymorphic file/dir type split + hash side-table (format bump). The
`ExtraData` approach delivers the same *memory outcome direction* (lean files) **safely and with no
format change**, but a side-object has two costs a true type split avoids: every file still keeps an
8-byte `_extra` reference, and every directory pays a 16-byte object header. At this fixture's 10:1
ratio that nets ~5 B/entry; at a real drive's ~6:1 (per the project's own notes) it is smaller still.

The full polymorphic split (files as a lean type with no dir fields and no per-file ref; directories
with the fields inline and no extra object) would save ~3× more, but requires making `DirEntry` an
abstract MessagePack-union root, changing `IList<DirEntry>` throughout lib + GUI + web + tests,
rewriting ~40 construction sites, a `.cde` format bump with migration, and FlatSharp/protobuf union
handling — a large change whose WinForms GUI behavior cannot be runtime-validated in this
environment (only via presenter unit tests). Left as an explicit, opt-in follow-up.

### Correctness
- `cdeLibTest`: 126 passed; `cdeWinTest` (GUI presenter): 32 passed.
- Round-trip byte-identical; no find CPU regression.
