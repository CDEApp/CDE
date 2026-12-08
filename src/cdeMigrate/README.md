# cde-migrate

Converts legacy MessagePack `.cde` catalogs to the columnar `.cdex` format. One-way, offline.

**This tool is frozen.** It only reads the old `.cde` format. It must not gain features, and nothing else may depend on it.
Delete the whole `src/cdeMigrate` and `src/cdeMigrateTest` folders (and their `cde.slnx` entries) when `.cde` support ends.
See issue #234.

## Use

```
cde-migrate [path] [--dry-run] [--json]
```

- `path` is a `.cde` file, or a folder. With no path, the current folder and one folder below it are searched.
- `--dry-run` loads and checks each catalog and reports what would happen. It writes and renames nothing.
- `--json` prints one JSON line per catalog and a final `summary` line, so another program can follow progress.
- The exit code is 0 when no catalog failed, 1 when any failed, 2 for a bad command line or a path that does not exist, and 130 when cancelled.

Each catalog is written as `<name>.cdex` beside the source (through `<name>.cdex.tmp`, renamed without overwriting), then the
source is renamed to `<name>.cde.migrated`. A `.cde` that already has a `.cdex` is skipped. A bad catalog is reported and
never stops the run. A cancel leaves no partial file. Hashes in a `.cde` are not carried over (issue #222); run `cde hash`
on the new catalog.

JSON lines:

```
{"type":"catalog","source":"D:\\cat\\one.cde","target":"D:\\cat\\one.cdex","outcome":"migrated","entries":10,"sourceBytes":381,"targetBytes":825}
{"type":"summary","dryRun":false,"total":1,"migrated":1,"migratedNotRenamed":0,"wouldMigrate":0,"skipped":0,"failed":0}
```

`outcome` is one of `migrated`, `migrated-not-renamed`, `skipped`, `failed` or, for a dry run, `would-migrate`. `message` is
present when there is something to say, and `targetBytes` when a `.cdex` was written. A bad command line prints
`{"type":"error","message":"..."}`.

## How it is built

- `LegacyEntries.cs` holds frozen copies of the serialization layout of `RootEntry`, `DirEntry` and `Hash16` as the last build that wrote `.cde` files.
  The MessagePack keys are the file format. Do not renumber them.
- `LegacyCatalogReader.cs` reads a `.cde`, clears the hash bits and builds the scan tree that `cdeLib` writes a `.cdex` from.
- `CatalogMigrator.cs` is the port of `cdeLib`'s `CatalogMigrator`. The dependency points one way: this tool uses `cdeLib` to
  write the `.cdex`, and `cdeLib` does not know about it.
- Tests are in `src/cdeMigrateTest`. They migrate every file in `src/testdata/legacy` and expect the checked-in reference `.cdex` byte for byte.
