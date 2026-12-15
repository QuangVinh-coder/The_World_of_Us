[CmdletBinding()]
param([string]$EditorDirectory = 'C:\FileManager\UnityEditor\6000.0.74f1\Editor')

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$mono = Join-Path $EditorDirectory 'Data/MonoBleedingEdge'
$output = Join-Path $root 'QA_Artifacts/Phase-2B/NetcodeBakeoff'
$temporary = Join-Path $env:TEMP ('GameProject3D_NetcodeBakeoff/Offline-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary,$output -Force | Out-Null

# Use the project's exact NUnit implementation without opening the editor or restoring NuGet.
$framework = @(Get-ChildItem "$root/Library/PackageCache/com.unity.ext.nunit*/net40/unity-custom/nunit.framework.dll")
if ($framework.Count -ne 1) { throw 'Expected one cached NUnit assembly from the Unity project.' }
Copy-Item -LiteralPath $framework[0].FullName -Destination $temporary
$sources = (Get-ChildItem "$root/Assets/Scripts/Domain/Networking/*.cs").FullName
$sources += "$root/Assets/Tests/EditMode/NetworkingDomainTests.cs"
$sources += "$PSScriptRoot/OfflineDomainTests.cs"
& "$mono/bin/mono.exe" "$mono/lib/mono/4.5/mcs.exe" -langversion:latest "-r:$temporary/nunit.framework.dll" "-out:$temporary/Offline.exe" $sources
if ($LASTEXITCODE -ne 0) { throw 'Offline compilation failed.' }
& "$mono/bin/mono.exe" "$temporary/Offline.exe" $output
if ($LASTEXITCODE -ne 0) { throw 'Offline domain tests failed.' }
