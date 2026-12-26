namespace Terramap.Core.Model;

/// <summary>Information from the file system primary to TEdit's WorldHeaderInfo.LastSave.</summary>
public sealed record WorldSourceInfo(string? FilePath, long FileSizeBytes, DateTime? LastWriteTimeUtc);

