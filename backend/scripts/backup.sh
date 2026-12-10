#!/usr/bin/env bash
# Ежедневная резервная копия базы с хранением 30 дней.
# Подключение — стандартные переменные PostgreSQL: PGHOST, PGPORT, PGUSER, PGDATABASE и PGPASSWORD или ~/.pgpass.
# Настройки: BACKUP_DIR (куда), KEEP_DAYS (сколько дней хранить), DATA_DIR (папка с фото и ключами, необязательно).
set -euo pipefail

BACKUP_DIR="${BACKUP_DIR:-./backups}"
KEEP_DAYS="${KEEP_DAYS:-30}"
: "${PGDATABASE:?Задайте PGDATABASE}"

umask 077
mkdir -p "$BACKUP_DIR"
stamp="$(date -u +%Y%m%d-%H%M%S)"
target="$BACKUP_DIR/weakstore-$stamp.dump"

# Сначала во временный файл: оборванная копия не должна выглядеть как готовая.
trap 'rm -f "$target.part"' EXIT
pg_dump --format=custom --no-owner --file="$target.part"
pg_restore --list "$target.part" > /dev/null
mv "$target.part" "$target"

if [[ -n "${DATA_DIR:-}" ]]; then
  tar -czf "$BACKUP_DIR/weakstore-$stamp-files.tgz" -C "$DATA_DIR" .
fi

# Старые копии удаляются только после успешной новой.
find "$BACKUP_DIR" -maxdepth 1 -type f \( -name 'weakstore-*.dump' -o -name 'weakstore-*-files.tgz' \) -mtime +"$KEEP_DAYS" -delete
echo "Готово: $target"
