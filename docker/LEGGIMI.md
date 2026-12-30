# Jellyfish con Docker, installazione nuova

Tre contenitori: **jellyfin** (Jellyfin 12.4 con l'interfaccia di Jellyfish e i motori di Radarr, Sonarr e Prowlarr dentro),
**qbittorrent** (i download) e **byparr** (supera le verifiche anti-bot dei siti). Licenze: [LICENZE.md](LICENZE.md).

Serve un computer Linux a 64 bit con Docker (23 o successivo) e Compose 2. L'immagine si compila sul posto: la prima volta
scarica parecchio e richiede tempo. I comandi si danno da questa cartella (`docker/`).

## Primo avvio

1. Le cartelle e le impostazioni. `id -u` e `id -g` dicono i numeri da mettere in `PUID` e `PGID`.

   ```bash
   sudo mkdir -p /srv/jellyfish/dati/{jellyfin,cache,qbittorrent} /srv/jellyfish/media/{film,serie,download}
   sudo chown -R "$(id -u):$(id -g)" /srv/jellyfish
   cp .env.example .env      # e adattarlo
   ```

2. Compilare e accendere.

   ```bash
   docker compose build
   docker compose up -d
   docker compose logs -f jellyfin      # Ctrl-C per uscire
   ```

3. Aprire `http://server:8096` **subito**: finché la procedura iniziale non è finita, chiunque sia nella rete può creare
   l'amministratore. Come librerie indicare `/media/film` e `/media/serie`.

I moduli Film, Serie, Tracker e Richieste sono già accesi: le loro voci stanno nel Pannello di controllo, sotto **Contenuti**.
Non esporre la porta 8096 su Internet senza un proxy con https.

## Client di download

1. La password provvisoria di qBittorrent (utente `admin`) è nel suo registro: `docker compose logs qbittorrent`.
   Aprire `http://localhost:8080` (da un altro computer: vedi `QBITTORRENT_INDIRIZZO` in `.env`), scegliere una password propria
   e controllare che la cartella predefinita dei download sia `/downloads`.
2. In Jellyfish, Pannello di controllo > **Download** > *Client di download*:

   | Campo | Valore |
   |---|---|
   | Nome o indirizzo IP del server | `qbittorrent` |
   | Porta | `8080` |
   | Nome utente, password | quelli di qBittorrent |
   | Categoria dei film / delle serie | `film` / `serie` |
   | Cartella dei film | `/media/film` |
   | Cartella delle serie | `/media/serie` |
   | *Aggiungi un percorso*: nel client → su questo server | `/downloads` → `/media/download` |

3. **Salva**. Da qui in poi i titoli richiesti vengono scaricati davvero.

## Byparr e fonti

Pannello di controllo > **Acquisizione**:

1. *Risoluzione delle verifiche anti-bot*: indirizzo `http://byparr:8191/`, tempo massimo `60`, **Salva**, poi **Prova**.
2. *Aggiungi dal catalogo*: scegliere una fonte. Per i siti protetti spuntare «Usa la risoluzione delle verifiche anti-bot».

Ognuno risponde di ciò che cerca e scarica: usare fonti e contenuti permessi dalla legge.

## Copia di sicurezza

A contenitori fermi, così le basi di dati sono complete. L'archivio contiene password e chiavi: va protetto e tenuto su un altro disco.
Film, serie e download non sono compresi.

```bash
docker compose stop
sudo tar -C /srv/jellyfish/dati --exclude=./cache -czf "jellyfish-$(date +%Y%m%d).tar.gz" .
sudo chmod 600 jellyfish-*.tar.gz
cp .env env-copia
docker compose start
```

Jellyfish fa anche da sé una copia al giorno delle basi di dati dei moduli, in `dati/jellyfin/data/jellyfish/copie`. Non comprende
gli utenti e la cronologia di Jellyfin e sta sullo stesso disco: non sostituisce quella qui sopra.

## Ripristino

```bash
docker compose down
sudo mv /srv/jellyfish/dati /srv/jellyfish/dati-prima
sudo mkdir -p /srv/jellyfish/dati/cache
sudo tar -C /srv/jellyfish/dati --same-owner -xzpf jellyfish-AAAAMMGG.tar.gz
sudo chown "$(id -u):$(id -g)" /srv/jellyfish/dati /srv/jellyfish/dati/cache
docker compose up -d
```

Verificato che tutto funzioni, `dati-prima` si può cancellare.

## Aggiornamento

1. Fare la copia di sicurezza e tenere l'immagine in uso: `docker tag jellyfish:0.1.0 jellyfish:precedente`.
2. Estrarre la versione nuova in una cartella **nuova** (sopra la vecchia resterebbero file da non compilare) e portarci il proprio `.env`.
3. Da lì, in `docker/`: `docker compose build && docker compose up -d`.

All'avvio il plugin viene sostituito se è cambiato; impostazioni, basi di dati e altri plugin non si toccano.
Le versioni di Jellyfin, qBittorrent e Byparr sono fissate: non cambiano da sole e non vanno cambiate a mano, il plugin vale per Jellyfin 12.4.

Per tornare indietro: `docker compose down`, `docker tag jellyfish:precedente jellyfish:0.1.0`, poi il ripristino della copia fatta prima
(le basi di dati potrebbero essere già state convertite) e `docker compose up -d --no-build`.

## Se qualcosa non va

- `non puo' scrivere in /config`: `PUID` e `PGID` non corrispondono al proprietario delle cartelle.
- Manca **Contenuti** nel Pannello di controllo: `docker compose logs jellyfin | grep -i jellyfish`.
- Il file scaricato non arriva in libreria: controllare il percorso `/downloads` → `/media/download` e il proprietario di `media/`.

## Per chi sviluppa

`bash docker/esporta.sh <file.tar.gz>` prepara l'archivio da consegnare, senza storia né documenti di lavoro.
`bash tests/deploy/avvio_docker.sh` prova lo script di avvio senza docker. Processori ARM: previsti, mai provati.
