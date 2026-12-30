#!/bin/sh
# Compiles a merge request inside the throwaway build container. It unpacks the read-only source into writable memory,
# restores packages only from the read-only cache and never runs tests or the built programs.
#
# Argument: the number of parallel MSBuild nodes.
# Exit codes: 0 built, 12 restore or compilation failed, 20 source transfer failed, 21 no usable SDK.
set -u
umask 077
exec 2>&1
echo 'code-reviewer:started'

nodes="$1"
source_root=/work/source
nuget_config=/input/NuGet.config

export HOME=/work/home
export TMPDIR=/tmp
export NUGET_PACKAGES=/nuget-cache
export DOTNET_CLI_HOME="$HOME"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_CLI_UI_LANGUAGE=en
export DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1
export DOTNET_NOLOGO=1
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false
export DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false
export MSBUILDDISABLENODEREUSE=1
export MSBUILDTERMINALLOGGER=off
# Projects that need an app host (including xUnit v3) can override this default.
export UseAppHost=false

mkdir -p "$source_root" "$HOME/.nuget/NuGet" || exit 20
if [ -f /input/source.tar ]; then
    tar -xmf /input/source.tar -C "$source_root" || exit 20
else
    cp -R /source/. "$source_root/" || exit 20
fi
echo 'code-reviewer:source-ready'

# MSBuild SDK resolution ignores RestoreConfigFile and reads the usual config files, so the repository's own feeds are
# replaced in the copy as well.
cp "$nuget_config" "$HOME/.nuget/NuGet/NuGet.Config" || exit 20
find "$source_root" -type f -iname nuget.config -exec cp "$nuget_config" {} \;

cd "$source_root" || exit 20

# This fails when global.json asks for an SDK that the image does not have.
dotnet --version || exit 21

# Package props can enable an app host only after restore. The image's host suffices because we never run the output.
if dotnet_path=$(readlink -f "$(command -v dotnet)" 2>/dev/null); then
    dotnet_root=${dotnet_path%/*}
    for host in "$dotnet_root"/packs/Microsoft.NETCore.App.Host.*/*/runtimes/*/native/apphost; do
        if [ -f "$host" ]; then
            export AppHostSourcePath="$host"
        fi
    done
fi

# ContinuousIntegrationBuild stays off because the exported source has no Git metadata for deterministic paths.
# Avoid downloading unrelated targeting packs, especially Windows Desktop for non-desktop projects.
# -restore runs before Build, with a fresh evaluation after restore. MSBuild skips compilation if restore fails.
echo 'code-reviewer:building'
failure=0
while IFS= read -r target; do
    dotnet msbuild "$source_root/$target" -restore -target:Build \
        -nologo \
        -noAutoResponse \
        -nodeReuse:false \
        "-maxcpucount:$nodes" \
        -verbosity:quiet \
        "-consoleLoggerParameters:NoSummary;ForceNoAlign;DisableConsoleColor" \
        "-property:RestoreConfigFile=$nuget_config" \
        -property:NuGetAudit=false \
        -property:ContinuousIntegrationBuild=false \
        -property:EnableSourceControlManagerQueries=false \
        -property:EnableWindowsTargeting=true \
        -property:DisableTransitiveFrameworkReferenceDownloads=true \
        -property:GenerateFullPaths=true \
        -property:UseSharedCompilation=false \
        -property:SelfContained=false \
        -property:PublishReadyToRun=false \
        < /dev/null || failure=12
done < /input/targets.txt
echo 'code-reviewer:finished'
exit "$failure"
