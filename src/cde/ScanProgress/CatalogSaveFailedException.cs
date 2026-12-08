using System;

namespace cde.ScanProgress;

public sealed class CatalogSaveFailedException(string message, Exception inner) : Exception(message, inner);
