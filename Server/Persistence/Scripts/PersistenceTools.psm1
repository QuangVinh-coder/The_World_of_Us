Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PersistenceRoot = Split-Path -Parent $PSScriptRoot
$RepositoryRoot = Split-Path -Parent (Split-Path -Parent $PersistenceRoot)
$ReportDirectory = Join-Path $RepositoryRoot 'QA_Artifacts/Phase-2B/Persistence'
[void][System.IO.Directory]::CreateDirectory($ReportDirectory)
$ProjectName = 'persistence-' + [Guid]::NewGuid().ToString('N')
$ComposeFile = Join-Path $PersistenceRoot 'docker/docker-compose.yml'
$PreviousProject = $env:PERSISTENCE_TEST_PROJECT
$PreviousTarget = $env:RECOVERY_TARGET_TIME
$script:ComposeStarted = $false
$script:DockerExecutable = $null

function Resolve-DockerExecutable {
    if ($script:DockerExecutable -and (Test-Path -LiteralPath $script:DockerExecutable -PathType Leaf)) {
        return $script:DockerExecutable
    }
    $found = Get-Command docker -CommandType Application -ErrorAction SilentlyContinue
    if ($found) {
        $script:DockerExecutable = $found.Source
        return $script:DockerExecutable
    }
    # Inherited shell sessions started before Docker Desktop installation may miss the updated PATH.
    # Search User and Machine registry PATH entries plus standard Docker Desktop install directories.
    $candidates = New-Object System.Collections.Generic.List[string]
    foreach ($scope in @('User', 'Machine')) {
        $registryPath = [Environment]::GetEnvironmentVariable('Path', $scope)
        if ($registryPath) {
            foreach ($entry in ($registryPath -split ';')) {
                $trimmed = $entry.Trim()
                if ($trimmed) { [void]$candidates.Add($trimmed) }
            }
        }
    }
    if ($env:LOCALAPPDATA) {
        [void]$candidates.Add((Join-Path $env:LOCALAPPDATA 'Programs/DockerDesktop/resources/bin'))
        [void]$candidates.Add((Join-Path $env:LOCALAPPDATA 'Programs/Docker/Docker/resources/bin'))
    }
    if ($env:ProgramFiles) {
        [void]$candidates.Add((Join-Path $env:ProgramFiles 'Docker/Docker/resources/bin'))
    }
    foreach ($directory in $candidates) {
        $candidate = Join-Path $directory 'docker.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            $script:DockerExecutable = $candidate
            return $script:DockerExecutable
        }
    }
    return $null
}

function Write-PersistenceReport([string]$Name, $Report) {
    $json = ConvertTo-Json -InputObject $Report -Depth 8
    [System.IO.File]::WriteAllText((Join-Path $ReportDirectory $Name), $json + [Environment]::NewLine)
    Write-Output $json
}

function Get-DockerBlocker {
    # The Docker CLI may write diagnostics to stderr when Desktop is stopped.
    # Check its native exit status so that case gets its own blocked verdict.
    $ErrorActionPreference = 'Continue'
    $dockerPath = Resolve-DockerExecutable
    if (-not $dockerPath) {
        return 'BLOCKED_PENDING_DOCKER_INSTALL'
    }
    & $dockerPath info --format '{{.ServerVersion}}' *> $null
    if ($LASTEXITCODE -ne 0) { return 'BLOCKED_DOCKER_ENGINE_UNAVAILABLE' }
    & $dockerPath compose version *> $null
    if ($LASTEXITCODE -ne 0) { return 'BLOCKED_COMPOSE_UNAVAILABLE' }
}

function Invoke-DatabaseCompose([string[]]$Arguments) {
    # Capture native output privately. Never print interpolated Compose settings
    # or forward raw diagnostics that may include database credentials.
    $ErrorActionPreference = 'Continue'
    $dockerPath = Resolve-DockerExecutable
    if (-not $dockerPath) {
        throw 'Docker executable not found.'
    }
    $outputLines = & $dockerPath compose --project-name $ProjectName --file $ComposeFile --profile drill @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "Compose $($Arguments[0]) failed in $ProjectName with exit code $LASTEXITCODE."
    }
    foreach ($line in $outputLines) {
        if ($line -is [string]) { $line }
    }
}

function Start-PersistenceCluster {
    # Compose and Npgsql inherit the same four process settings.
    if (-not $env:POSTGRES_PASSWORD -or $env:POSTGRES_PASSWORD -eq '<SET_LOCAL_DEV_PASSWORD>') {
        throw 'Provide POSTGRES_PASSWORD in the local process environment.'
    }
    $env:PERSISTENCE_TEST_PROJECT = $ProjectName
    # Restrict identifiers to simple local names so psql cannot reinterpret a
    # database name as a connection string or a port as a second bind address.
    foreach ($value in @($env:POSTGRES_USER, $env:POSTGRES_DB)) {
        if ($value -notmatch '^[a-zA-Z_][a-zA-Z_0-9]*$') { throw 'Invalid local database identifier.' }
    }
    if ($env:POSTGRES_PORT -notmatch '^[0-9]+$' -or [int]$env:POSTGRES_PORT -lt 1 -or [int]$env:POSTGRES_PORT -gt 65535) {
        throw 'Expected a valid TCP port.'
    }
    $script:ComposeStarted = $true
    # Allow initialization plus a second health window on cold Docker Desktop.
    Invoke-DatabaseCompose @('up','-d','--wait','--wait-timeout','120','postgres') | Out-Null
}

function Stop-PersistenceCluster {
    try {
        if ($script:ComposeStarted) {
            # Only this invocation's random project owns the disposable volumes.
            Invoke-DatabaseCompose @('down','--volumes') | Out-Null
        }
    }
    finally {
        $env:PERSISTENCE_TEST_PROJECT = $PreviousProject
        $env:RECOVERY_TARGET_TIME = $PreviousTarget
    }
}

function Invoke-PersistenceTests([string]$Filter, [string]$Name) {
    $project = Join-Path $PersistenceRoot 'tests/Persistence.Tests.csproj'
    $staging = Join-Path $PersistenceRoot "tests/obj/$ProjectName"
    # A fresh path prevents a previous passing run from masking empty discovery.
    & dotnet test $project --filter $Filter --results-directory $staging --logger "trx;LogFileName=$Name.trx" |
        Out-Host
    $testExit = $LASTEXITCODE
    [xml]$run = Get-Content -LiteralPath (Join-Path $staging "$Name.trx") -Raw -Encoding UTF8
    $counts = $run.TestRun.ResultSummary.Counters
    # Publish only test names and outcomes. Machine paths and exception payloads
    # from raw test output stay in ignored build storage.
    $xml = New-Object System.Xml.XmlDocument
    $suite = $xml.CreateElement('testsuite')
    [void]$xml.AppendChild($suite)
    $suite.SetAttribute('name', $Name)
    $suite.SetAttribute('tests', $counts.total)
    $suite.SetAttribute('failures', $counts.failed)
    foreach ($result in $run.TestRun.Results.UnitTestResult) {
        $case = $xml.CreateElement('testcase')
        $case.SetAttribute('name', $result.testName)
        $case.SetAttribute('outcome', $result.outcome)
        if ($result.outcome -ne 'Passed') { [void]$case.AppendChild($xml.CreateElement('failure')) }
        [void]$suite.AppendChild($case)
    }
    $xml.Save((Join-Path $ReportDirectory "$Name.xml"))
    if ($testExit -ne 0 -or [int]$counts.total -eq 0 -or $counts.total -ne $counts.passed) {
        throw "Test suite $Name did not pass in full."
    }
    return [ordered]@{ status='PASS'; total=[int]$counts.total; passed=[int]$counts.passed; failed=[int]$counts.failed }
}

Export-ModuleMember -Function Write-PersistenceReport, Get-DockerBlocker, Start-PersistenceCluster,
    Stop-PersistenceCluster, Invoke-PersistenceTests, Invoke-DatabaseCompose
