[CmdletBinding()]
param([switch]$UiTests)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repoRoot 'src/Octopus/Octopus.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project -Raw
$version = [string]$projectXml.Project.PropertyGroup.Version
$runName = '{0}-{1}-{2}' -f $version, (Get-Date -Format 'yyyyMMdd-HHmmss'), [Guid]::NewGuid().ToString('N').Substring(0, 8)
$runRoot = Join-Path $repoRoot "artifacts/$runName"
$publishRoot = Join-Path $runRoot 'publish'
$packageRoot = Join-Path $runRoot 'package'
$reportRoot = Join-Path $runRoot 'reports'
New-Item -ItemType Directory -Path $publishRoot, $packageRoot, $reportRoot | Out-Null

function Invoke-OctopusTest {
    param([string[]]$TestArguments)
    $process = Start-Process -FilePath (Join-Path $publishRoot 'Octopus.exe') -ArgumentList $TestArguments -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "Octopus tests failed (exit $($process.ExitCode)). See $reportRoot." }
}

Push-Location $repoRoot
try {
    & dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishRoot
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed (exit $LASTEXITCODE)." }

    Invoke-OctopusTest -TestArguments @('--self-test', '--report', ('"{0}"' -f (Join-Path $reportRoot 'self-tests.txt')))
    if ($UiTests) {
        Invoke-OctopusTest -TestArguments @('--ui-test', '--demo', '--data-dir', ('"{0}"' -f (Join-Path $runRoot 'ui-data')), '--report', ('"{0}"' -f (Join-Path $reportRoot 'ui-tests.txt')))
    }

    Copy-Item -LiteralPath (Join-Path $publishRoot 'Octopus.exe') -Destination $packageRoot
    Copy-Item -LiteralPath (Join-Path $repoRoot 'LICENSE'), (Join-Path $repoRoot 'THIRD-PARTY-NOTICES.md') -Destination $packageRoot
    Copy-Item -LiteralPath (Join-Path $repoRoot 'docs/PORTABLE.md') -Destination (Join-Path $packageRoot 'LEEME.md')

    # Resolve notices from the exact runtime packs used by this build.
    $assets = Get-Content -LiteralPath (Join-Path $repoRoot 'src/Octopus/obj/project.assets.json') -Raw | ConvertFrom-Json
    $framework = $assets.project.frameworks.PSObject.Properties | Select-Object -First 1
    $packNames = @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')
    foreach ($packName in $packNames) {
        $dependency = $framework.Value.downloadDependencies | Where-Object { $_.name -eq $packName } | Select-Object -First 1
        if (-not $dependency) { throw "Runtime pack was not resolved: $packName" }
        $packVersion = ($dependency.version -replace '[\[\]]', '').Split(',')[0].Trim()
        $packPath = $null
        foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
            $candidate = Join-Path $folder ($packName.ToLowerInvariant() + '/' + $packVersion)
            if (Test-Path -LiteralPath $candidate) { $packPath = $candidate; break }
        }
        if (-not $packPath) { throw "Runtime pack directory not found: $packName $packVersion" }
        $notices = @(Get-ChildItem -LiteralPath $packPath -File | Where-Object { $_.Name -match '^(LICENSE(?:\..*)?|THIRD-PARTY-NOTICES(?:\..*)?)$' })
        if (-not ($notices | Where-Object { $_.Name -match '^LICENSE' })) { throw "Missing runtime license: $packName" }
        if ($packName -like 'Microsoft.NETCore.*' -and -not ($notices | Where-Object { $_.Name -match '^THIRD-PARTY-NOTICES' })) { throw "Missing runtime third-party notices: $packName" }
        $noticeRoot = Join-Path $packageRoot "licenses/$packName-$packVersion"
        New-Item -ItemType Directory -Path $noticeRoot | Out-Null
        $notices | Copy-Item -Destination $noticeRoot
    }

    $zipPath = Join-Path $runRoot "Octopus-portable-win-x64-$version.zip"
    Compress-Archive -Path (Join-Path $packageRoot '*') -DestinationPath $zipPath -CompressionLevel Optimal
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zipPath.sha256", "$hash  $([IO.Path]::GetFileName($zipPath))`n", [Text.Encoding]::ASCII)
    Get-Content -LiteralPath (Join-Path $reportRoot 'self-tests.txt')
    if ($UiTests) { Get-Content -LiteralPath (Join-Path $reportRoot 'ui-tests.txt') }
    Write-Output "Portable package: $zipPath"
    Write-Output "SHA-256: $hash"
}
finally {
    Pop-Location
}
