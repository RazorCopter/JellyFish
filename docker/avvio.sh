#!/bin/sh
# Avvio del contenitore: mette il plugin di questa immagine nella cartella di Jellyfin, se manca o e' un'altra versione, poi avvia Jellyfin.
# Sostituisce solo la cartella del programma (plugins/Jellyfish_*): impostazioni, basi di dati e copie non si toccano.
set -eu
umask 027
immagine=/opt/jellyfish
nome=Jellyfish_0.1.0.0
dati=${JELLYFIN_DATA_DIR:-/config}
plugins=$dati/plugins
impostazioni=$plugins/configurations/Jellyfish.Plugin.xml

errore() { echo "Jellyfish: $*" >&2; exit 1; }

mkdir -p "$plugins/configurations" 2>/dev/null && [ -w "$dati" ] && [ -w "$plugins" ] && [ -w "$plugins/configurations" ] ||
    errore "l'utente $(id -u):$(id -g) non puo' scrivere in $dati. Controllare PUID e PGID in .env e il proprietario della cartella dei dati."

if [ "$(cat "$plugins/$nome/.impronta" 2>/dev/null || true)" != "$(cat "$immagine/impronta")" ]; then
    # Si prepara fuori da plugins/, dove Jellyfin caricherebbe anche una copia a meta'. Interrotto qui, al prossimo avvio si rifa'.
    nuovo=$dati/.jellyfish-nuovo
    rm -rf "$nuovo"
    cp -r "$immagine/plugin" "$nuovo" || { rm -rf "$nuovo"; errore "copia del plugin non riuscita: c'e' spazio sul disco?"; }
    cp "$immagine/impronta" "$nuovo/.impronta"
    for vecchio in "$plugins"/Jellyfish_*; do
        if [ -d "$vecchio" ]; then rm -rf "$vecchio"; fi
    done
    mv "$nuovo" "$plugins/$nome"
    echo "Jellyfish: plugin installato in $plugins/$nome"
fi

# Prima installazione: i moduli nascono spenti e dall'interfaccia non si accendono. Un file che c'e' gia' non si tocca.
if [ ! -e "$impostazioni" ]; then
    if [ -e "$impostazioni.copia" ]; then
        cp "$impostazioni.copia" "$impostazioni.nuovo"
        echo "Jellyfish: mancavano le impostazioni, rimessa l'ultima copia buona"
    else
        printf '%s\n' '<?xml version="1.0" encoding="utf-8"?>' '<PluginConfiguration><EnableMovies>true</EnableMovies><EnableSeries>true</EnableSeries><EnableTracker>true</EnableTracker><EnableRequests>true</EnableRequests></PluginConfiguration>' > "$impostazioni.nuovo"
        echo "Jellyfish: moduli Film, Serie, Tracker e Richieste accesi"
    fi
    mv "$impostazioni.nuovo" "$impostazioni"
fi

exec /jellyfin/jellyfin "$@"
