#!/usr/bin/env bash
# Prende i sorgenti ufficiali dei motori, alle versioni fissate qui sotto, e applica le patch numerate. Rieseguibile.
# Uso: tools/prepara-motori.sh [cartella, predefinita engines]      (lo usa anche docker/Dockerfile)
set -euo pipefail
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
engines=${1:-$root/engines}

# motore | origine | tag ufficiale | commit del tag. Le versioni stanno anche in docker/compila-plugin.sh e tools/compila.sh.
sources='radarr|https://github.com/Radarr/Radarr.git|v7.1.2.11103|20851c9cdf742c91a2d2d44a025ff0bf5d86273b
sonarr|https://github.com/Sonarr/Sonarr.git|v5.0.0.3190|f8e9c8e6c363f4d8a225332f772afcff858f1109
prowlarr|https://github.com/Prowlarr/Prowlarr.git|v3.2.1.5871|51c6aab6474b4c24578b015a620e46743ea5d78b'

while IFS='|' read -r name url tag commit; do
    dir=$engines/$name
    if [ ! -e "$dir/.git" ]; then
        rm -rf "$dir.parte"
        mkdir -p "$dir.parte"
        git -C "$dir.parte" init -q
        # Le patch sono fatte su file con fine riga di Windows: con questa impostazione i sorgenti sono gli stessi anche su Linux.
        git -C "$dir.parte" config core.autocrlf true
        git -C "$dir.parte" fetch -q --depth 1 "$url" "refs/tags/$tag:refs/tags/$tag"
        git -C "$dir.parte" -c advice.detachedHead=false checkout -q "$tag"
        mv "$dir.parte" "$dir"
    fi
    found=$(git -C "$dir" rev-parse HEAD)
    if [ "$found" != "$commit" ]; then echo "$name: trovato il commit $found, atteso $commit ($tag)" >&2; exit 1; fi
    echo "$name $tag ($commit)"
    for patch in "$root/patches/$name"/*.patch; do
        if git -C "$dir" apply --reverse --check "$patch" 2>/dev/null; then echo "  gia' applicata: ${patch##*/}"; continue; fi
        git -C "$dir" apply --whitespace=nowarn "$patch"
        echo "  applicata: ${patch##*/}"
    done
done <<< "$sources"
