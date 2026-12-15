Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PersistenceTools.psm1') -Force

function Invoke-DrillQuery([string]$Service, [string]$Sql) {
    # Use the isolated container socket. Passwords never enter command arguments.
    $rows = Invoke-DatabaseCompose @('exec','-T',$Service,'psql','-X','-qAt','-w',
        '-U',$env:POSTGRES_USER,'-d',$env:POSTGRES_DB,'-v','ON_ERROR_STOP=1','-c',$Sql)
    return ($rows -join [Environment]::NewLine).Trim()
}

function Save-DrillWal {
    # Force a record first. Switching an empty segment alone can be a no-op.
    $segment = Invoke-DrillQuery postgres "SELECT pg_walfile_name(pg_create_restore_point('drill_boundary'))"
    if ($segment -notmatch '^[A-F0-9]{24}$') { throw 'Unexpected WAL segment identifier.' }
    Invoke-DrillQuery postgres 'SELECT pg_switch_wal()' | Out-Null
    # Allow a minute for local archive I/O. Atomic rename publishes complete files.
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 60) {
        $ready = Invoke-DrillQuery postgres "SELECT (pg_stat_file('/archive/$segment', true)).size > 0"
        if ($ready -eq 't') { return $segment }
        # One check per second avoids flooding Docker Desktop during a copy.
        Start-Sleep -Seconds 1
    }
    throw 'WAL archive did not publish the requested segment.'
}

$report = [ordered]@{ status='UNVERIFIED'; cleanup='NOT_REQUIRED' }
$blocker = Get-DockerBlocker
if ($blocker) {
    $report.status = $blocker
    Write-PersistenceReport 'pitr_drill_report.json' $report
    exit 2
}

# Seed one non-login account, one owned item and one paired funding transaction.
$baseline = @'
BEGIN;
INSERT INTO accounts(account_id, username, password_hash, password_salt)
VALUES (gen_random_uuid(), 'drill', encode(sha256(uuid_send(gen_random_uuid())), 'base64'),
        encode(uuid_send(gen_random_uuid()), 'base64'));
INSERT INTO characters(character_id, account_id, display_name, last_seen_utc)
SELECT gen_random_uuid(), account_id, 'Resident', now() FROM accounts;
INSERT INTO character_inventory_items(item_instance_id, character_id, item_definition_id, quantity, durability)
SELECT gen_random_uuid(), character_id, 'keepsake', 1, 100 FROM characters;
INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units, treasury_cap_minor_units)
VALUES (gen_random_uuid(), 'NPC_TREASURY', gen_random_uuid(), 1000, 1000);
INSERT INTO currency_wallets(wallet_id, owner_type, owner_id, balance_minor_units)
SELECT gen_random_uuid(), 'CHARACTER', character_id, 0 FROM characters;
INSERT INTO idempotency_records(idempotency_key, operation_type, result_code, result_payload_json)
VALUES ('drill_t1', 'FUND', 'SUCCESS', '{}');
UPDATE currency_wallets SET balance_minor_units = CASE WHEN owner_type='CHARACTER' THEN 1000 ELSE 0 END;
INSERT INTO economic_audit_ledger(transaction_group_id, idempotency_key, debit_wallet_id,
                                   credit_wallet_id, amount_minor_units, reason_code)
SELECT gen_random_uuid(), 'drill_t1', source.wallet_id, target.wallet_id, 1000, 'FUND'
FROM currency_wallets source CROSS JOIN currency_wallets target
WHERE source.owner_type='NPC_TREASURY' AND target.owner_type='CHARACTER';
COMMIT;
'@

# Include the complete item digest to catch changed identity, quantity or durability.
$snapshot = @'
SELECT balance_minor_units,
    (SELECT count(*) FROM character_inventory_items),
    (SELECT count(*) FROM economic_audit_ledger WHERE amount_minor_units=1000 AND idempotency_key='drill_t1'),
    (SELECT encode(sha256(convert_to(jsonb_agg(to_jsonb(item))::text,'UTF8')),'hex')
     FROM character_inventory_items item)
FROM currency_wallets WHERE owner_type='CHARACTER';
'@

try {
    $report.status = 'FAIL'
    $report.cleanup = 'PENDING'
    try {
        Start-PersistenceCluster
        # Apply the real migrations. Other integration fixtures would contaminate T1.
        $report.migrations = Invoke-PersistenceTests 'FullyQualifiedName~FreshMigrationsAndReplay' 'pitr_migrations'
        if ($report.migrations.total -ne 1) { throw 'Expected exactly one schema bootstrap test.' }
        Invoke-DrillQuery postgres $baseline | Out-Null
        $report.t1 = Invoke-DrillQuery postgres $snapshot
        if ($report.t1 -notmatch '^1000\|1\|1\|[a-f0-9]{64}$') { throw 'Invalid baseline transaction.' }

        # Exclude WAL from the physical backup. Recovery must use the archive.
        Invoke-DatabaseCompose @('exec','-T','--user','postgres','postgres','pg_basebackup',
            '-U',$env:POSTGRES_USER,'-w','-D','/backup/cluster','-X','none','--checkpoint=fast') | Out-Null
        $report.backup_segment = Save-DrillWal

        # A marker committed after backup distinguishes replay from merely
        # reopening the original disk image. T1 assets remain unchanged.
        $markerQuery = 'SELECT extract(epoch FROM last_seen_utc)::text FROM characters'
        $beforeMarker = Invoke-DrillQuery postgres $markerQuery
        Invoke-DrillQuery postgres 'UPDATE characters SET last_seen_utc=clock_timestamp()' | Out-Null
        $report.marker = Invoke-DrillQuery postgres $markerQuery
        if (-not $report.marker -or $report.marker -eq $beforeMarker) { throw 'Replay marker was not changed.' }
        $env:RECOVERY_TARGET_TIME = Invoke-DrillQuery postgres "SET TIME ZONE 'UTC'; SELECT clock_timestamp()::text"
        $report.recovery_target_time = $env:RECOVERY_TARGET_TIME

        # Only this disposable primary is damaged. Verify the committed damage
        # before using its WAL to stop recovery just before that commit.
        Invoke-DrillQuery postgres @'
BEGIN;
DELETE FROM character_inventory_items;
UPDATE currency_wallets SET balance_minor_units=0 WHERE owner_type='CHARACTER';
COMMIT;
'@ | Out-Null
        $report.t2 = Invoke-DrillQuery postgres $snapshot
        if ($report.t2 -ne '0|0|1|') { throw 'Corruption was not observed.' }
        $report.corruption_segment = Save-DrillWal
        # Match the recovery health budget plus one startup minute for Docker.
        Invoke-DatabaseCompose @('up','-d','--no-deps','--wait','--wait-timeout','180','recovery') | Out-Null
        $report.restored = Invoke-DrillQuery recovery $snapshot
        $report.restored_marker = Invoke-DrillQuery recovery $markerQuery
        if ($report.restored -ne $report.t1 -or $report.restored_marker -ne $report.marker) {
            throw 'Restored assets or replay marker differ from the recovery target.'
        }
    }
    finally {
        Stop-PersistenceCluster
        $report.cleanup = 'COMPLETE'
    }
    $report.status = 'PASS'
}
finally {
    Write-PersistenceReport 'pitr_drill_report.json' $report
}
