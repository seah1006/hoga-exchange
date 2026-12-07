#!/bin/sh
# Run from the Docker host after stopping Hoga. No network or root filesystem access.
set -eu
usage() { echo 'Usage: sh migrate_v1_to_service.sh {archive|restore} PROJECT RELEASE_IMAGE ARCHIVE_ID' >&2; exit 2; }
[ "$#" -eq 4 ] || usage
mode=$1 project=$2 image=$3 id=$4
case "$mode" in archive|restore) ;; *) usage ;; esac
case "$project" in ''|*[!a-z0-9_-]*|[-_]*) usage ;; esac
case "$id" in ''|*[!a-zA-Z0-9_-]*) usage ;; esac
case "$image" in hoga-exchange:*) ;; *) usage ;; esac
volume=${project}_journal
label=$(docker volume inspect --format '{{index .Labels "com.docker.compose.project"}}/{{index .Labels "com.docker.compose.volume"}}' "$volume")
[ "$label" = "$project/journal" ] || { echo "Unexpected volume labels: $volume" >&2; exit 1; }
running=$(docker ps -q --filter "volume=$volume")
[ -z "$running" ] || { echo "Stop all containers using $volume first." >&2; exit 1; }
docker run --rm -i --pull never --network none --mount "type=volume,source=$volume,target=/data/journal,volume-nocopy" \
    --user app --entrypoint sh "$image" -eu -s -- "$mode" "$id" <<'CONTAINER'
cd /data/journal
umask 077
mode=$1 id=$2
old=.v1-archive-$id
service=.service-archive-$id
fail() { echo "$*" >&2; exit 1; }
exists() { [ -e "$1" ] || [ -L "$1" ]; }
# Move ordinary files (including hidden files), not mount points or prior archives.
check_active() {
    for f in ./* ./.[!.]* ./..?*; do
        exists "$f" || continue
        case "$f" in
            ./.v1-archive-*|./.service-archive-*) [ -d "$f" ] && [ ! -L "$f" ] || fail "Unexpected archive entry: $f" ;;
            *) [ -f "$f" ] && [ ! -L "$f" ] || fail "Unexpected journal entry: $f" ;;
        esac
    done
}
move_active() {
    for f in ./* ./.[!.]* ./..?*; do
        exists "$f" || continue
        case "$f" in ./.v1-archive-*|./.service-archive-*) continue ;; esac
        mv -- "$f" "$1/"
    done
}
[ -w . ] && [ -x . ] || fail 'Journal volume is not writable by app.'
check_active
case "$mode" in
    archive)
        ! exists "$old" || fail "Archive already exists: $old (inspect; do not overwrite)."
        ! exists "$service" || fail "Service archive already exists: $service (use a new ID)."
        [ -s market.jsonl ] || fail 'No nonempty legacy market.jsonl.'
        for f in market.jsonl.*.round; do
            ! exists "$f" || fail "Found service metadata ($f); refusing legacy archive."
        done
        mkdir -- "$old"
        move_active "$old"
        [ -s "$old/market.jsonl" ] && ! exists market.jsonl || fail 'Legacy archive verification failed.'
        touch -- "$old/.migration-complete"
        echo "Legacy journal archived in $old/"
        ;;
    restore)
        [ -f "$old/.migration-complete" ] && [ -s "$old/market.jsonl" ] || fail "Missing complete legacy archive: $old"
        ! exists "$service" || fail "Service archive already exists: $service (inspect; do not overwrite)."
        for f in "$old"/* "$old"/.[!.]* "$old"/..?*; do
            exists "$f" || continue
            [ -f "$f" ] && [ ! -L "$f" ] || fail "Unexpected legacy archive entry: $f"
        done
        mkdir -- "$service"
        move_active "$service"
        for f in "$old"/* "$old"/.[!.]* "$old"/..?*; do
            exists "$f" || continue
            [ "$f" = "$old/.migration-complete" ] && continue
            cp -p -- "$f" .
        done
        cmp -s -- "$old/market.jsonl" market.jsonl || fail 'Restored legacy journal does not match archive.'
        touch -- "$service/.migration-complete"
        echo "Legacy journal restored; service journal retained in $service/"
        ;;
esac
CONTAINER
