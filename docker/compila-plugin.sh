#!/usr/bin/env bash
# Compila plugin e motori e ne compone la cartella, come tools/compila.sh e deploy/prod/installa.sh. Lo usa il Dockerfile.
# Uso, dalla radice e dopo tools/prepara-motori.sh: docker/compila-plugin.sh <cartella nuova> [sistema, es. linux-x64]
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
out=$1
rid=${2:-}
if [ -z "$rid" ]; then
    case $(uname -m) in
        x86_64) rid=linux-x64 ;;
        aarch64) rid=linux-arm64 ;;
        *) echo "processore non previsto: $(uname -m)" >&2; exit 1 ;;
    esac
fi
if [ -e "$out" ]; then echo "$out esiste gia'" >&2; exit 1; fi

# Gli analizzatori di stile falliscono fuori dai repository dei motori. NuGetAudit: un avviso di sicurezza pubblicato domani
# fermerebbe la compilazione delle stesse versioni di oggi, perche' i motori trattano gli avvisi come errori.
opts=(-c Release -v q -clp:ErrorsOnly -p:RunAnalyzers=false -p:EnforceCodeStyleInBuild=false -p:NuGetAudit=false)
dotnet build src/Jellyfish.Plugin "${opts[@]}"
dotnet build src/Jellyfish.Engine.Radarr -p:AssemblyVersion=7.1.2.11103 "${opts[@]}"
dotnet build src/Jellyfish.Engine.Prowlarr -p:AssemblyVersion=3.2.1.5871 "${opts[@]}"
dotnet build src/Jellyfish.Engine.Sonarr -p:AssemblyVersion=5.0.0.3190 "${opts[@]}"

for engine in Radarr Prowlarr Sonarr; do
    from=src/Jellyfish.Engine.$engine/bin/Release/net10.0
    to=$out/engines/${engine,,}
    mkdir -p "$to/runtimes"
    tar -C "$from" --exclude='./runtimes/*' --exclude='*.pdb' --exclude='*.xml' --exclude='*.exe' -cf - . | tar -C "$to" -xf -
    cp -r "$from/runtimes/$rid" "$to/runtimes/"
    if [ -f "$to/runtimes/$rid/native/ffprobe" ]; then
        cp "$to/runtimes/$rid/native/ffprobe" "$to/ffprobe"
        chmod 755 "$to/ffprobe" "$to/runtimes/$rid/native/ffprobe"
    fi
done
for name in Jellyfish.Contracts.dll Jellyfish.Host.dll Jellyfish.Plugin.dll Jellyfish.Plugin.deps.json meta.json; do
    cp "src/Jellyfish.Plugin/bin/Release/net10.0/$name" "$out/"
done
