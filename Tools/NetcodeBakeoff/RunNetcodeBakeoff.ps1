[CmdletBinding()]
param(
    [string]$UnityPath = 'C:\FileManager\UnityEditor\6000.0.74f1\Editor\Unity.exe',
    [ValidateSet(10, 25, 50)][int[]]$BotCount = @(10),
    [ValidateRange(1, 600)][int]$DurationSeconds = 30,
    [ValidateRange(1, 65535)][int]$Port = 7777,
    [switch]$BuildLinux,
    [switch]$RunOnly,
    [switch]$IncludeLoopback
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (($BotCount | Select-Object -Unique | Measure-Object).Count -ne $BotCount.Count) {
    throw 'ERR_DUPLICATE_LOAD_LEVEL'
}
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$base = Join-Path $env:TEMP 'GameProject3D_NetcodeBakeoff'
$run = [Guid]::NewGuid().ToString('N')
$working = Join-Path $base $run
$project = Join-Path $working 'Project'
$evidence = Join-Path $root "QA_Artifacts/Phase-2B/NetcodeBakeoff/$run"
$binary = Join-Path $base 'Windows/Bakeoff.exe'
$settings = Join-Path $root 'ProjectSettings/EditorBuildSettings.asset'
$before = (Get-FileHash -LiteralPath $settings).Hash
New-Item -ItemType Directory -Path $working,$evidence | Out-Null
Write-Host "Evidence $evidence"
Write-Host "Temporary build logs $working"

function Invoke-BakeoffEditor([string]$Name, [string]$Options) {
    $log = Join-Path $working "$Name.log"
    $arguments = '-batchmode -nographics -projectPath "{0}" -logFile "{1}" {2}' -f $project,$log,$Options
    $editor = Start-Process -WindowStyle Hidden -FilePath $UnityPath -WorkingDirectory $project -ArgumentList $arguments -PassThru
    # Allow 30 minutes for a cold import and compiler startup. A hung editor must not
    # retain the temporary project lock indefinitely.
    if (!$editor.WaitForExit(1800000)) {
        $editor.Kill()
        throw "ERR_EDITOR_TIMEOUT $log"
    }
    if ($editor.ExitCode -ne 0) {
        if ((Test-Path $log) -and (Select-String -LiteralPath $log -Pattern '0x80070005' -Quiet)) {
            throw 'BLOCKED_IN_CODEX_SANDBOX_READY_FOR_POWERSHELL'
        }
        throw "ERR_EDITOR_EXIT $($editor.ExitCode) $log"
    }
}

function Start-BakeoffProcess([string]$Role, [string]$Report, [string]$Stack, [int]$Count) {
    $log = Join-Path $working ((Split-Path -Leaf $Report) + '.log')
    # One worker per process keeps many headless clients from exhausting host threads.
    $arguments = '-batchmode -nographics -job-worker-count 1 -stack {0} -role {1} -port {2} -botCount {3} -durationSeconds {4} -session {5} -reportPath "{6}" -logFile "{7}"' -f $Stack,$Role,$Port,$Count,$DurationSeconds,"$run-$Count",$Report,$log
    return Start-Process -WindowStyle Hidden -FilePath $binary -ArgumentList $arguments -PassThru
}

function Measure-BakeoffMemory($Processes, $Samples) {
    # Read all GPU instances in one sample. A process with no registered GPU allocation
    # has no instance. An unavailable counter set must fail instead of implying zero.
    # Windows can retire an unrelated GPU instance while enumerating the wildcard.
    # Validate every matching PID separately and surface any partial inventory.
    $counterErrors = @()
    $inventory = Get-Counter '\GPU Process Memory(*)\Dedicated Usage' -ErrorAction SilentlyContinue -ErrorVariable counterErrors
    if (!$inventory -or !($inventory.CounterSamples | Where-Object { $_.Status -in 0,1 })) {
        throw 'ERR_GPU_COUNTER_UNAVAILABLE'
    }
    $counters = $inventory.CounterSamples
    if ($counterErrors.Count) { Write-Warning 'GPU inventory changed. Checking all matching process counters.' }
    foreach ($process in $Processes) {
        $process.Refresh()
        if ($process.HasExited) { continue }
        $identity = $process.Id
        if (!$Samples.ContainsKey($identity)) {
            $Samples[$identity] = [ordered]@{
                processId = $identity
                samples = 0
                gpuInstanceSamples = 0
                peakDedicatedBytes = 0
                peakWorkingSetBytes = 0
            }
        }
        $sample = $Samples[$identity]
        $bytes = 0
        foreach ($counter in $counters) {
            if ($counter.InstanceName -like "pid_$($identity)_*") {
                if ($counter.Status -notin 0,1) { throw "ERR_INVALID_GPU_SAMPLE $identity" }
                $sample.gpuInstanceSamples++
                $bytes += $counter.CookedValue
            }
        }
        $sample.samples++
        $sample.peakDedicatedBytes = [Math]::Max([double]$sample.peakDedicatedBytes, [double]$bytes)
        $sample.peakWorkingSetBytes = [Math]::Max([long]$sample.peakWorkingSetBytes, $process.WorkingSet64)
    }
}

function Invoke-BakeoffStack([string]$Stack, [int]$Count) {
    $prefix = Join-Path $working "$Stack-$Count"
    $report = "$prefix-server.json"
    $processes = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
    $samples = @{}
    $validated = $false
    try {
        $server = Start-BakeoffProcess server $report $Stack $Count
        $processes.Add($server)
        $timer = [Diagnostics.Stopwatch]::StartNew()
        # Match the server join budget. Check the ready file before launching clients
        # so a cold start cannot be mistaken for a refused connection.
        while (!(Test-Path -LiteralPath "$report.ready")) {
            if ($server.HasExited -or $timer.Elapsed.TotalSeconds -gt 120) {
                throw "ERR_SERVER_NOT_READY $report.log"
            }
            Start-Sleep -Milliseconds 250
        }
        if ($Stack -ne 'loopback') {
            for ($index = 1; $index -le $Count; $index++) {
                $processes.Add((Start-BakeoffProcess bot "$prefix-bot-$index.json" $Stack $Count))
            }
        }
        # The extra 150 seconds cover the join window, reliable delivery and process shutdown.
        do {
            Measure-BakeoffMemory $processes $samples
            if ($timer.Elapsed.TotalSeconds -gt ($DurationSeconds + 150)) { throw 'ERR_LOAD_TIMEOUT' }
            # One second between samples limits monitoring overhead on the load host.
        } while (!$server.WaitForExit(1000))
        foreach ($process in $processes) {
            # Allow the client to observe server shutdown and flush its own report.
            if (!$process.WaitForExit(15000) -or $process.ExitCode -ne 0) {
                throw "ERR_PROCESS_FAILED $($process.Id) $prefix"
            }
            if (!$samples.ContainsKey($process.Id) -or $samples[$process.Id].peakDedicatedBytes -ne 0) {
                throw "ERR_GPU_VERIFICATION $($process.Id)"
            }
        }
        $summary = Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
        if ($summary.status -ne 'COMPLETED' -or $summary.stack -ne $Stack -or $summary.role -ne 'server' -or
            $summary.graphicsDevice -ne 'Null' -or
            $summary.confirmedBots -ne $Count -or $summary.commands -ne ($DurationSeconds * 30 * $Count) -or
            $summary.connectSuccessRatio -ne 1 -or $summary.serverTicks -le 0) {
            throw "ERR_INCOMPLETE_RUN $report"
        }
        $serverMemory = $samples[$server.Id]
        if ($serverMemory.peakWorkingSetBytes -le 0) { throw 'ERR_RAM_COUNTER' }
        $summary.PSObject.Properties.Remove('workingSetMiB')
        $summary.PSObject.Properties.Remove('verifiedSnapshots')
        $summary | Add-Member -NotePropertyName serverProcessId -NotePropertyValue $server.Id
        $summary | Add-Member -NotePropertyName peakWorkingSetMiB -NotePropertyValue ($serverMemory.peakWorkingSetBytes / 1MB)
        $summary | Add-Member -NotePropertyName peakDedicatedBytes -NotePropertyValue $serverMemory.peakDedicatedBytes
        if ($Stack -ne 'loopback') {
            for ($index = 1; $index -le $Count; $index++) {
                $client = Get-Content -Raw -LiteralPath "$prefix-bot-$index.json" | ConvertFrom-Json
                if ($client.status -ne 'COMPLETED' -or $client.graphicsDevice -ne 'Null' -or
                    $client.verifiedSnapshots -ne ($DurationSeconds * 30)) {
                    throw "ERR_BOT_VALIDATION $index"
                }
                $samples[$processes[$index].Id].verifiedSnapshots = $client.verifiedSnapshots
            }
        }
        $summary | ConvertTo-Json | Set-Content -Encoding ASCII "$evidence/$Stack-$Count-server.json"
        $validated = $true
        Write-Host "COMPLETED $Stack $Count"
    }
    finally {
        foreach ($process in $processes) {
            if (!$process.HasExited) { $process.Kill() }
            $process.Dispose()
        }
        if ($samples.Count) {
            ConvertTo-Json -InputObject @($samples.Values | Sort-Object { $_.processId }) |
                Set-Content -Encoding ASCII "$evidence/$Stack-$Count-memory.json"
        }
        if (!$validated -and (Test-Path -LiteralPath $report)) {
            Copy-Item -LiteralPath $report -Destination "$evidence/$Stack-$Count-incomplete.json"
        }
    }
}

# Serialize builds and runs because the binaries and the local port are shared.
$mutex = [Threading.Mutex]::new($false, 'Local\GameProject3D_NetcodeBakeoff')
if (!$mutex.WaitOne(0)) { throw 'ERR_BAKEOFF_ALREADY_RUNNING' }
try {
    if (!$RunOnly) {
        # A disposable copy isolates package-generated assets, settings and Library locks.
        # Restore standard Windows process variables when launched by a minimal shell.
        if (!$env:ALLUSERSPROFILE) { $env:ALLUSERSPROFILE = $env:ProgramData }
        if (!$env:PUBLIC) { $env:PUBLIC = Join-Path $env:SystemDrive 'Users\Public' }
        if (!$env:COMPUTERNAME) { $env:COMPUTERNAME = [Environment]::MachineName }
        New-Item -ItemType Directory -Path $project | Out-Null
        foreach ($folder in 'Assets','Packages','ProjectSettings') {
            Copy-Item -LiteralPath (Join-Path $root $folder) -Destination $project -Recurse
        }
        Invoke-BakeoffEditor resolve '-quit'
        $packages = Get-Content -Raw -LiteralPath "$project/Packages/packages-lock.json" | ConvertFrom-Json
        if (!$packages.dependencies.'com.firstgeargames.fishnet'.hash) { throw 'ERR_FISHNET_RESOLUTION' }
        $results = Join-Path $evidence 'unity_editmode.xml'
        Invoke-BakeoffEditor tests ('-runTests -testPlatform EditMode -testFilter NetworkingDomainTests -testResults "{0}"' -f $results)
        [xml]$tests = Get-Content -Raw -LiteralPath $results
        if ($tests.'test-run'.result -ne 'Passed' -or [int]$tests.'test-run'.passed -le 0 -or
            $tests.'test-run'.passed -ne $tests.'test-run'.total) { throw 'ERR_EDITMODE' }
        $builder = 'GameProject3D.Networking.Editor.NetcodeBakeoffBuilder'
        Invoke-BakeoffEditor windows "-quit -buildTarget Win64 -standaloneBuildSubtarget Server -executeMethod $builder.BuildWindows"
        if ($BuildLinux) {
            Invoke-BakeoffEditor linux "-quit -buildTarget Linux64 -standaloneBuildSubtarget Server -executeMethod $builder.BuildLinux"
        }
    }
    if (!(Test-Path $binary)) { throw 'ERR_MISSING_WINDOWS_BUILD' }
    Get-FileHash -Path $binary,"$base/Windows/Bakeoff_Data/Managed/GameProject3D.Networking*.dll",
        "$base/Windows/Bakeoff_Data/Managed/GameProject3D.Domain.dll" |
        ForEach-Object { "$($_.Hash)  $(Split-Path -Leaf $_.Path)" } | Set-Content -Encoding ASCII "$evidence/player.sha256"
    $fusion = (Test-Path "$base/Windows/Bakeoff_Data/Managed/Fusion.Runtime.dll") -and
        ![string]::IsNullOrWhiteSpace($env:PHOTON_FUSION_APP_ID)
    if (!$fusion) {
        'BLOCKED_PENDING_FUSION_SDK_AND_APPID' | Set-Content -Encoding ASCII "$evidence/fusion.status"
    }
    foreach ($count in $BotCount) {
        if ($IncludeLoopback) { Invoke-BakeoffStack loopback $count }
        Invoke-BakeoffStack fishnet $count
        if ($fusion) { Invoke-BakeoffStack fusion $count }
    }
}
catch {
    $_.Exception.Message | Set-Content -Encoding UTF8 "$evidence/failure.txt"
    throw
}
finally {
    $mutex.ReleaseMutex()
    $mutex.Dispose()
    if ((Get-FileHash -LiteralPath $settings).Hash -ne $before) { throw 'ERR_BUILD_SETTINGS_CHANGED' }
}
