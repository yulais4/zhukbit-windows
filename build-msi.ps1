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
& $dotnet build "$PSScriptRoot\Installer\ZhukBit.Installer.wixproj" -c Release --nologo -v quiet `
    -p:ProductVersion=$version -p:PublishDir=$publish
if ($LASTEXITCODE -ne 0) { throw 'Ошибка сборки .msi' }

# Вызовы COM через InvokeMember — одинаково работают в Windows PowerShell 5.1 и в PowerShell 7
function Get-ComProp($obj, $name, $argList) { $obj.GetType().InvokeMember($name, 'GetProperty', $null, $obj, $argList) }
function Set-ComProp($obj, $name, $argList) { [void]$obj.GetType().InvokeMember($name, 'SetProperty', $null, $obj, $argList) }
function Invoke-ComMethod($obj, $name, $argList) { $obj.GetType().InvokeMember($name, 'InvokeMethod', $null, $obj, $argList) }

# Все строки запроса — массивы строк (числа тоже приходят текстом)
function Read-MsiRows($database, [string]$query) {
    $view = Invoke-ComMethod $database 'OpenView' @($query)
    [void](Invoke-ComMethod $view 'Execute' $null)
    $rows = New-Object System.Collections.ArrayList
    while ($rec = Invoke-ComMethod $view 'Fetch' $null) {
        $n = Get-ComProp $rec 'FieldCount' $null
        $row = @(for ($i = 1; $i -le $n; $i++) { [string](Get-ComProp $rec 'StringData' @($i)) })
        [void]$rows.Add($row)
    }
    [void](Invoke-ComMethod $view 'Close' $null)
    return ,$rows
}

# Запрос с параметрами ?: строки — StringData, целые — IntegerData
function Invoke-MsiQuery($database, [string]$query, [object[]]$params) {
    $rec = Invoke-ComMethod $script:wi 'CreateRecord' @($params.Count)
    for ($i = 0; $i -lt $params.Count; $i++) {
        if ($params[$i] -is [int]) { Set-ComProp $rec 'IntegerData' @(($i + 1), $params[$i]) }
        else { Set-ComProp $rec 'StringData' @(($i + 1), [string]$params[$i]) }
    }
    $view = Invoke-ComMethod $database 'OpenView' @($query)
    [void](Invoke-ComMethod $view 'Execute' @($rec))
    [void](Invoke-ComMethod $view 'Close' $null)
}

Write-Host '3/3 Русские тексты мастера...'
# Язык мастера выбирается в его первом окне (ZbLangDlg), поэтому трансформация не годится: её применяют до запуска.
# Вместо этого каждый текст окон, который у культур различается, переводится на свойство:
#   текст элемента -> "[ZbT12]", свойство ZbT12 = английский текст (по умолчанию),
#   кнопка OK окна ZbLangDlg при ZB_LANG = "ru" ставит ZbT12 = русский текст.
# Окна создаются после выбора языка и при создании подставляют свойства в текст. Длинные тексты делятся на части:
# аргумент события — не длиннее 255 символов. Описание в «Приложениях» (ARPCOMMENTS) ставится так же.
$bin = "$PSScriptRoot\Installer\bin\Release"
$enMsi = "$bin\en-US\ZhukBit-$version-x64.msi"
$ruMsi = "$bin\ru-RU\ZhukBit-$version-x64.msi"
$msi = "$bin\ZhukBit-$version-x64.msi"
Copy-Item $enMsi $msi -Force

$wi = New-Object -ComObject WindowsInstaller.Installer
$ruDb = Invoke-ComMethod $wi 'OpenDatabase' @([string]$ruMsi, 0)
$db = Invoke-ComMethod $wi 'OpenDatabase' @([string]$msi, 1)
$productName = (Read-MsiRows $db "SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = 'ProductName'")[0][0]
$ruCondition = 'ZB_LANG = "ru"'
$chunk = 200
$script:textCount = 0
$script:eventCount = 0

function Convert-ToSwitchable([string]$en, [string]$ru, [string]$where) {
    # Оформление {\Стиль} / {&Стиль} в начале остаётся в тексте элемента, в свойство уходит только сам текст
    $styleRe = '^((?:\{[\\&][^{}]*\})*)(.*)$'
    $mEn = [regex]::Match($en, $styleRe, 'Singleline'); $mRu = [regex]::Match($ru, $styleRe, 'Singleline')
    $style = $mEn.Groups[1].Value
    if ($mRu.Groups[1].Value -ne $style) { Write-Warning "${where}: разное оформление у языков, берётся английское" }
    # Значение свойства не форматируется повторно — [ProductName] подставляем сразу
    $bodyEn = $mEn.Groups[2].Value.Replace('[ProductName]', $productName)
    $bodyRu = $mRu.Groups[2].Value.Replace('[ProductName]', $productName)
    if ("$bodyEn$bodyRu" -match '[\[\]]') { Write-Warning "${where}: ссылки на свойства в тексте — остаётся английский"; return $null }

    $script:textCount++
    $name = "ZbT$($script:textCount)"
    $parts = [Math]::Max(1, [Math]::Max([Math]::Ceiling($bodyEn.Length / $chunk), [Math]::Ceiling($bodyRu.Length / $chunk)))
    $refs = ''
    for ($p = 0; $p -lt $parts; $p++) {
        $prop = if ($p -eq 0) { $name } else { "${name}_$p" }
        $refs += "[$prop]"
        $partEn = if ($bodyEn.Length -gt $p * $chunk) { $bodyEn.Substring($p * $chunk, [Math]::Min($chunk, $bodyEn.Length - $p * $chunk)) } else { '' }
        $partRu = if ($bodyRu.Length -gt $p * $chunk) { $bodyRu.Substring($p * $chunk, [Math]::Min($chunk, $bodyRu.Length - $p * $chunk)) } else { '' }
        # Пустое значение в таблице Property недопустимо — несуществующее свойство и так подставляется пустым
        if ($partEn) { Invoke-MsiQuery $db 'INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)' @($prop, $partEn) }
        Add-RuEvent "[$prop]" $(if ($partRu) { $partRu } else { '{}' })
    }
    return $style + $refs
}

function Add-RuEvent([string]$event, [string]$argument) {
    $script:eventCount++
    Invoke-MsiQuery $db 'INSERT INTO `ControlEvent` (`Dialog_`, `Control_`, `Event`, `Argument`, `Condition`, `Ordering`) VALUES (?, ?, ?, ?, ?, ?)' `
        @('ZbLangDlg', 'OK', $event, $argument, $ruCondition, [int]1)
}

# Заголовки окон
$ruTitles = @{}; foreach ($r in (Read-MsiRows $ruDb 'SELECT `Dialog`, `Title` FROM `Dialog`')) { $ruTitles[$r[0]] = $r[1] }
foreach ($r in (Read-MsiRows $db 'SELECT `Dialog`, `Title` FROM `Dialog`')) {
    if ($ruTitles[$r[0]] -eq $r[1]) { continue }
    $text = Convert-ToSwitchable $r[1] $ruTitles[$r[0]] "Dialog $($r[0])"
    if ($text) { Invoke-MsiQuery $db 'UPDATE `Dialog` SET `Title` = ? WHERE `Dialog` = ?' @($text, $r[0]) }
}

# Тексты элементов (у картинок и списков в Text не текст — пропускаем)
$skipTypes = 'Bitmap', 'Icon', 'VolumeCostList', 'ScrollableText', 'ProgressBar'
$ruTexts = @{}; foreach ($r in (Read-MsiRows $ruDb 'SELECT `Dialog_`, `Control`, `Text` FROM `Control`')) { $ruTexts["$($r[0])|$($r[1])"] = $r[2] }
foreach ($r in (Read-MsiRows $db 'SELECT `Dialog_`, `Control`, `Type`, `Text` FROM `Control`')) {
    if ($skipTypes -contains $r[2]) { continue }
    $ru = $ruTexts["$($r[0])|$($r[1])"]
    if ($ru -eq $r[3]) { continue }
    $text = Convert-ToSwitchable $r[3] $ru "Control $($r[0]).$($r[1])"
    if ($text) { Invoke-MsiQuery $db 'UPDATE `Control` SET `Text` = ? WHERE `Dialog_` = ? AND `Control` = ?' @($text, $r[0], $r[1]) }
}

# Подписи переключателей
$ruRadio = @{}; foreach ($r in (Read-MsiRows $ruDb 'SELECT `Property`, `Order`, `Text` FROM `RadioButton`')) { $ruRadio["$($r[0])|$($r[1])"] = $r[2] }
foreach ($r in (Read-MsiRows $db 'SELECT `Property`, `Order`, `Text` FROM `RadioButton`')) {
    $ru = $ruRadio["$($r[0])|$($r[1])"]
    if ($ru -eq $r[2]) { continue }
    $text = Convert-ToSwitchable $r[2] $ru "RadioButton $($r[0]).$($r[1])"
    if ($text) { Invoke-MsiQuery $db 'UPDATE `RadioButton` SET `Text` = ? WHERE `Property` = ? AND `Order` = ?' @($text, $r[0], [int]$r[1]) }
}

# Текстовые свойства — только перечисленные: у культур различаются и служебные (ProductCode, ProductLanguage)
foreach ($prop in @('ARPCOMMENTS')) {
    $q = "SELECT ``Value`` FROM ``Property`` WHERE ``Property`` = '$prop'"
    $en = (Read-MsiRows $db $q)[0][0]; $ru = (Read-MsiRows $ruDb $q)[0][0]
    if ($ru -and $ru -ne $en) { Add-RuEvent "[$prop]" $ru }
}

# Названия действий (таблица ActionText) есть только по-английски. Скрыть их строку условием нельзя — Windows Installer
# показывает её снова при каждом событии ActionText. Поэтому для русского мастера — копия окна без этой строки
# (ProgressDlgRu, PrepareDlgRu), а в InstallUISequence показывается одно из двух окон в зависимости от ZB_LANG.
function Copy-DialogForRu([string]$dialog, [string[]]$skipControls) {
    $copy = "${dialog}Ru"
    # Таблица -> номер поля с именем элемента (0 — нет такого поля)
    foreach ($t in @(@('Dialog', 0), @('Control', 2), @('ControlEvent', 2), @('ControlCondition', 2), @('EventMapping', 2))) {
        $keyColumn = if ($t[0] -eq 'Dialog') { 'Dialog' } else { 'Dialog_' }
        $view = Invoke-ComMethod $db 'OpenView' @("SELECT * FROM ``$($t[0])`` WHERE ``$keyColumn`` = '$dialog'")
        [void](Invoke-ComMethod $view 'Execute' $null)
        $records = @()
        while ($rec = Invoke-ComMethod $view 'Fetch' $null) {
            if ($t[1] -and $skipControls -contains (Get-ComProp $rec 'StringData' @($t[1]))) { continue }
            $records += $rec
        }
        [void](Invoke-ComMethod $view 'Close' $null)
        $insert = Invoke-ComMethod $db 'OpenView' @("SELECT * FROM ``$($t[0])``")
        [void](Invoke-ComMethod $insert 'Execute' $null)
        foreach ($rec in $records) {
            Set-ComProp $rec 'StringData' @(1, $copy)
            [void](Invoke-ComMethod $insert 'Modify' @(1, $rec)) # msiViewModifyInsert
        }
        [void](Invoke-ComMethod $insert 'Close' $null)
    }
    $row = (Read-MsiRows $db "SELECT ``Condition``, ``Sequence`` FROM ``InstallUISequence`` WHERE ``Action`` = '$dialog'")[0]
    $base = if ($row[0]) { "($($row[0])) AND " } else { '' }
    Invoke-MsiQuery $db 'UPDATE `InstallUISequence` SET `Condition` = ? WHERE `Action` = ?' @("${base}NOT ($ruCondition)", $dialog)
    Invoke-MsiQuery $db 'INSERT INTO `InstallUISequence` (`Action`, `Condition`, `Sequence`) VALUES (?, ?, ?)' @($copy, "$base$ruCondition", [int]$row[1])
}
Copy-DialogForRu 'ProgressDlg' @('ActionText', 'StatusLabel')
Copy-DialogForRu 'PrepareDlg' @('ActionText', 'ActionData')

[void](Invoke-ComMethod $db 'Commit' $null)
$ruDb = $null; $db = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()
Write-Host "   текстов: $($script:textCount), событий для русского: $($script:eventCount)"

# Бит «повышение прав не требуется» в Word Count.
# Пакет двойного назначения (только для себя / для всех): WiX 5 не ставит в Word Count бит 8, и без него Windows
# просит права администратора даже для установки «только для меня». При выборе «для всех» установщик по-прежнему
# запросит права (кнопка «Установить» со щитом).
$si = Get-ComProp $wi 'SummaryInformation' @([string]$msi, 1)
$wordCount = [int](Get-ComProp $si 'Property' @(15))
Set-ComProp $si 'Property' @(15, ($wordCount -bor 8))
[void](Invoke-ComMethod $si 'Persist' $null)
$si = $null; $wi = $null; [GC]::Collect(); [GC]::WaitForPendingFinalizers()

$dist = "$PSScriptRoot\dist"
New-Item -ItemType Directory -Force $dist | Out-Null
Copy-Item $msi $dist -Force
Write-Host "Готово: $dist\ZhukBit-$version-x64.msi" -ForegroundColor Green
