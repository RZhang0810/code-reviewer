# Parses PowerShell files and writes their syntax errors as JSON. The files are read as text and never executed.
#
# The caller must leave out files with 'using module', 'using assembly' or Import-DscResource, because the PowerShell
# parser looks up and loads modules for them. ParseInput without a file name also keeps relative lookups away from the
# repository.
param(
    [Parameter(Mandatory)] [string] $ManifestPath,
    [Parameter(Mandatory)] [string] $ResultPath,
    [Parameter(Mandatory)] [int] $MaxErrorsPerFile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# These depend on the types loaded in this process and not on the syntax of the file.
$typeLookupErrors = @('TypeNotFound', 'CustomAttributeTypeNotFound')
$maxMessageLength = 500

function Add-SyntaxError {
    param($Results, [int] $Id, [int] $Line, [string] $ErrorId, [string] $Message)

    if ($Message.Length -gt $maxMessageLength) {
        $Message = $Message.Substring(0, $maxMessageLength)
    }

    $Results.Add([pscustomobject]@{ id = $Id; line = $Line; errorId = $ErrorId; message = $Message })
}

$results = [System.Collections.Generic.List[object]]::new()
$manifest = ConvertFrom-Json -InputObject ([System.IO.File]::ReadAllText($ManifestPath))
foreach ($entry in @($manifest)) {
    $text = [System.IO.File]::ReadAllText($entry.path)
    $tokens = $null
    $parseErrors = $null
    try {
        $null = [System.Management.Automation.Language.Parser]::ParseInput($text, [ref] $tokens, [ref] $parseErrors)
    }
    catch {
        Add-SyntaxError $results $entry.id 1 'UnrecoverableParserError' 'PowerShell could not parse this file.'
        continue
    }

    $count = 0
    foreach ($parseError in $parseErrors) {
        if ($parseError.ErrorId -in $typeLookupErrors) {
            continue
        }

        if ($count -ge $MaxErrorsPerFile) {
            break
        }

        Add-SyntaxError $results $entry.id $parseError.Extent.StartLineNumber $parseError.ErrorId $parseError.Message
        $count++
    }
}

[System.IO.File]::WriteAllText($ResultPath, (ConvertTo-Json -InputObject $results -Depth 3 -Compress))
