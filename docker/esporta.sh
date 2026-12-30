#!/usr/bin/env bash
# Prepara l'archivio da dare a un'altra persona: solo cio' che serve a compilare e usare Jellyfish, dall'ultimo commit.
# Restano fuori la storia di git, i documenti di lavoro, le prove e gli script del server di chi sviluppa.
# Uso: docker/esporta.sh <file.tar.gz>
set -euo pipefail
out=$(realpath -m "$1")
cd "$(dirname "${BASH_SOURCE[0]}")/.."
if [ -n "$(git status --porcelain)" ]; then echo "ci sono modifiche non salvate in un commit: non entrerebbero nell'archivio" >&2; exit 1; fi
git -c core.autocrlf=false archive --format=tar.gz --prefix=jellyfish/ -o "$out" HEAD -- \
    .dockerignore .gitattributes .gitignore Directory.Build.props LICENSE docker global.json patches src tools/prepara-motori.sh web README.md docs/schermate/readme docs/img
echo "$out (commit $(git rev-parse --short HEAD))"
