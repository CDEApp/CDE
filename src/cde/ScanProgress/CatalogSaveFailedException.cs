using System;
using System.IO;

namespace cde.ScanProgress;

public sealed class CatalogSaveFailedException(string message, Exception inner) : Exception(message, inner)
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);

    public static CatalogSaveFailedException For(string file, Exception ex)
    {
        var message = $"Could not save {file}: {ex.Message}";
        if (ex is UnauthorizedAccessException or IOException { HResult: SharingViolation or LockViolation })
            message += " If another program, such as cde-tauri or cdeWin, has this catalog loaded, close it there, " +
                       "or rescan the catalog from the app.";
        return new CatalogSaveFailedException(message, ex);
    }
}
