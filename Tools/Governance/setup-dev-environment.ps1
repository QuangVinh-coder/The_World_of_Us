<#
.SYNOPSIS
    Idempotent local development environment bootstrap and recovery script for GameProject3D.
.DESCRIPTION
    Purpose: Restores local-only Git settings, Git LFS filters, repository-tracked .githooks,
    and an unpopulated machine-local .agents/mcp_config.json file after cloning or switching PCs.
    Rationale: .git/config and .git/hooks are never cloned automatically by Git; running this
    script ensures Git LFS and pre-commit secret/LFS protections are active without touching
    global user/system configurations or overwriting existing local MCP configs.
    Consequence of skipping: Cloned environments would miss pre-commit secret gates, Windows
    long-path support, or workspace MCP config scaffolding.
#>

[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"

function Assert-CommandAvailable {
    param(
        [Parameter(Mandatory = $true)][string]$CommandName,
        [Parameter(Mandatory = $true)][string]$PurposeDescription
    )
    $resolved = Get-Command $CommandName -ErrorAction SilentlyContinue
    if (-not $resolved) {
        throw "Required prerequisite '$CommandName' ($PurposeDescription) was not found in PATH. Install it manually before continuing."
    }
    Write-Host "[OK] Prerequisite '$CommandName' found: $($resolved.Source)"
}

# 1. Verify required CLI tools without installing or altering system software.
Assert-CommandAvailable -CommandName "git" -PurposeDescription "Version control"
Assert-CommandAvailable -CommandName "node" -PurposeDescription "Staged pre-commit secret/LFS verifier and Unity MCP runtime"
Assert-CommandAvailable -CommandName "python" -PurposeDescription "Governance validation and economy simulation runtime"
Assert-CommandAvailable -CommandName "uv" -PurposeDescription "Isolated Python environment manager"

$lfsVersionOutput = & git lfs version 2>&1
if ($LASTEXITCODE -ne 0) {
    throw "Git LFS is not functional ('$lfsVersionOutput'). Install Git LFS 3.x manually before continuing."
}
Write-Host "[OK] Git LFS verified: $lfsVersionOutput"

# 2. Resolve and validate exact unified Repository / Workspace / Unity Root.
$scriptDirectory = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repositoryRootRaw = & git -C $scriptDirectory rev-parse --show-toplevel 2>&1
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($repositoryRootRaw)) {
    throw "Unable to locate Git repository root from '$scriptDirectory'."
}
$repositoryRoot = (Resolve-Path -LiteralPath $repositoryRootRaw.Trim()).Path

# Purpose: Validate tracked repository files that must exist in every clean Git clone,
# while checking Policy 6C local-only workstation governance files non-fatally.
# Rationale: Under Policy 6C, AGENTS.md, Contracts\mcp_config.template.json, and
# Contracts\mcp_suite_lock.json remain strictly local on disk and are excluded from GitHub;
# requiring them fatally would break clean clones on secondary machines or CI runners.
# Consequence of misconfiguration: Missing tracked markers indicate a corrupt or partial clone
# and must abort setup, whereas missing local-only markers simply log an informational notice.
$expectedMarkers = @(
    "ProjectSettings\ProjectVersion.txt",
    ".githooks\pre-commit",
    ".githooks\pre-push",
    "Tools\Governance\verify-staged-commit.mjs",
    "Contracts\art_bible.md",
    "Contracts\asset_contract.json"
)
foreach ($marker in $expectedMarkers) {
    $markerPath = Join-Path $repositoryRoot $marker
    if (-not (Test-Path -LiteralPath $markerPath)) {
        throw "Repository integrity check failed: required tracked file '$marker' is missing under '$repositoryRoot'."
    }
}
Write-Host "[OK] Unified Workspace, Unity & Git Root verified: $repositoryRoot"

$optionalLocalMarkers = @(
    "AGENTS.md",
    "Contracts\mcp_config.template.json",
    "Contracts\mcp_suite_lock.json"
)
foreach ($optionalMarker in $optionalLocalMarkers) {
    $optionalMarkerPath = Join-Path $repositoryRoot $optionalMarker
    if (Test-Path -LiteralPath $optionalMarkerPath) {
        Write-Host "[OK] Local-only Policy 6C governance file detected: $optionalMarker"
    } else {
        Write-Host "[INFO] Optional local-only Policy 6C file '$optionalMarker' is absent in this clone (expected on clean GitHub clones)."
    }
}

# 3. Configure Git LFS filters locally FIRST (--skip-repo updates .git/config filters cleanly
#    without conflicting with custom core.hooksPath), THEN bind core.hooksPath = .githooks.
& git -C $repositoryRoot lfs install --local --skip-repo | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Failed to configure local Git LFS clean/smudge filters."
}

& git -C $repositoryRoot config --local core.hooksPath ".githooks"
& git -C $repositoryRoot config --local core.longpaths "true"
& git -C $repositoryRoot config --local core.autocrlf "false"
Write-Host "[OK] Local Git settings applied (core.hooksPath=.githooks, core.longpaths=true, core.autocrlf=false) with Git LFS filters preserved."

# 4. Check local Git author identity without guessing or overwriting developer identity.
$configuredName = (& git -C $repositoryRoot config --get user.name 2>$null)
$configuredEmail = (& git -C $repositoryRoot config --get user.email 2>$null)
if ([string]::IsNullOrWhiteSpace($configuredName) -or [string]::IsNullOrWhiteSpace($configuredEmail)) {
    Write-Warning "Git user.name or user.email is not configured yet. Set them locally before committing:"
    Write-Warning "  git config --local user.name `"<YourGitHubHandle>`""
    Write-Warning "  git config --local user.email `"<id>+<handle>@users.noreply.github.com`""
} else {
    Write-Host "[OK] Active Git identity detected: $configuredName <$configuredEmail>"
}

# 5. Initialize machine-local .agents/mcp_config.json safely ONLY if absent (never overwrite existing local file,
#    and never pre-fill unverified machine paths or API credentials). Under Policy 6C, /.agents/ is git-ignored
#    and absent on a fresh clone, so create the directory first before writing the initial config file.
$localAgentsDirectory = Join-Path $repositoryRoot ".agents"
if (-not (Test-Path -LiteralPath $localAgentsDirectory)) {
    New-Item -ItemType Directory -Path $localAgentsDirectory -Force | Out-Null
}
$localMcpConfigPath = Join-Path $localAgentsDirectory "mcp_config.json"
if (Test-Path -LiteralPath $localMcpConfigPath) {
    Write-Host "[OK] Preserved existing machine-local MCP configuration: $localMcpConfigPath"
} else {
    $minimalSafeMcpJson = "{\n  `"mcpServers`": {}\n}\n" -replace "\\n", "`n"
    [System.IO.File]::WriteAllText($localMcpConfigPath, $minimalSafeMcpJson, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host "[OK] Created clean machine-local MCP config at '$localMcpConfigPath' (populate from local Contracts/mcp_config.template.json if present on this workstation)."
}

Write-Host "[COMPLETE] Development environment setup succeeded with zero global modifications."
