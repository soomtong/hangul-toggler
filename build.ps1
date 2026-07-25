<#
.SYNOPSIS
    한/영 토글러를 빌드하고 배포 파일(포터블 zip + 설치 프로그램)을 만든다.

.EXAMPLE
    .\build.ps1
    프레임워크 의존 빌드. 실행에 .NET 10 데스크톱 런타임이 필요하다.

.EXAMPLE
    .\build.ps1 -SelfContained
    런타임을 통째로 담은 빌드. 설치 대상 PC에 .NET 이 없어도 된다.

.EXAMPLE
    .\build.ps1 -Runtime win-arm64 -Version 1.1.0
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$SelfContained,
    [string]$Version = '1.0.0',
    [switch]$SkipTests,
    [switch]$NoInstaller
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Root = $PSScriptRoot
$Dist = Join-Path $Root 'dist'
$AppProject = Join-Path $Root 'src\HangulToggler.App\HangulToggler.App.csproj'
$TestProject = Join-Path $Root 'tests\HangulToggler.Core.Tests\HangulToggler.Core.Tests.fsproj'
$Assets = Join-Path $Root 'src\HangulToggler.App\Assets'
$PublishDir = Join-Path $Dist "HangulToggler-$Runtime"

function Write-Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

function Invoke-Checked {
    param([string]$File, [string[]]$Arguments)
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$File $($Arguments -join ' ') 실패 (종료 코드 $LASTEXITCODE)"
    }
}

# ---- 아이콘 ---------------------------------------------------------------

$iconFiles = @('app.ico', 'tray-active.ico', 'tray-paused.ico')
$missingIcons = $iconFiles | Where-Object { -not (Test-Path (Join-Path $Assets $_)) }

if ($missingIcons) {
    Write-Step '아이콘 생성'
    # System.Drawing 때문에 Windows PowerShell 5.1 로 돌려야 한다.
    Invoke-Checked 'powershell.exe' @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', (Join-Path $Root 'tools\make-icons.ps1'))
}

# ---- 테스트 ---------------------------------------------------------------

if (-not $SkipTests) {
    Write-Step '상태기계 검증'
    Invoke-Checked 'dotnet' @('run', '--project', $TestProject, '-c', $Configuration, '--nologo')
}

# ---- 게시 -----------------------------------------------------------------

Write-Step "게시 ($Runtime, self-contained=$([bool]$SelfContained))"

if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

$publishArgs = @(
    'publish', $AppProject,
    '-c', $Configuration,
    '-r', $Runtime,
    "-p:Version=$Version",
    "-p:SelfContained=$([bool]$SelfContained)".ToLowerInvariant(),
    # 후크 경로를 미리 컴파일해 둔다. JIT 가 아직 안 돈 상태로 첫 키를 맞지 않는다.
    '-p:PublishReadyToRun=true',
    '-o', $PublishDir,
    '--nologo'
)

Invoke-Checked 'dotnet' $publishArgs

# 디버그 심볼과 XML 문서 주석은 배포본에 넣지 않는다.
Get-ChildItem $PublishDir -Include '*.pdb', '*.xml' -Recurse -File | Remove-Item -Force

$exe = Join-Path $PublishDir 'HangulToggler.exe'
if (-not (Test-Path $exe)) { throw "게시 결과에 HangulToggler.exe 가 없습니다: $PublishDir" }

# ---- 포터블 zip -----------------------------------------------------------

Write-Step '포터블 zip 압축'

$suffix = if ($SelfContained) { "$Runtime-standalone" } else { $Runtime }
$zipPath = Join-Path $Dist "HangulToggler-$Version-$suffix-portable.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $PublishDir '*') -DestinationPath $zipPath

Write-Host "  $zipPath"

# ---- 설치 프로그램 ---------------------------------------------------------

if (-not $NoInstaller) {
    Write-Step '설치 프로그램 빌드'

    $iscc = $null
    $candidates = @(
        (Get-Command 'iscc.exe' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1),
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        # winget 은 사용자 단위로 설치한다.
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )

    foreach ($c in $candidates) {
        if ($c -and (Test-Path $c)) { $iscc = $c; break }
    }

    if (-not $iscc) {
        Write-Warning @'
Inno Setup 6 (ISCC.exe) 을 찾지 못해 설치 프로그램을 건너뜁니다.
설치 후 다시 실행하세요:
    winget install -e --id JRSoftware.InnoSetup
'@
    }
    else {
        $isccArgs = @(
            (Join-Path $Root 'installer\HangulToggler.iss'),
            "/DAppVersion=$Version",
            "/DSourceDir=$PublishDir",
            "/DOutputDir=$Dist",
            "/DArchSuffix=$suffix",
            "/DSelfContained=$(if ($SelfContained) { '1' } else { '0' })"
        )

        Invoke-Checked $iscc $isccArgs
        Write-Host "  $(Join-Path $Dist "HangulToggler-$Version-$suffix-setup.exe")"
    }
}

Write-Step '완료'
Get-ChildItem $Dist -File | Select-Object Name, @{ N = 'Size'; E = { '{0:N1} MB' -f ($_.Length / 1MB) } } | Format-Table -AutoSize
