# Сборка установщика ZhukBit для Windows (.msi).
# Запуск из корня репозитория:  powershell -ExecutionPolicy Bypass -File build-msi.ps1
# Результат: dist\ZhukBit-<версия>-x64.msi рядом со скриптом.
# Нужен только .NET 8 SDK; WiX Toolset скачивается из NuGet автоматически.

$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }

# Версия берётся из <Version> в BCalc.csproj — меняйте её там
[xml]$csproj = Get-Content "$PSScriptRoot\ZhukBit\BCalc.csproj"
$version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw 'В BCalc.csproj не найден <Version>' }
Write-Host "ZhukBit $version" -ForegroundColor Cyan

$publish = "$PSScriptRoot\publish\win-x64"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

Write-Host '1/2 Публикация приложения (Release, self-contained)...'
& $dotnet publish "$PSScriptRoot\ZhukBit\BCalc.csproj" -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Ошибка публикации' }

Write-Host '2/2 Сборка .msi...'
& $dotnet build "$PSScriptRoot\Installer\ZhukBit.Installer.wixproj" -c Release --nologo -v quiet `
    -p:ProductVersion=$version -p:PublishDir=$publish
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки .msi' }

$dist = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$msi = "$PSScriptRoot\Installer\bin\Release\ZhukBit-$version-x64.msi"
Copy-Item $msi $dist -Force
Write-Host "Готово: $dist\ZhukBit-$version-x64.msi" -ForegroundColor Green
