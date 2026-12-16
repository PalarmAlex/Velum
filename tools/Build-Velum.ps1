#Requires -Version 5.0
<#
.SYNOPSIS
    Сборка velum.csproj с поиском MSBuild через vswhere (без ручного PATH).
.DESCRIPTION
    Устойчив к урезанным окружениям (агенты CI/IDE без переменных ProgramFiles(x86),
    USERPROFILE, TEMP): пути до vswhere/MSBuild добираются из реестра (Machine/User),
    стандартных каталогов, либо задаются явно параметрами -MsBuildPath / -VsWherePath.
.PARAMETER Configuration
    Конфигурация сборки: Debug (по умолчанию) или Release.
.PARAMETER MsBuildPath
    Полный путь к MSBuild.exe. Если задан, поиск через vswhere пропускается.
.PARAMETER VsWherePath
    Полный путь к vswhere.exe (по умолчанию ищется в Program Files (x86)).
.EXAMPLE
    .\tools\Build-Velum.ps1 Debug
    .\tools\Build-Velum.ps1 Release -MsBuildPath 'C:\Program Files\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\MSBuild.exe'
.NOTES
    Для Inno Setup: список файлов в bin\<Configuration>\icons\ должен совпадать с секцией [Files] в installer\VelumSetup.iss (см. Content icons\ в velum.csproj).
#>
param(
    [Parameter(Position = 0)]
    [string]$Configuration = 'Debug',
    [string]$MsBuildPath = '',
    [string]$VsWherePath = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $repoRoot 'velum.csproj'

# Урезанное окружение (агенты CI/IDE): без TEMP/TMP MSBuild пытается создать
# временный каталог в C:\WINDOWS и падает с UnauthorizedAccessException.
# Подставляем заведомо доступный для записи каталог.
function Test-WritableDir([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return $false }
    try {
        if (-not (Test-Path -LiteralPath $path)) {
            New-Item -ItemType Directory -Path $path -Force | Out-Null
        }
        $probe = Join-Path $path ('velum-build-probe-' + [Guid]::NewGuid().ToString('N') + '.tmp')
        [System.IO.File]::WriteAllText($probe, 'probe')
        Remove-Item -LiteralPath $probe -Force -ErrorAction SilentlyContinue
        return $true
    } catch {
        return $false
    }
}

if (-not (Test-WritableDir $env:TEMP) -or -not (Test-WritableDir $env:TMP)) {
    $tempCandidates = @()
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) { $tempCandidates += (Join-Path $env:LOCALAPPDATA 'Temp') }
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) { $tempCandidates += (Join-Path $env:USERPROFILE 'AppData\Local\Temp') }
    if (-not [string]::IsNullOrWhiteSpace($env:SystemDrive)) { $tempCandidates += (Join-Path $env:SystemDrive 'Temp') }
    $tempCandidates += (Join-Path $repoRoot '.build-temp')
    foreach ($c in $tempCandidates) {
        if (Test-WritableDir $c) {
            $env:TEMP = $c
            $env:TMP = $c
            break
        }
    }
    if (-not (Test-WritableDir $env:TEMP) -or -not (Test-WritableDir $env:TMP)) {
        Write-Error "Не удалось подобрать доступный для записи каталог TEMP/TMP."
    }
}

function Get-SystemDrive {
    if (-not [string]::IsNullOrWhiteSpace($env:SystemDrive)) { return $env:SystemDrive }
    if (-not [string]::IsNullOrWhiteSpace($env:ProgramFiles)) { return (Split-Path -Qualifier $env:ProgramFiles) }
    return 'C:'
}

function Get-ProgramFilesX86 {
    # Program Files (x86): окружение процесса -> реестр -> стандартный путь.
    $candidates = @()
    $candidates += ${env:ProgramFiles(x86)}
    foreach ($scope in 'Machine', 'User') {
        try { $candidates += [Environment]::GetEnvironmentVariable('ProgramFiles(x86)', $scope) } catch { }
    }
    $candidates += (Join-Path (Get-SystemDrive) 'Program Files (x86)')
    foreach ($c in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($c) -and (Test-Path -LiteralPath $c)) { return $c }
    }
    return (Join-Path (Get-SystemDrive) 'Program Files (x86)')
}

function Find-VsWhere {
    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($VsWherePath)) { $candidates += $VsWherePath }
    $candidates += (Join-Path (Get-ProgramFilesX86) 'Microsoft Visual Studio\Installer\vswhere.exe')
    $candidates += (Join-Path (Get-SystemDrive) 'Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe')
    foreach ($c in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($c) -and (Test-Path -LiteralPath $c)) { return $c }
    }
    return ''
}

function Find-MsBuildByPaths {
    # Типовые пути установки Visual Studio (2017-2026), если vswhere ничего не вернул.
    $roots = @(
        (Join-Path (Get-SystemDrive) 'Program Files\Microsoft Visual Studio'),
        (Join-Path (Get-SystemDrive) 'Program Files (x86)\Microsoft Visual Studio')
    )
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        $patterns = @(
            '*\*\MSBuild\Current\Bin\MSBuild.exe',
            '*\MSBuild\Current\Bin\MSBuild.exe',
            '*\*\MSBuild\*\Bin\MSBuild.exe'
        )
        foreach ($pattern in $patterns) {
            $found = Get-ChildItem -Path (Join-Path $root $pattern) -ErrorAction SilentlyContinue |
                Sort-Object FullName -Descending | Select-Object -First 1
            if ($found) { return $found.FullName }
        }
    }
    return ''
}

if ([string]::IsNullOrWhiteSpace($MsBuildPath)) {
    $vswhere = Find-VsWhere
    if (-not [string]::IsNullOrWhiteSpace($vswhere)) {
        $MsBuildPath = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild `
            -find 'MSBuild\**\Bin\MSBuild.exe' 2>$null | Select-Object -First 1
    }
    if ([string]::IsNullOrWhiteSpace($MsBuildPath) -or -not (Test-Path -LiteralPath $MsBuildPath)) {
        $MsBuildPath = Find-MsBuildByPaths
    }
    if ([string]::IsNullOrWhiteSpace($MsBuildPath) -or -not (Test-Path -LiteralPath $MsBuildPath)) {
        Write-Error "MSBuild.exe не найден (vswhere и типовые пути). Укажите путь явно: -MsBuildPath <путь к MSBuild.exe>."
    }
}
$msbuild = $MsBuildPath

Write-Host "MSBuild: $msbuild"
Write-Host "Проект:  $csproj"

$cfg = $Configuration

$contractCsproj = Join-Path $repoRoot '..\ISIDA\Programms\app\SymbiontEnv.Contract\SymbiontEnv.Contract.csproj'
$contractCsproj = [System.IO.Path]::GetFullPath($contractCsproj)
if (Test-Path -LiteralPath $contractCsproj) {
    Write-Host "SymbiontEnv.Contract: $contractCsproj"
    & $msbuild $contractCsproj /restore /t:Build /p:Configuration=$cfg /v:m
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

& $msbuild $csproj /restore /t:Build /p:Configuration=$cfg /v:m
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Сборка успешна ($cfg)."
