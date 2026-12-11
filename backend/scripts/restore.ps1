# Восстановление базы из копии, снятой backup.ps1 (Windows).
# Ничего не удаляет и не перезаписывает: восстанавливает только в новую или пустую базу, файлы — только в пустую папку.
# Подключение — стандартные переменные PostgreSQL: PGHOST, PGPORT, PGUSER и PGPASSWORD или %APPDATA%\postgresql\pgpass.conf.
# Пример: .\scripts\restore.ps1 -BackupFile .\backups\weakstore-20261211-020000.dump -Database shop_restored
param(
    [Parameter(Mandatory = $true)][string]$BackupFile,
    # Имя базы, в которую восстанавливать. Если такой нет, будет создана.
    [Parameter(Mandatory = $true)][string]$Database,
    # Папка с pg_restore.exe, если она не в PATH, например "C:\Program Files\PostgreSQL\18\bin".
    [string]$PgBin = "",
    # Куда распаковать фото и ключи из копии с тем же временем (необязательно).
    [string]$FilesTo = ""
)
$ErrorActionPreference = "Stop"

function Get-PgTool([string]$name) { if ($PgBin) { Join-Path $PgBin "$name.exe" } else { $name } }

function Invoke-Query([string]$db, [string]$sql) {
    $result = & (Get-PgTool "psql") -X -w -v ON_ERROR_STOP=1 -d $db -tAc $sql
    if ($LASTEXITCODE -ne 0) { throw "psql завершился с кодом $LASTEXITCODE." }
    return "$result".Trim()
}

if ($Database -cnotmatch '^[a-z_][a-z0-9_]{0,62}$') { throw "Имя базы: строчные латинские буквы, цифры и _." }
if (-not (Test-Path -LiteralPath $BackupFile -PathType Leaf)) { throw "Файл копии не найден: $BackupFile" }

$restore = Get-PgTool "pg_restore"
& $restore --list $BackupFile | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Копия не читается (pg_restore, код $LASTEXITCODE)." }

$zip = $null
if ($FilesTo) {
    $zip = $BackupFile -replace '\.dump$', '-files.zip'
    if ($zip -eq $BackupFile -or -not (Test-Path -LiteralPath $zip -PathType Leaf)) { throw "Рядом с копией нет архива файлов: $zip" }
    if ((Test-Path -LiteralPath $FilesTo) -and (Get-ChildItem -LiteralPath $FilesTo -Force | Select-Object -First 1)) {
        throw "Папка не пуста: $FilesTo. Укажите новую или пустую."
    }
}

if ((Invoke-Query "postgres" "select count(*) from pg_database where datname = '$Database'") -eq "0") {
    & (Get-PgTool "createdb") -w $Database
    if ($LASTEXITCODE -ne 0) { throw "createdb завершился с кодом $LASTEXITCODE." }
}
else {
    $tables = Invoke-Query $Database "select count(*) from pg_tables where schemaname not in ('pg_catalog', 'information_schema')"
    if ($tables -ne "0") { throw "В базе $Database уже есть таблицы ($tables). Укажите новую или пустую базу." }
}

# Одна транзакция: при любой ошибке база остаётся пустой, а не наполовину восстановленной.
& $restore -w --no-owner --exit-on-error --single-transaction "--dbname=$Database" $BackupFile
if ($LASTEXITCODE -ne 0) { throw "pg_restore завершился с кодом $LASTEXITCODE." }

if ($zip) { Expand-Archive -LiteralPath $zip -DestinationPath $FilesTo }

$restored = Invoke-Query $Database "select count(*) from pg_tables where schemaname not in ('pg_catalog', 'information_schema')"
Write-Output "Восстановлено в базу $Database, таблиц: $restored."
