param([switch]$Test)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) { throw '.NET Framework 4.x C# compiler was not found.' }

$bin = Join-Path $PSScriptRoot 'bin'
[void][System.IO.Directory]::CreateDirectory($bin)
$common = @('/nologo', '/optimize+', '/codepage:65001', '/platform:anycpu',
    '/reference:System.Core.dll', '/reference:System.Management.dll',
    '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll')
$sources = @('src\BatteryReader.cs', 'src\EstimateEngine.cs', 'src\Program.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$exe = Join-Path $bin 'ChargeMonitor.exe'
& $compiler @common '/target:winexe' "/out:$exe" @sources
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
Write-Host "Built $exe"

if ($Test) {
    $testExe = Join-Path $bin 'EstimateTests.exe'
    $testSources = @('src\BatteryReader.cs', 'src\EstimateEngine.cs', 'tests\EstimateTests.cs') |
        ForEach-Object { Join-Path $PSScriptRoot $_ }
    & $compiler @common '/target:exe' "/out:$testExe" @testSources
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw 'Estimate tests failed.' }
}
