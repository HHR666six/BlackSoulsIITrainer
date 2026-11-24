param([switch]$SkipTests, [switch]$Offline)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'trainer\BlackSoulsIITrainer.csproj'
if (-not $SkipTests) {
    dotnet run --project (Join-Path $PSScriptRoot 'tests\TrainerTests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Regression checks failed.' }
}

$dist = Join-Path $PSScriptRoot 'dist'
$restoreOptions = @()
if ($Offline) { $restoreOptions = @('--ignore-failed-sources', '-p:NuGetAudit=false') }
dotnet publish $project -c Release -r win-x86 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o $dist @restoreOptions
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $dist 'BlackSoulsIITrainer.exe')
