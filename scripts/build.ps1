<#
.SYNOPSIS
    Restores, builds, tests, vulnerability-checks, publishes, and checksums DeskDot.
.DESCRIPTION
    Implements Phase 4 release packaging for DeskDot:
      1. dotnet restore
      2. dotnet build (Release, 0 warnings enforced by Directory.Build.props)
      3. dotnet test (DeskDot.Core.Tests)
      4. dotnet list package --vulnerable --include-transitive
      5. dotnet publish self-contained single-file executable (win-x64, optional win-arm64)
      6. Writes dist/DeskDot-v<Version>-<rid>.exe and .sha256
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$SkipRestore,
    [switch]$SkipTests,
    [switch]$IncludeArm64,
    [string]$TargetRid = '',
    [switch]$DisableBuildServers
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    [xml]$propsXml = Get-Content -Path (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $version = $propsXml.Project.PropertyGroup.Version
    if ([string]::IsNullOrWhiteSpace($version)) {
        throw 'Could not determine <Version> from Directory.Build.props.'
    }

    $slnPath = Join-Path $repoRoot 'DeskDot.sln'
    $appProject = Join-Path $repoRoot 'src\App\DeskDot.App.csproj'
    $setupProject = Join-Path $repoRoot 'src\Setup\DeskDot.Setup.csproj'
    $testProject = Join-Path $repoRoot 'tests\Core.Tests\DeskDot.Core.Tests.csproj'
    $distDir = Join-Path $repoRoot 'dist'
    New-Item -ItemType Directory -Path $distDir -Force | Out-Null

    $serverArgs = @()
    $testServerArgs = @()
    if ($DisableBuildServers) {
        $serverArgs = @('--disable-build-servers', '-p:UseSharedCompilation=false', '-m:1')
        $testServerArgs = @('--disable-build-servers')
    }

    if (-not $SkipRestore) {
        Write-Host '==> [1/5] Restoring NuGet packages...' -ForegroundColor Cyan
        & dotnet restore $slnPath @serverArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet restore failed with exit code $LASTEXITCODE."
        }
    }
    else {
        Write-Host '==> [1/5] Skipping restore (-SkipRestore specified).' -ForegroundColor Yellow
    }

    Write-Host "==> [2/5] Building DeskDot ($Configuration)..." -ForegroundColor Cyan
    & dotnet build $slnPath -c $Configuration --no-restore @serverArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE."
    }

    if ($SkipTests) {
        Write-Host '==> [3/5] Skipping unit tests (-SkipTests specified).' -ForegroundColor Yellow
    }
    else {
        Write-Host "==> [3/5] Running unit tests ($Configuration)..." -ForegroundColor Cyan
        & dotnet test $testProject -c $Configuration --no-build --verbosity normal @testServerArgs
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet test failed with exit code $LASTEXITCODE."
        }
    }

    Write-Host '==> [4/5] Checking package dependencies for known vulnerabilities...' -ForegroundColor Cyan
    $vulnOutput = & dotnet list $slnPath package --vulnerable --include-transitive 2>&1
    $vulnText = ($vulnOutput | Out-String)
    Write-Host $vulnText
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet list package --vulnerable failed with exit code $LASTEXITCODE."
    }

    if ($vulnText -match 'has the following vulnerable packages' -or $vulnText -match '>\s+\S+\s+\S+\s+(Low|Moderate|High|Critical)') {
        throw 'Known vulnerable NuGet packages detected. Resolve vulnerabilities before releasing.'
    }

    if (-not [string]::IsNullOrWhiteSpace($TargetRid)) {
        $rids = @($TargetRid)
    }
    else {
        $rids = @('win-x64')
        if ($IncludeArm64) {
            $rids += 'win-arm64'
        }
    }

    foreach ($rid in $rids) {
        Write-Host "==> [5/5] Publishing self-contained single-file ($rid)..." -ForegroundColor Cyan
        $stageDir = Join-Path $repoRoot "artifacts\publish-$rid"
        if (Test-Path $stageDir) {
            Remove-Item -Path $stageDir -Recurse -Force
        }

        if (-not $SkipRestore) {
            & dotnet restore $appProject -r $rid @serverArgs
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet restore ($rid) failed with exit code $LASTEXITCODE."
            }
        }

        & dotnet publish $appProject `
            -c $Configuration `
            -r $rid `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true `
            -p:DebugType=None `
            -p:DebugSymbols=false `
            @serverArgs `
            -o $stageDir

        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish ($rid) failed with exit code $LASTEXITCODE."
        }

        $publishedExe = Join-Path $stageDir 'DeskDot.exe'
        if (-not (Test-Path $publishedExe)) {
            throw "Expected published executable not found at $publishedExe"
        }

        $artifactName = "DeskDot-v$version-$rid.exe"
        $destExe = Join-Path $distDir $artifactName
        Copy-Item -Path $publishedExe -Destination $destExe -Force

        $hashObj = Get-FileHash -Path $destExe -Algorithm SHA256
        $hashLine = "$($hashObj.Hash.ToLowerInvariant())  $artifactName`n"
        $hashFile = "$destExe.sha256"
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($hashFile, $hashLine, $utf8NoBom)

        $sizeMb = [Math]::Round((Get-Item $destExe).Length / 1MB, 2)
        Write-Host "    Portable : $destExe ($sizeMb MB)" -ForegroundColor Green
        Write-Host "    SHA-256  : $($hashObj.Hash.ToLowerInvariant())" -ForegroundColor Green

        Write-Host "==> [6/6] Publishing standalone Windows Setup installer ($rid)..." -ForegroundColor Cyan
        $setupStageDir = Join-Path $repoRoot "artifacts\publish-setup-$rid"
        if (Test-Path $setupStageDir) {
            Remove-Item -Path $setupStageDir -Recurse -Force
        }

        if (-not $SkipRestore) {
            & dotnet restore $setupProject -r $rid @serverArgs
            if ($LASTEXITCODE -ne 0) {
                throw "dotnet restore Setup ($rid) failed with exit code $LASTEXITCODE."
            }
        }

        & dotnet publish $setupProject `
            -c $Configuration `
            -r $rid `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true `
            -p:DebugType=None `
            -p:DebugSymbols=false `
            "-p:DeskDotPayloadPath=$publishedExe" `
            @serverArgs `
            -o $setupStageDir

        if ($LASTEXITCODE -ne 0) {
            throw "dotnet publish Setup ($rid) failed with exit code $LASTEXITCODE."
        }

        $publishedSetup = Join-Path $setupStageDir 'DeskDot-Setup.exe'
        if (-not (Test-Path $publishedSetup)) {
            throw "Expected published setup executable not found at $publishedSetup"
        }

        $setupArtifactName = "DeskDot-Setup-v$version-$rid.exe"
        $destSetupExe = Join-Path $distDir $setupArtifactName
        Copy-Item -Path $publishedSetup -Destination $destSetupExe -Force

        $setupHashObj = Get-FileHash -Path $destSetupExe -Algorithm SHA256
        $setupHashLine = "$($setupHashObj.Hash.ToLowerInvariant())  $setupArtifactName`n"
        $setupHashFile = "$destSetupExe.sha256"
        [System.IO.File]::WriteAllText($setupHashFile, $setupHashLine, $utf8NoBom)

        $setupSizeMb = [Math]::Round((Get-Item $destSetupExe).Length / 1MB, 2)
        Write-Host "    Installer: $destSetupExe ($setupSizeMb MB)" -ForegroundColor Green
        Write-Host "    SHA-256  : $($setupHashObj.Hash.ToLowerInvariant())" -ForegroundColor Green
    }

    Write-Host '==> Release build completed cleanly.' -ForegroundColor Green
}
finally {
    Pop-Location
}
