param(
  [switch]$SkipApp
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if (-not $SkipApp) {
  Write-Host '[1/3] Publish FrameCalc...' -ForegroundColor Cyan
  dotnet publish FrameCalc\FrameCalc.csproj -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:DebugType=none -o publish
  if ($LASTEXITCODE -ne 0) { throw 'FrameCalc publish failed' }
}

Write-Host '[2/3] Build installer...' -ForegroundColor Cyan
dotnet publish Installer\Installer.csproj -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -p:DebugType=none -o Setup
if ($LASTEXITCODE -ne 0) { throw 'Installer publish failed' }

if (-not (Test-Path Setup\Setup.exe)) { throw 'Setup.exe was not produced' }
Copy-Item Setup\Setup.exe -Destination Setup.exe -Force
if (Test-Path publish\FrameCalc.exe) {
  if (-not (Test-Path dist)) { New-Item -ItemType Directory -Path dist | Out-Null }
  Copy-Item publish\FrameCalc.exe -Destination dist\FrameCalc.exe -Force
}

Write-Host '[3/3] Generate sample price CSV...' -ForegroundColor Cyan
$csv = @(
  '"Наименование позиции","Единица измерения","Минимальная цена, ₽","Базовая цена, ₽","Максимальная цена, ₽","Раздел","Статус","Описание"',
  '"Обвязка брусом 200х50","м","1100","1300","1500","Фундамент","Работа","Обвязка по периметру"',
  '"Стойки каркаса 150х50","шт","650","780","900","Каркас","Работа","Установка стоек"',
  '"Утеплитель 200 мм","м2","900","1050","1250","Утепление","Материал","Плиты минеральной ваты"'
)
$csv | Set-Content -Path (Join-Path $root 'sample-price.csv') -Encoding UTF8

Write-Host ''
Write-Host 'Done:' -ForegroundColor Green
Write-Host '  Setup.exe            - установщик'
Write-Host '  dist\FrameCalc.exe   - портативная версия'
Write-Host '  sample-price.csv     - пример прайса'
