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
regular() { [ -f "$1" ] && [ ! -L "$1" ]; }
dir() { [ -d "$1" ] && [ ! -L "$1" ]; }
check_active() {
    for f in ./* ./.[!.]* ./..?*; do
        exists "$f" || continue
        case "$f" in
            ./.v1-archive-*|./.service-archive-*) dir "$f" || fail "Unexpected archive entry: $f" ;;
            ./.migration-complete|./.service-move-complete|./.restore-staging) fail "Reserved migration name: $f" ;;
            *) regular "$f" || fail "Unexpected journal entry: $f" ;;
        esac
    done
}
check_archive() {
    dir "$1" || fail "Unexpected archive directory: $1"
    for f in "$1"/* "$1"/.[!.]* "$1"/..?*; do
        exists "$f" || continue
        if [ "$f" = "$service/.restore-staging" ]; then
            dir "$f" || fail "Unexpected staging entry: $f"
        else
            regular "$f" || fail "Unexpected archive entry: $f"
        fi
    done
}
move_new() {
    ! exists "$2" || fail "Destination already exists: $2"
    mv -n -- "$1" "$2"
    ! exists "$1" || fail "Move did not finish: $1"
}
move_active() {
    # Preflight all collisions before moving any further files.
    for f in ./* ./.[!.]* ./..?*; do
        exists "$f" || continue
        case "$f" in ./.v1-archive-*|./.service-archive-*) continue ;; esac
        ! exists "$1/${f#./}" || fail "Destination already exists: $1/${f#./}"
    done
    for f in ./* ./.[!.]* ./..?*; do
        exists "$f" || continue
        case "$f" in ./.v1-archive-*|./.service-archive-*) continue ;; esac
        move_new "$f" "$1/${f#./}"
    done
}
[ -w . ] && [ -x . ] || fail 'Journal volume is not writable by app.'
check_active
case "$mode" in
    archive)
        ! exists "$service" || fail "Service archive already exists: $service (use a new ID)."
        if exists "$old"; then
            check_archive "$old"
            if regular "$old/.migration-complete"; then
                [ -s "$old/market.jsonl" ] || fail 'Completed legacy archive is missing market.jsonl.'
                echo "Legacy journal already archived in $old/"
                exit 0
            fi
        fi
        [ -s market.jsonl ] || [ -s "$old/market.jsonl" ] || fail 'No nonempty legacy market.jsonl.'
        for f in market.jsonl.*.round "$old"/market.jsonl.*.round; do
            ! exists "$f" || fail "Found service metadata ($f); refusing legacy archive."
        done
        exists "$old" || mkdir -- "$old"
        move_active "$old"
        [ -s "$old/market.jsonl" ] && ! exists market.jsonl || fail 'Legacy archive verification failed.'
        touch -- "$old/.migration-complete"
        echo "Legacy journal archived in $old/"
        ;;
    restore)
        check_archive "$old"
        regular "$old/.migration-complete" && [ -s "$old/market.jsonl" ] || fail "Missing complete legacy archive: $old"
        exists "$service" || mkdir -- "$service"
        check_archive "$service"
        if regular "$service/.migration-complete"; then
            echo "Legacy journal already restored; service journal retained in $service/"
            exit 0
        fi
        if ! regular "$service/.service-move-complete"; then
            move_active "$service"
            touch -- "$service/.service-move-complete"
        fi
        for f in "$old"/* "$old"/.[!.]* "$old"/..?*; do
            exists "$f" || continue
            [ "$f" = "$old/.migration-complete" ] && continue
            target=./${f##*/}
            if exists "$target"; then
                cmp -s -- "$f" "$target" || fail "Restored file differs from legacy archive: $target"
                continue
            fi
            staging=$service/.restore-staging
            exists "$staging" || mkdir -- "$staging"
            # Never expose a partial copy. Keep interrupted staging files for inspection.
            temp=$(mktemp "$staging/copy.XXXXXXXX")
            cp -p -- "$f" "$temp"
            cmp -s -- "$f" "$temp" || fail "Staged file differs from legacy archive: $f"
            move_new "$temp" "$target"
        done
        touch -- "$service/.migration-complete"
        echo "Legacy journal restored; service journal retained in $service/"
        ;;
esac
CONTAINER
