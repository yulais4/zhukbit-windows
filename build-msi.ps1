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

Write-Host '1/3 Публикация приложения (Release, self-contained)...'
& $dotnet publish "$PSScriptRoot\ZhukBit\BCalc.csproj" -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -o $publish --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Ошибка публикации' }

Write-Host '2/3 Сборка .msi (en-US и ru-RU)...'
# Один ProductCode на обе культуры: русская встраивается в английскую трансформацией и не должна его менять
$productCode = [guid]::NewGuid().ToString('B').ToUpperInvariant()
& $dotnet build "$PSScriptRoot\Installer\ZhukBit.Installer.wixproj" -c Release --nologo -v quiet `
    -p:ProductVersion=$version -p:PublishDir=$publish -p:ProductCode=$productCode
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки .msi' }

# Вызовы COM через InvokeMember — одинаково работают в Windows PowerShell 5.1 и в PowerShell 7
function Get-ComProp($obj, $name, $argList) { $obj.GetType().InvokeMember($name, 'GetProperty', $null, $obj, $argList) }
function Set-ComProp($obj, $name, $argList) { [void]$obj.GetType().InvokeMember($name, 'SetProperty', $null, $obj, $argList) }
function Invoke-ComMethod($obj, $name, $argList) { $obj.GetType().InvokeMember($name, 'InvokeMethod', $null, $obj, $argList) }

Write-Host '3/3 Сведение языков в один .msi...'
$bin = "$PSScriptRoot\Installer\bin\Release"
$enMsi = "$bin\en-US\ZhukBit-$version-x64.msi"
$ruMsi = "$bin\ru-RU\ZhukBit-$version-x64.msi"
$msi = "$bin\ZhukBit-$version-x64.msi"
$mst = "$bin\1049.mst"
Copy-Item $enMsi $msi -Force
if (Test-Path $mst) { Remove-Item $mst -Force }

$wi = New-Object -ComObject WindowsInstaller.Installer
# Трансформация «английский → русский»
$ruDb = Invoke-ComMethod $wi 'OpenDatabase' @($ruMsi, 0)
$enDb = Invoke-ComMethod $wi 'OpenDatabase' @($enMsi, 0)
[void](Invoke-ComMethod $ruDb 'GenerateTransform' @($enDb, $mst))
[void](Invoke-ComMethod $ruDb 'CreateTransformSummaryInfo' @($enDb, $mst, 0, 0))
$ruDb = $null; $enDb = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()

# Встраиваем её потоком "1049": Windows Installer сам применяет встроенную трансформацию с кодом языка
# интерфейса Windows, если этот код перечислен в Template. На остальных языках остаётся английский.
$db = Invoke-ComMethod $wi 'OpenDatabase' @($msi, 1)
$view = Invoke-ComMethod $db 'OpenView' @('SELECT `Name`, `Data` FROM `_Storages`')
$rec = Invoke-ComMethod $wi 'CreateRecord' @(2)
Set-ComProp $rec 'StringData' @(1, '1049')
[void](Invoke-ComMethod $rec 'SetStream' @(2, $mst))
[void](Invoke-ComMethod $view 'Execute' @($rec))
[void](Invoke-ComMethod $view 'Modify' @(3, $rec)) # msiViewModifyAssign
[void](Invoke-ComMethod $view 'Close' $null)
[void](Invoke-ComMethod $db 'Commit' $null)
$view = $null; $db = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()

# Summary: языки пакета и бит «повышение прав не требуется».
# Пакет двойного назначения (только для себя / для всех): WiX 5 не ставит в Word Count бит 8, и без него Windows
# просит права администратора даже для установки «только для меня». При выборе «для всех» установщик по-прежнему
# запросит права (кнопка «Установить» со щитом).
$si = Get-ComProp $wi 'SummaryInformation' @($msi, 2)
Set-ComProp $si 'Property' @(7, 'x64;1033,1049')
$wordCount = [int](Get-ComProp $si 'Property' @(15))
Set-ComProp $si 'Property' @(15, ($wordCount -bor 8))
[void](Invoke-ComMethod $si 'Persist' $null)
$si = $null; $wi = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()

$dist = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item $msi $dist -Force
Write-Host "Готово: $dist\ZhukBit-$version-x64.msi" -ForegroundColor Green
