# Сборка portable-версии ZhukBit для Windows (.zip, без установки).
# Запуск из корня репозитория:  powershell -ExecutionPolicy Bypass -File build-portable.ps1
# Результат: dist\ZhukBit-<версия>-x64-portable.zip рядом со скриптом.
# В архиве — папка ZhukBit со всем нужным (.NET и Windows App SDK внутри) и файл-метка portable.txt:
# с ним приложение хранит настройки в settings.json рядом с ZhukBit.exe, а не в профиле пользователя.

$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }

# Версия берётся из <Version> в BCalc.csproj — меняйте её там
[xml]$csproj = Get-Content "$PSScriptRoot\ZhukBit\BCalc.csproj"
$version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw 'В BCalc.csproj не найден <Version>' }
Write-Host "ZhukBit $version portable" -ForegroundColor Cyan

# Отдельная папка: publish\win-x64 забирает установщик .msi целиком, метке portable.txt там не место
$stage = "$PSScriptRoot\publish\portable"
$app = "$stage\ZhukBit"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }

Write-Host '1/2 Публикация приложения (Release, self-contained)...'
& $dotnet publish "$PSScriptRoot\ZhukBit\BCalc.csproj" -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -o $app --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Ошибка публикации' }
Get-ChildItem $app -Recurse -Filter *.pdb | Remove-Item -Force

# Метка portable-режима; текст — подсказка для того, кто откроет файл
$marker = @(
    'ZhukBit portable.',
    'Пока этот файл лежит рядом с ZhukBit.exe, настройки хранятся в settings.json в этой же папке.',
    'Удалите его, чтобы хранить настройки в %LOCALAPPDATA%\ZhukBit\settings.json.',
    '',
    'While this file sits next to ZhukBit.exe, settings are kept in settings.json in this folder.',
    'Delete it to keep settings in %LOCALAPPDATA%\ZhukBit\settings.json instead.'
)
[System.IO.File]::WriteAllLines("$app\portable.txt", $marker, (New-Object System.Text.UTF8Encoding $true))

Write-Host '2/2 Упаковка в .zip...'
$dist = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
$zip = "$dist\ZhukBit-$version-x64-portable.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [System.IO.Compression.CompressionLevel]::Optimal, $true)
Write-Host "Готово: $zip" -ForegroundColor Green
