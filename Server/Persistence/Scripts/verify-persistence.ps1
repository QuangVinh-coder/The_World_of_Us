Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PersistenceTools.psm1') -Force

$report = [ordered]@{ unit='UNVERIFIED'; postgresIntegration='UNVERIFIED'; cleanup='NOT_REQUIRED' }
try {
    $report.unit = 'FAIL'
    $report.unit = Invoke-PersistenceTests 'Category=Unit' 'unit'
    $blocker = Get-DockerBlocker
    if ($blocker) {
        $report.postgresIntegration = $blocker
    }
    else {
        $report.postgresIntegration = 'FAIL'
        $report.cleanup = 'PENDING'
        try {
            Start-PersistenceCluster
            $report.postgresIntegration = Invoke-PersistenceTests 'Category=PostgresIntegration' 'postgres_integration'
        }
        finally {
            Stop-PersistenceCluster
            $report.cleanup = 'COMPLETE'
        }
    }
}
finally {
    Write-PersistenceReport 'verification_report.json' $report
}
# Distinguish an unavailable runtime from both success and a failing test.
if ($blocker) { exit 2 }
