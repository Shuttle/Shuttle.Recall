#Requires -Version 7.4

# Previews the GitHub release for the current version; creates it when -Publish is specified.
param(
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$OutputEncoding = [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$repository = 'Shuttle/Shuttle.Recall'
$branch = 'master'
$projects = 'Shuttle.Recall.SqlServer.Storage.Database', 'Shuttle.Recall.SqlServer.EventProcessing.Database'
$runtimes = 'win-x64', 'linux-x64'
$outputPath = 'Shuttle.Recall/bin/github-release'

Set-Location (Resolve-Path "$PSScriptRoot/../../..")

git fetch --quiet --tags origin

# Version
$versions = @(git ls-files '*.csproj' |
    ForEach-Object { ([xml](Get-Content -Raw $_)).SelectNodes('/Project/PropertyGroup/Version') } |
    ForEach-Object { $_.InnerText.Trim() } |
    Sort-Object -Unique)

if ($versions.Count -ne 1) {
    throw "Exactly one version is expected across the project files; found: $($versions -join ', ')."
}

$version = $versions[0]

if ($version -notmatch '^\d+\.\d+\.\d+(?<prerelease>-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "Version '$version' is not a valid semantic version."
}

$isPrerelease = [bool]$Matches['prerelease']
$tag = "v$version"

# Repository state
$currentBranch = git branch --show-current

if ($currentBranch -ne $branch) {
    throw "The current branch is '$currentBranch' but releases are created from '$branch'."
}

# Untracked files matter as they would be compiled into the executables; the skills are never compiled.
if (git status --porcelain -- . ':(exclude).claude') {
    throw 'There are uncommitted changes or untracked files.'
}

$commit = git rev-parse HEAD

if ($commit -ne (git rev-parse "origin/$branch")) {
    throw "HEAD differs from 'origin/$branch'."
}

$releases = @(gh release list --repo $repository --limit 1000 --json 'tagName,isDraft' | ConvertFrom-Json)

if ($releases.tagName -contains $tag) {
    throw "A release (or draft) for '$tag' already exists."
}

if ((git tag --list $tag) -and (git rev-parse "$tag^{commit}") -ne $commit) {
    throw "Tag '$tag' already exists on a different commit."
}

# Executables
$outputPath = Join-Path $PWD $outputPath
$manifestPath = Join-Path $outputPath 'manifest.json'
$assets = @()

# Publish the previewed executables when they were built from this commit and have not changed since; otherwise build.
if ($Publish -and (Test-Path $manifestPath)) {
    $manifest = Get-Content -Raw $manifestPath | ConvertFrom-Json

    $changed = $manifest.Assets | Where-Object {
        -not (Test-Path $_.Path) -or "sha256:$((Get-FileHash $_.Path -Algorithm SHA256).Hash.ToLowerInvariant())" -ne $_.Digest
    }

    if ($manifest.Commit -eq $commit -and -not $changed) {
        $assets = @($manifest.Assets)
    }
}

if (-not $assets) {
    if (Test-Path $outputPath) {
        Remove-Item $outputPath -Recurse -Force
    }

    New-Item $outputPath -ItemType Directory | Out-Null

    $targets = foreach ($project in $projects) {
        foreach ($runtime in $runtimes) {
            [pscustomobject]@{ Project = $project; Runtime = $runtime }
        }
    }

    # Each build has its own artifacts folder, so the parallel builds do not share any intermediate files.
    $assets = @($targets | ForEach-Object -Parallel {
            $name = "$($_.Project)-$($_.Runtime)"
            $extension = $_.Runtime -like 'win-*' ? '.exe' : ''
            $publishPath = Join-Path $using:outputPath "publish/$name"

            $output = dotnet publish "$($_.Project)/$($_.Project).csproj" -c Release -r $_.Runtime --self-contained true `
                --artifacts-path (Join-Path $using:outputPath "artifacts/$name") -o $publishPath --nologo -v quiet 2>&1

            if ($LASTEXITCODE -ne 0) {
                throw "Building '$name' failed:`n$($output -join "`n")"
            }

            $file = Move-Item (Join-Path $publishPath "$($_.Project)$extension") `
                (Join-Path $using:outputPath "$name$extension") -PassThru -ErrorAction Stop

            [pscustomobject]@{
                Name   = $file.Name
                Path   = $file.FullName
                Size   = $file.Length
                Digest = "sha256:$((Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant())"
            }
        } | Sort-Object Name)

    if ($assets.Count -ne $targets.Count) {
        throw "Expected $($targets.Count) executables but $($assets.Count) were built."
    }

    @{ Commit = $commit; Assets = $assets } | ConvertTo-Json | Set-Content $manifestPath
}

# Notes
$describeArguments = @('describe', '--tags', '--abbrev=0', '--match', 'v*', '--exclude', $tag)

if (-not $isPrerelease) {
    $describeArguments += '--exclude', '*-*'
}

$previousTag = git @describeArguments HEAD

$notes = (gh api --method POST "repos/$repository/releases/generate-notes" `
        -f "tag_name=$tag" -f "target_commitish=$commit" -f "previous_tag_name=$previousTag" |
    ConvertFrom-Json).body

if ($notes -notmatch "## What's Changed") {
    $commits = git log "$previousTag..HEAD" --no-merges --reverse '--format=* %s (%h)'
    $notes = (@("## What's Changed") + $commits + @('', $notes.Trim())) -join "`n"
}

Write-Output "Release:  $tag ($($isPrerelease ? 'pre-release' : 'latest'))"
Write-Output "Commit:   $commit"
Write-Output "Previous: $previousTag"
$assets | ForEach-Object { Write-Output "Asset:    $($_.Name) ($($_.Size) bytes, $($_.Digest))" }
Write-Output "`n$notes`n"

if (-not $Publish) {
    Write-Output 'Preview only; nothing was published.'
    return
}

# Publish
$notes | gh release create $tag @($assets.Path) `
    --repo $repository `
    --target $commit `
    --title $tag `
    --notes-file - `
    ($isPrerelease ? '--prerelease' : '--latest')

# Verify
$release = gh release view $tag --repo $repository --json 'url,isDraft,isPrerelease,assets' | ConvertFrom-Json
$tagCommit = gh api "repos/$repository/commits/$tag" --jq .sha

if ($release.isDraft -or $release.isPrerelease -ne $isPrerelease) {
    throw "Release '$tag' has unexpected flags: draft = $($release.isDraft), pre-release = $($release.isPrerelease)."
}

if ($tagCommit -ne $commit) {
    throw "Tag '$tag' is on commit '$tagCommit' rather than '$commit'."
}

if (-not $isPrerelease -and (gh api "repos/$repository/releases/latest" --jq .tag_name) -ne $tag) {
    throw "Release '$tag' is not marked as latest."
}

foreach ($asset in $assets) {
    $published = $release.assets | Where-Object name -EQ $asset.Name

    if (-not $published -or $published.digest -ne $asset.Digest) {
        throw "Asset '$($asset.Name)' is missing or its digest does not match the local file."
    }
}

Write-Output "Published and verified: $($release.url)"
