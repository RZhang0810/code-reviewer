namespace CodeReviewer.Diagnostics;

/// <summary>Reasons why the offline Linux container cannot build source that may be correct.</summary>
internal enum BuildLimit
{
    PathCase,
    MissingPackage,
    MissingSdk,
    SdkVersion,
    WindowsOnly,
    MissingWorkload,
    BuildStep,
    Network,
    Resources
}
