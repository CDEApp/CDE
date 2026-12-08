using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using cdeLib.Duplicates;
using cdeLib.Entities;
using cdeLib.Entities.Columnar;
using cdeLib.Infrastructure;
using cdeLib.Output;

namespace cdeLib.Hashing;

/// <summary>
/// <c>cde hash</c> over columnar catalogs (issue #40): hashes straight from the memory-mapped readers with
/// <see cref="Duplication.ApplyHash(IReadOnlyList{ColumnarCatalogReader}, HashSelection, CancellationToken)"/>, then
/// rewrites each catalog with its new hashes. No pointer tree is built. Each catalog is written beside itself and moved into place once its
/// mapping is released, so a failure part way never destroys a good catalog.
/// </summary>
public static class ColumnarCatalogHashing
{
    /// <param name="duplication">The hashing engine (its progress and status callbacks are used as set).</param>
    /// <param name="cdexFiles">The catalogs to hash; each is replaced by its hashed copy. A catalog that another program
    /// saved over during the run is not replaced, and fails as a save failure.</param>
    /// <param name="onSaving">Called with each catalog's path just before it is saved.</param>
    /// <param name="output">Receives a record for each file hashed in this run, with its new hash, once the catalog it is in
    /// has saved (#173); a catalog that fails to save writes none. Null writes none. Files whose usable hash was already in the catalog are not repeated.</param>
    /// <param name="selection">Which files to hash; null is <see cref="HashSelection.All"/>.</param>
    /// <param name="cancellationToken">Stops the run and throws <see cref="OperationCanceledException"/>, leaving every
    /// catalog as it was, when it is cancelled before all the catalogs are written beside themselves. Once they are,
    /// they are moved into place and the run is no longer cancellable.</param>
    /// <param name="replace">Puts a hashed copy (first argument) in place of its catalog (second argument), whose
    /// mapping this run has released. Null is <see cref="CatalogFile.Replace(string, string)"/>. A host that keeps the
    /// catalog mapped passes its own swap. An <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> from it fails
    /// that catalog only.</param>
    /// <returns>How many files of the saved catalogs got a new usable hash. A file that was partially hashed and then
    /// fully hashed counts once, unlike <see cref="Duplication.FilesHashed"/>, which counts hash reads.</returns>
    public static async Task<long> HashAndSave(Duplication duplication, IList<string> cdexFiles, Action<string> onSaving,
        IRecordWriter output = null, HashSelection selection = null, CancellationToken cancellationToken = default,
        Action<string, string> replace = null)
    {
        ArgumentNullException.ThrowIfNull(duplication);
        ArgumentNullException.ThrowIfNull(cdexFiles);
        replace ??= CatalogFile.Replace;

        var readers = new List<ColumnarCatalogReader>(cdexFiles.Count);
        long filesNewlyHashed = 0;
        try
        {
            foreach (var file in cdexFiles)
            {
                readers.Add(new ColumnarCatalogReader(file));
            }

            var updates = await duplication.ApplyHash(readers, selection, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // A catalog that fails to save does not stop the others: their hashes are expensive to redo.
            List<Exception> failures = null;
            var staged = new string[readers.Count];
            try
            {
                // Stage: every catalog is written beside itself first, so a cancel up to the moves changes nothing.
                for (var c = 0; c < readers.Count; c++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var file = cdexFiles[c];
                    onSaving?.Invoke(file);
                    var tempPath = CatalogFile.StagingPath(file);
                    try
                    {
                        ColumnarFormat.WriteWithHashes(readers[c], updates.For(c), file, tempPath);
                        staged[c] = tempPath;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        TryDelete(tempPath);
                        (failures ??= []).Add(ex);
                    }
                }

                // The last point a cancel is honoured: past it every staged catalog is moved into place.
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException)
            {
                foreach (var tempPath in staged)
                    if (tempPath != null) TryDelete(tempPath);
                throw;
            }

            for (var c = 0; c < readers.Count; c++)
            {
                if (staged[c] == null) continue;
                var file = cdexFiles[c];
                var saved = false;
                try
                {
                    // A save between this check and the replace is still lost; closing that needs a lock across programs.
                    if (!readers[c].IsUnchangedOnDisk())
                        throw new IOException($"{file} changed on disk while hashing; run cde hash again");
                    readers[c].Dispose(); // release the mapping so the file can be replaced
                    replace(staged[c], file);
                    saved = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    TryDelete(staged[c]);
                    (failures ??= []).Add(ex);
                }

                if (!saved) continue;
                filesNewlyHashed += CountUsable(updates.For(c));
                // Only a catalog that saved has its records written: a record says a hash is in the catalog.
                if (output != null) WriteHashed(output, file, updates.For(c));
            }

            // The completed hashes are saved above even when a phase failed; now surface the failure.
            var phaseFailure = duplication.UnexpectedFailure;
            if (failures != null || phaseFailure != null)
            {
                var reasons = new List<string>();
                if (phaseFailure != null) reasons.Add($"unexpected error: {phaseFailure.Message}");
                if (failures != null)
                    reasons.Add(failures.Count == 1
                        ? $"failed to save a hashed catalog: {failures[0].Message}"
                        : $"failed to save {failures.Count} hashed catalogs");
                var all = new List<Exception>();
                if (phaseFailure != null) all.Add(phaseFailure);
                if (failures != null) all.AddRange(failures);
                throw new HashFailedException(
                    HashFailedException.Summarize(duplication.FilesHashed, duplication.FilesFailed,
                        string.Join("; ", reasons)),
                    all.Count == 1 ? all[0] : new AggregateException(all), filesNewlyHashed, duplication.FilesFailed);
            }

            return filesNewlyHashed;
        }
        finally
        {
            foreach (var reader in readers)
            {
                reader.Dispose();
            }
        }
    }

    /// <summary>
    /// What a hash run with <paramref name="selection"/> would read in its first pass, without reading any file. It
    /// selects the files exactly as <see cref="HashAndSave"/> does. The full-hash pass reads more for possible duplicates.
    /// </summary>
    public static HashPreview Preview(IReadOnlyList<ColumnarCatalogReader> readers, HashSelection selection,
        CancellationToken cancellationToken = default)
    {
        selection ??= HashSelection.All;
        var candidates = HashCandidateSelection.Select(readers, selection, cancellationToken).Candidates;
        long files = 0, bytes = 0, alreadyHashed = 0;
        foreach (var c in candidates)
        {
            var isFull = (c.Flags & Flags.PartialHash) == 0;
            if (c.Flags.IsHashUsable() && (isFull || !selection.IncludeUniqueSizes))
            {
                alreadyHashed++;
                continue;
            }

            files++;
            bytes += c.Size;
        }

        return new HashPreview(files, bytes, alreadyHashed);
    }

    private static long CountUsable(ReadOnlySpan<EntryHashUpdate> updates)
    {
        long count = 0;
        foreach (var update in updates)
            if (update.Flags.IsHashUsable()) count++;
        return count;
    }

    // Streams one record per newly hashed file of a saved catalog, straight from the updates, so nothing is collected in
    // memory. The saved catalog has the same entries in the same order, so the update indexes address it too.
    private static void WriteHashed(IRecordWriter output, string file, ReadOnlySpan<EntryHashUpdate> updates)
    {
        using var saved = new ColumnarCatalogReader(file);
        foreach (var update in updates)
        {
            if (!update.Flags.IsHashUsable()) continue;
            EntryRecords.WriteHashed(output, file, saved, update.Index, update.Hash,
                (update.Flags & Flags.PartialHash) == Flags.PartialHash);
        }

        output.Flush();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: the failure being reported matters more than a stale temp file
        }
    }
}
