namespace CodeReviewer.Configuration;

public sealed class BuildSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Local image used for .NET builds. It is never pulled automatically.</summary>
    public string DotNetImage { get; set; } = "mcr.microsoft.com/dotnet/sdk:10.0";
    public string NuGetPackagesDirectory { get; set; } = @"%USERPROFILE%\.nuget\packages";
    public double Cpus { get; set; } = 4;
    public int MemoryMegabytes { get; set; } = 6144;

    /// <summary>Also build the base commit to tell new diagnostics from old ones.</summary>
    public bool CompareBaseline { get; set; } = true;
}
