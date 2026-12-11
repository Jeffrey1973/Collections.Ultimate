#!/usr/bin/env bash
# Apply database updates (api/Db/migrations/*.sql) to production, after a verified backup.
#
# Run on the server, from the repo checkout:
#   cd /opt/collections~
#   git pull
#   bash ops/run-migration.sh api/Db/migrations/0032_account_complimentary_family.sql
#
# Several files run in the order given. It stops at the first error, and applies
# nothing unless the backup verified and was copied to /opt/cu/backups on the host.
# Each migration is written to be safe to run again.
set -euo pipefail
# Run as a file, start from the repo root. Piped in (bash -s), it must be started there.
if [ -f "${BASH_SOURCE[0]:-}" ]; then cd "$(dirname "${BASH_SOURCE[0]}")/.."; fi

DB=CollectionsUltimate
CONTAINER=cu-sqlserver
CONTAINER_BACKUP_DIR=/var/opt/mssql/backup
: "${HOST_BACKUP_DIR:=/opt/cu/backups}"

die() { echo "ERROR: $*" >&2; exit 1; }

[ $# -ge 1 ] || { echo "usage: $0 MIGRATION.sql [MORE.sql ...]" >&2; exit 2; }
[ -f .env ] && [ -d api/Db/migrations ] || die "run this from the repo root (the folder with .env)"
for f in "$@"; do
    [ -s "$f" ] || die "missing or empty: $f"
done

SA="$(grep '^SA_PASSWORD=' .env | cut -d= -f2- | sed -e 's/^"//' -e 's/"$//' -e "s/^'//" -e "s/'$//")"
[ -n "$SA" ] || die "SA_PASSWORD not found in .env"

# Every call must get its stdin from a file or /dev/null. docker exec -i otherwise reads
# this script's own stdin, so when the script is piped in (bash -s, bash <<EOF) the first
# query swallows the rest of the script and bash exits 0 without running it.
sql() { docker exec -i "$CONTAINER" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$SA" -C -b "$@"; }

numbers="$(for f in "$@"; do basename "$f" | cut -d_ -f1; done | paste -sd_ -)"
backup="before_${numbers}_$(date -u +%Y%m%dT%H%M%SZ).bak"

echo "== Backing up $DB to $HOST_BACKUP_DIR/$backup"
docker exec "$CONTAINER" mkdir -p "$CONTAINER_BACKUP_DIR"
sql -Q "BACKUP DATABASE $DB TO DISK='$CONTAINER_BACKUP_DIR/$backup' WITH COPY_ONLY, INIT, CHECKSUM" < /dev/null
sql -Q "RESTORE VERIFYONLY FROM DISK='$CONTAINER_BACKUP_DIR/$backup' WITH CHECKSUM" < /dev/null
mkdir -p "$HOST_BACKUP_DIR"
docker cp "$CONTAINER:$CONTAINER_BACKUP_DIR/$backup" "$HOST_BACKUP_DIR/"
[ -s "$HOST_BACKUP_DIR/$backup" ] || die "backup copy on the host is missing or empty"
ls -lh "$HOST_BACKUP_DIR/$backup"

for f in "$@"; do
    echo "== Applying $f"
    sql -d "$DB" < "$f"
done

echo "== Done: $# update(s) applied. Backup: $HOST_BACKUP_DIR/$backup"
