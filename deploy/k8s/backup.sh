#!/bin/bash
# Saves a copy of the database in /backups and keeps 14 days.
set -euo pipefail

file="/backups/storage-manager-$(date -u +%Y%m%d-%H%M%S).dump"
trap 'rm -f "$file.unfinished"' EXIT

pg_dump --format=custom --file="$file.unfinished"
# Fails if the file can't be read back
tables=$(pg_restore --list "$file.unfinished" | grep -c "TABLE DATA")
mv "$file.unfinished" "$file"
echo "Saved $file, $(stat -c %s "$file") bytes, $tables tables"

# Only after a new copy is saved, so the last ones stay if the backup stops working
find /backups -maxdepth 1 -name 'storage-manager-*.dump' -mtime +13 -print -delete
