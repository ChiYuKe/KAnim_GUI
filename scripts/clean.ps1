[CmdletBinding(SupportsShouldProcess = $true)]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$repositoryPrefix = $repositoryRoot + [IO.Path]::DirectorySeparatorChar
$targets = @()
$projectDirectories = @(
    'KAnimGui', 'KAnimGui.Application', 'KAnimGui.Core', 'KAnimGui.Infrastructure',
    'KAnimGui.Mcp', 'KAnimGui.Tests', 'Studio', 'Studio.Tests'
)

foreach ($name in $projectDirectories) {
    $directory = Get-Item -LiteralPath (Join-Path $repositoryRoot $name) -Force -ErrorAction SilentlyContinue
    if (!$directory -or !$directory.PSIsContainer) { continue }
    if ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint) {
        Write-Warning "Skipping linked project directory: $($directory.FullName)"
        continue
    }
    $intermediate = Join-Path $directory.FullName 'obj'
    if (Test-Path -LiteralPath $intermediate -PathType Container) {
        $targets += Get-Item -LiteralPath $intermediate -Force
    }

    # These are legacy copies produced by project-relative output paths.
    $artifacts = Join-Path $directory.FullName 'artifacts'
    if (Test-Path -LiteralPath $artifacts -PathType Container) {
        foreach ($output in Get-ChildItem -LiteralPath $artifacts -Directory -Force) {
            if ($output.Name -in @('mcp-inspect-bin', 'release-mcp-bin', 'release-publish-bin', 'release-test-bin')) {
                $targets += $output
            }
        }
    }
}

$ui = Join-Path $repositoryRoot 'Studio/ui'
if (Test-Path -LiteralPath $ui -PathType Container) {
    $targets += Get-ChildItem -LiteralPath $ui -Directory -Force -Filter '.check-*'
}

$trackedFiles = @(& git -C $repositoryRoot ls-files)
if ($LASTEXITCODE -ne 0) { throw 'Unable to check tracked files. Cleanup cancelled.' }

$removedBytes = 0L
$removedCount = 0
foreach ($target in $targets) {
    $resolved = (Resolve-Path -LiteralPath $target.FullName).Path
    if (!$resolved.StartsWith($repositoryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Cleanup target is outside the repository: $resolved"
    }
    $relative = $resolved.Substring($repositoryPrefix.Length).Replace('\', '/')
    if (@($trackedFiles | Where-Object { $_ -eq $relative -or $_.StartsWith($relative + '/', [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0) {
        throw "Cleanup target contains tracked files: $resolved"
    }
    $items = @(Get-ChildItem -LiteralPath $resolved -Force -Recurse)
    if (($target.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        @($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) {
        Write-Warning "Skipping a directory containing links: $resolved"
        continue
    }
    if (@($items | Where-Object { $_.PSIsContainer -and $_.Name -eq 'Workspace' }).Count -gt 0) {
        Write-Warning "Skipping a directory containing workspace data: $resolved"
        continue
    }
    $bytes = ($items | Where-Object { !$_.PSIsContainer } | Measure-Object -Property Length -Sum).Sum
    if ($PSCmdlet.ShouldProcess($resolved, 'Remove regenerable build files')) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
        $removedBytes += $bytes
        $removedCount++
    }
}

Write-Output ('Removed {0} directories, reclaimed {1:N2} MiB.' -f $removedCount, ($removedBytes / 1MB))
