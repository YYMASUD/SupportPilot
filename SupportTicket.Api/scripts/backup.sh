#!/usr/bin/env bash
set -euo pipefail
DB_PATH="${1:-/data/supportpilot.db}"
BACKUP_DIR="${2:-/backups}"
STAMP="$(date +%Y%m%d-%H%M%S)"
mkdir -p "$BACKUP_DIR"
if [ ! -f "$DB_PATH" ]; then
  echo "Database not found: $DB_PATH" >&2
  exit 1
fi
sqlite3 "$DB_PATH" ".backup '$BACKUP_DIR/supportpilot-$STAMP.db'"
gzip "$BACKUP_DIR/supportpilot-$STAMP.db"
find "$BACKUP_DIR" -name 'supportpilot-*.db.gz' -mtime +14 -delete
echo "Backup created: $BACKUP_DIR/supportpilot-$STAMP.db.gz"
