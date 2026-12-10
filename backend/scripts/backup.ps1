# Ежедневная резервная копия базы с хранением 30 дней (Windows).
# Подключение — стандартные переменные PostgreSQL: PGHOST, PGPORT, PGUSER, PGDATABASE и PGPASSWORD или %APPDATA%\postgresql\pgpass.conf.
param(
    [string]$BackupDir = ".\backups",
    [int]$KeepDays = 30,
    # Папка с pg_dump.exe, если она не в PATH, например "C:\Program Files\PostgreSQL\18\bin".
    [string]$PgBin = "",
    # Папка с фото и ключами (необязательно).
    [string]$DataDir = ""
)
$ErrorActionPreference = "Stop"
if (-not $env:PGDATABASE) { throw "Задайте переменную PGDATABASE." }

$dump = if ($PgBin) { Join-Path $PgBin "pg_dump.exe" } else { "pg_dump" }
$restore = if ($PgBin) { Join-Path $PgBin "pg_restore.exe" } else { "pg_restore" }

New-Item -ItemType Directory -Force $BackupDir | Out-Null
$stamp = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmss")
$target = Join-Path $BackupDir "weakstore-$stamp.dump"
$part = "$target.part"

try {
    & $dump --format=custom --no-owner "--file=$part"
    if ($LASTEXITCODE -ne 0) { throw "pg_dump завершился с кодом $LASTEXITCODE." }
    & $restore --list $part | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Копия не читается (pg_restore, код $LASTEXITCODE)." }
    Move-Item $part $target
}
finally {
    if (Test-Path $part) { Remove-Item $part }
}

if ($DataDir) { Compress-Archive -Path (Join-Path $DataDir "*") -DestinationPath (Join-Path $BackupDir "weakstore-$stamp-files.zip") }

# Старые копии удаляются только после успешной новой.
$border = (Get-Date).AddDays(-$KeepDays)
Get-ChildItem $BackupDir -File |
    Where-Object { ($_.Name -like "weakstore-*.dump" -or $_.Name -like "weakstore-*-files.zip") -and $_.LastWriteTime -lt $border } |
    Remove-Item
Write-Output "Готово: $target"
