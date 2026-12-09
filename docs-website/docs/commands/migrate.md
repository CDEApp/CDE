---
sidebar_position: 7
title: cde-migrate
---

# cde-migrate

`.cdex` is the only catalog format that cde, cdeWin and cde-tauri read. Older versions wrote `.cde` catalogs. No app opens a `.cde` file any more. The separate `cde-migrate` tool converts them. The conversion is one-way.

```text
cde-migrate [path] [--dry-run] [--json]
cde migrate [path] [--dry-run] [--json]
```

`cde migrate` starts `cde-migrate` from the folder of `cde` and passes its arguments through. Both forms give the same output and exit code. If `cde-migrate` is not beside `cde`, `cde migrate` prints where it looked and exits 1.

| Argument | Description |
| -------- | ----------- |
| `path` | Optional. One `.cde` file, or a folder to search. If you leave it out, `cde-migrate` converts every `.cde` in the current directory and one directory below. |
| `--dry-run` | Load and check each catalog, and report what would happen. Nothing is written or renamed. |
| `--json` | Print one JSON line per catalog, then a `summary` line. |
| `--help`, `--version` | Show the usage or the version. |

```batch
cde-migrate C-V3Win7-C__users.cde
cde-migrate D:\catalogs --dry-run
cde-migrate
```

## What happens to each file

1. `cde-migrate` writes a `.cdex` file beside the source, with the same base name.
2. It renames the source to `.cde.migrated`, for example `C-V3Win7-C__users.cde.migrated`, so it is not found as a catalog again.

Nothing is deleted.

- A `.cde` that already has a `.cdex` of the same base name is **skipped**. An existing `.cdex` may have newer hashes, so it is never overwritten.
- An existing `.cde.migrated` is never overwritten.
- If the source cannot be renamed, the `.cdex` is kept and a warning is printed.
- A catalog that cannot be loaded is reported. It does not stop the run.
- Hashes in a `.cde` are not carried over. Run [`cde hash`](hash.md) on the new catalog.
- Ctrl-C leaves no partial file behind.

For each file, `cde-migrate` prints the source and destination names, their sizes in bytes and the entry count. At the end it prints how many catalogs it migrated.

## Exit codes

| Code | Meaning |
| ---- | ------- |
| 0 | No catalog failed. |
| 1 | At least one catalog failed. |
| 2 | A bad command line, or a path that does not exist. |
| 130 | Cancelled. |

## JSON output

With `--json`, each catalog line has an `outcome` of `migrated`, `migrated-not-renamed`, `skipped`, `failed` or, for a dry run, `would-migrate`.

```json
{"type":"catalog","source":"D:\\cat\\one.cde","target":"D:\\cat\\one.cdex","outcome":"migrated","entries":10,"sourceBytes":381,"targetBytes":825}
{"type":"summary","dryRun":false,"total":1,"migrated":1,"migratedNotRenamed":0,"wouldMigrate":0,"skipped":0,"failed":0}
```

## Where to get it

The `cde` archive of every release holds `cde-migrate` (`cde-migrate.exe` on Windows) beside `cde`. Each release also has `cde-migrate-<version>-win-x64.zip` and `cde-migrate-<version>-linux-x64.tar.gz`, each with a `.sha256` file. Use these on a machine that has only old catalogs. The `cdewin` and `cde-tauri` folders do not hold it.

## What the apps show for a `.cde` file

The apps look for `.cde` files by name and never read them.

- `cde` prints `N legacy .cde catalogs found; run cde-migrate to convert them` on stderr. When the folder has no `.cdex` at all, the command then exits 1.
- cdeWin shows a message with the `cde-migrate "<folder>"` command.
- cde-tauri shows a notice with the command to copy and a link to this page.

After you convert, reload the catalogs in the app.

:::note Older versions
Versions of cde and cdeWin before this change read `.cde` files and cannot read `.cdex`. Their last releases are 2.5.1 (stable) and 2.6.0-rc.1. To use a migrated catalog with one of them, rename its `.cde.migrated` file back to `.cde`.
:::
