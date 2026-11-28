#Requires -Version 5.1
<#
    银狼台词与素材守卫（纯文本，不引用宿主、不需要 Unity、不启动游戏）。

    只编 src\ArcSilverWolfLines.cs + 本目录 Program.cs。

    退出码：0 全过 / 1 有失败 / 3 CacheDir 不可写 / 4 编译失败
#>
[CmdletBinding()]
param(
    [string]$CacheDir = '',
    [string]$SdkRoot = 'C:\Program Files\dotnet\sdk',
    [string]$RefPackRoot = 'C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref',
    [switch]$SkipPortraits
)
$ErrorActionPreference = 'Stop'

$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$project = Split-Path -Parent (Split-Path -Parent $here)      # tests\texts -> tests -> 项目根
$src = Join-Path $project 'src'
$linesFile = Join-Path $src 'ArcSilverWolfLines.cs'
if (!(Test-Path -LiteralPath $linesFile)) { throw "dialogue source not found: $linesFile" }
$animAtlasFile = Join-Path $src 'ArcPortraitAnimAtlas.cs'
if (!(Test-Path -LiteralPath $animAtlasFile)) { throw "anim atlas source not found: $animAtlasFile" }

if ([string]::IsNullOrWhiteSpace($CacheDir)) {
    $CacheDir = Join-Path (Join-Path $project 'build\regression') 'texts'
}
try { [void](New-Item -ItemType Directory -Force -Path $CacheDir) }
catch { Write-Host "CacheDir not writable: $CacheDir"; exit 3 }

$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$sdk = Get-ChildItem -LiteralPath $SdkRoot -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'Roslyn\bincore\csc.dll')) } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$sdk) { throw "Roslyn not found under $SdkRoot" }
$csc = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'

$refPack = Get-ChildItem -LiteralPath $RefPackRoot -Directory |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if (!$refPack) { throw "No local .NET reference pack under $RefPackRoot" }
$netRefs = Get-ChildItem -LiteralPath (Join-Path $refPack.FullName 'ref\net10.0') -Filter '*.dll' |
    ForEach-Object { '/reference:' + $_.FullName }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$log = Join-Path $CacheDir ('texts-' + $stamp + '.log')
function Say([string]$text) {
    Write-Host $text
    $text | Out-File -FilePath $log -Append -Encoding utf8
}

'=== texts regression ' + (Get-Date -Format o) + ' ===' | Out-File -FilePath $log -Encoding utf8
Say ('project: ' + $project)
Say ('cache:   ' + $CacheDir)

$outDll = Join-Path $CacheDir 'TextsTests.dll'
$cfg = Join-Path $CacheDir 'TextsTests.runtimeconfig.json'
[System.IO.File]::WriteAllText($cfg, '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}', (New-Object System.Text.UTF8Encoding($false)))

$sources = @($linesFile, $animAtlasFile, (Join-Path $here 'Program.cs'))
Say ''
Say '--- compile (2 sources, no host references) ---'
$argv = @($csc, '/nologo', '/target:exe', '/nostdlib+', '/langversion:9.0', '/optimize+',
          '/nowarn:1701,1702,1591,0169', ('/out:' + $outDll), '/main:Entry') + $netRefs + $sources
$compile = & $dotnet @argv 2>&1
foreach ($line in $compile) { Say ([string]$line) }
Say ('compile exit: ' + $LASTEXITCODE)
if ($LASTEXITCODE -ne 0) { Say 'overall: FAIL (compile)'; exit 4 }

Say ''
Say '--- run ---'
$runArgs = @('exec', '--runtimeconfig', $cfg, $outDll)
if (!$SkipPortraits) { $runArgs += $project }
$run = & $dotnet @runArgs 2>&1
foreach ($line in $run) { Say ([string]$line) }
$code = $LASTEXITCODE

Say ''
Say ('log: ' + $log)
if ($code -eq 0) { Say 'overall: PASS' } else { Say 'overall: FAIL' }
exit $code
