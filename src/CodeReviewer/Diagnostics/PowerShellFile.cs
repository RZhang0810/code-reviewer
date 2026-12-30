namespace CodeReviewer.Diagnostics;

/// <summary>
/// One file to parse. The ID links the results of the parser script back to the changed file. The path is
/// repository-relative before the safety check and a full path of the exported copy afterwards.
/// </summary>
internal sealed record PowerShellFile(int Id, string Path);
