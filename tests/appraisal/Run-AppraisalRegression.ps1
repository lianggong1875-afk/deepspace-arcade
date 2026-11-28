#Requires -Version 5.1
<#
    鉴定浮窗 + 识破假货台词 的离线回归（纯逻辑，不碰 Unity、不启动游戏、不读写存档）。

    编的是真实的 src\*.cs 全集 + 本目录 Program.cs，引用游戏 Managed 下的宿主程序集，
    用本机 dotnet 的 Roslyn；产物与日志全落在 -CacheDir。

    退出码：0 全过 / 1 有失败 / 3 CacheDir 不可写 / 其它 = 编译失败
#>
[CmdletBinding()]
param(
    [string]$CacheDir = '',
    [string]$ManagedDir = 'D:\steam\steamapps\common\Probably Stolen\Probably Stolen_Data\Managed',
    [string]$SdkRoot = 'C:\Program Files\dotnet\sdk',
    [string]$RefPackRoot = 'C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref'
)
$ErrorActionPreference = 'Stop'

# $PSScriptRoot 在 `powershell.exe -File` 下会是空，给个兜底
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$project = Split-Path -Parent (Split-Path -Parent $here)      # tests\appraisal -> tests -> 项目根
$src = Join-Path $project 'src'
if (!(Test-Path -LiteralPath (Join-Path $src 'ArcadeMod.cs'))) { throw "src not found: $src" }

if ([string]::IsNullOrWhiteSpace($CacheDir)) {
    $CacheDir = Join-Path (Join-Path $project 'build\regression') 'appraisal'
}
try { [void](New-Item -ItemType Directory -Force -Path $CacheDir) }
catch { Write-Host "CacheDir not writable: $CacheDir"; exit 3 }

$managed = (Resolve-Path -LiteralPath $ManagedDir).Path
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

$hostNames = @('Assembly-CSharp', 'Assembly-CSharp-firstpass', 'Febucci.TextAnimator.Runtime', '0Harmony', 'UnityEngine.CoreModule', 'UnityEngine.UI',
               'Unity.TextMeshPro', 'UnityEngine.AudioModule', 'UnityEngine.UIModule', 'UnityEngine.TextRenderingModule',
               'UnityEngine.JSONSerializeModule', 'UnityEngine.Physics2DModule', 'UnityEngine.ImageConversionModule',
               'UnityEngine.InputLegacyModule', 'Newtonsoft.Json')
$hostRefs = @()
foreach ($n in $hostNames) {
    $p = Join-Path $managed ($n + '.dll')
    if (Test-Path -LiteralPath $p) { $hostRefs += ('/reference:' + $p) }
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$log = Join-Path $CacheDir ('appraisal-' + $stamp + '.log')
function Say([string]$text) {
    Write-Host $text
    $text | Out-File -FilePath $log -Append -Encoding utf8
}

'=== appraisal regression ' + (Get-Date -Format o) + ' ===' | Out-File -FilePath $log -Encoding utf8
Say ('managed: ' + $managed)
Say ('host sha256: ' + (Get-FileHash -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -Algorithm SHA256).Hash)
Say ('cache:   ' + $CacheDir)

$outDll = Join-Path $CacheDir 'AppraisalTests.dll'
$cfg = Join-Path $CacheDir 'AppraisalTests.runtimeconfig.json'
[System.IO.File]::WriteAllText($cfg, '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}', (New-Object System.Text.UTF8Encoding($false)))

$sources = @(Get-ChildItem -LiteralPath $src -Filter '*.cs' -Recurse | Sort-Object Name | ForEach-Object { $_.FullName })
$sources += (Join-Path $here 'Program.cs')

Say ''
Say ('--- compile (' + $sources.Count + ' sources) ---')
$argv = @($csc, '/nologo', '/target:exe', '/nostdlib+', '/langversion:9.0', '/optimize+',
          '/nowarn:1701,1702,1591,0169', ('/out:' + $outDll), '/main:Entry') + $netRefs + $hostRefs + $sources
$compile = & $dotnet @argv 2>&1
foreach ($line in $compile) { Say ([string]$line) }
Say ('compile exit: ' + $LASTEXITCODE)
if ($LASTEXITCODE -ne 0) { Say 'overall: FAIL (compile)'; exit 4 }

Say ''
Say '--- run ---'
$run = & $dotnet exec --runtimeconfig $cfg $outDll $managed 2>&1
foreach ($line in $run) { Say ([string]$line) }
$code = $LASTEXITCODE

Say ''
Say ('log: ' + $log)
if ($code -eq 0) { Say 'overall: PASS' } else { Say 'overall: FAIL' }
exit $code
