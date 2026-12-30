<div align="center">

<img src="docs/img/copertina.jpg" alt="Jellyfish, il media center e tracker hub" width="100%">

### Il media center di casa che cerca, richiede e scarica da sé

Guardare, chiedere e scaricare film e serie da **un solo server, un solo indirizzo, un solo accesso**.

![Licenza GPL-3.0](https://img.shields.io/badge/licenza-GPL--3.0-blue) ![Jellyfin 12.4](https://img.shields.io/badge/Jellyfin-12.4-00a4dc) ![Docker](https://img.shields.io/badge/Docker-compose-2496ed) ![Linux x64](https://img.shields.io/badge/Linux-x64-444)

[Finalità](#finalità) · [Cosa sostituisce](#che-cosa-sostituisce) · [Funzioni](#che-cosa-fa) · [Schermate](#schermate) · [Requisiti](#requisiti) · [Installazione](#installazione-passo-passo) · [Primo avvio](#primo-avvio) · [Limiti](#limiti-noti) · [Licenze](#crediti-e-licenze)

<sub>Le immagini con il logo grande sono illustrazioni generate con l'IA, non schermate reali. La conversione dei video in 4K dipende dalla scheda grafica e non è stata provata; nessuna fonte è configurata in partenza.</sub>

</div>

## Finalità

Chi si fa un server multimediale di solito mette insieme Jellyfin per guardare, Seerr per le richieste, Radarr e Sonarr per film e serie, Prowlarr per le fonti: cinque programmi, cinque pagine, cinque accessi e impostazioni da tenere allineate. **Jellyfish li riunisce in uno.**

È [Jellyfin](https://jellyfin.org) 12.4 con un plugin che porta al suo interno i motori di Radarr, Sonarr e Prowlarr, le richieste degli utenti nello stile di Seerr e un'interfaccia propria. Restano a parte, già previsti nell'installazione, solo **qBittorrent** (scarica) e **Byparr** (supera le verifiche anti-bot di alcuni siti).

```mermaid
flowchart LR
    U([Utenti e TV]) --> J
    subgraph J[Jellyfish]
        direction TB
        P[Libreria e riproduzione] --- R[Scopri e richieste]
        R --- M[Film, serie e fonti]
    end
    M --> Q[qBittorrent]
    M --> B[Byparr]
    Q --> D[(Film e serie)]
    D --> P
```

> Progetto personale e non ufficiale: non è affiliato a Jellyfin, Radarr, Sonarr, Prowlarr, Seerr o TMDB. Prima di usarlo leggi i [limiti noti](#limiti-noti) e l'[avviso sull'uso lecito](#uso-lecito).

<p align="center"><img src="docs/img/animazione.gif" alt="Animazione di presentazione di Jellyfish" width="640"></p>

## Che cosa sostituisce

Jellyfish nasce per **evitare di avere tanti piccoli software da far comunicare fra loro**: ognuno da installare, aggiornare e proteggere, con il suo indirizzo, il suo accesso e le chiavi da copiare da uno all'altro.

| Programma che avevi | Con Jellyfish |
|---|---|
| Jellyfin e la sua interfaccia web | **Sostituito**: è la base di Jellyfish, con un'interfaccia propria |
| Seerr / Jellyseerr / Overseerr (richieste) | **Sostituito**: «Scopri» e le richieste sono dentro |
| Radarr (film) | **Sostituito**: il suo motore gira dentro Jellyfish |
| Sonarr (serie) | **Sostituito**: il suo motore gira dentro Jellyfish |
| Prowlarr (fonti) | **Sostituito**: il suo motore gira dentro Jellyfish |
| qBittorrent (scarica i file) | **Resta**: è un contenitore a parte, avviato dalla stessa installazione e comandato da Jellyfish |
| FlareSolverr o Byparr (verifiche anti-bot) | **Resta**: Byparr è un contenitore a parte, usato da Jellyfish quando una fonte lo richiede |

In tutto, al posto di una fila di programmi collegati a mano, ci sono tre contenitori, una sola pagina e un solo accesso. Funzioni di altri programmi non elencati (per esempio la ricerca dei sottotitoli di Bazarr) non sono incluse.

## Che cosa fa

| | |
|---|---|
| 🎬 **Guardare** | Tutto ciò che fa Jellyfin: utenti, controllo parentale, conversione dei video, sottotitoli, ripresa. |
| 🔎 **Scopri** | Tendenze, popolari e in arrivo, generi, filtri, lista personale; si vede subito cosa c'è già. |
| 🙋 **Richieste** | Gli utenti chiedono un film o una stagione; approvi, rifiuti o approvi in automatico, con limiti per utente. |
| ⬇️ **Download automatici** | La versione migliore secondo i profili di qualità, a qBittorrent, poi rinominata e messa in libreria. |
| 🧭 **Fonti** | Dal catalogo di Prowlarr o con un indirizzo Torznab: aggiungi, modifica, prova, spegni, elimina. |
| ⚙️ **Un solo pannello** | Qualità, formati personalizzati, nomi dei file, dimensioni, ritardi. |
| 🔔 **Notifiche** | Avvisi su Telegram per le richieste. |
| 💾 **Copie** | Copia giornaliera delle basi di dati dei moduli. |

## Schermate

<img src="docs/img/dashboard.jpg" alt="Dashboard e lettore (illustrazione)" width="100%">

<img src="docs/img/tracker.jpg" alt="Fonti e richieste (illustrazione)" width="100%">


## Requisiti

- Un computer **Linux a 64 bit (x64)** con Docker 23 o successivo e Docker Compose v2. ARM non è provato.
- **Memoria**: 4 GB liberi, meglio 8. Nelle prove Jellyfin con i tre moduli occupava 270-400 MB a riposo; una libreria grande e la conversione dei video ne chiedono di più, e Byparr può arrivare a 2 GB.
- **Disco**: circa 20 GB liberi per compilare e conservare le immagini, più lo spazio per i video. È una stima, non una misura. Impostazioni e basi di dati vanno su un disco locale, non su una cartella di rete.
- **Rete**: la prima compilazione scarica immagini Docker, pacchetti e i sorgenti dei motori. Durante l'uso il server contatta TMDB, i servizi di metadati di Radarr e Sonarr, l'elenco delle definizioni di Prowlarr, le fonti che configuri e, se lo accendi, Telegram.
- Facoltativa: una scheda grafica Intel o AMD per convertire i video.

## Installazione passo passo

L'immagine si compila sul tuo server. La procedura con Docker è stata provata da zero (Docker Desktop, ambiente Linux x64): compilazione, procedura iniziale, moduli attivi e riavvio.

### 1. Prepara il server

Installa [Docker Engine con Compose](https://docs.docker.com/engine/install/) e git, poi controlla:

```bash
docker --version && docker compose version && git --version
```

### 2. Scarica Jellyfish

```bash
git clone https://github.com/RazorCopter/JellyFish.git jellyfish
cd jellyfish
```

### 3. Crea le cartelle

Qui `/srv/jellyfish`, ma va bene qualsiasi posto su un disco locale.

```bash
sudo mkdir -p /srv/jellyfish/dati/{jellyfin,cache,qbittorrent} /srv/jellyfish/media/{film,serie,download}
sudo chown -R "$(id -u):$(id -g)" /srv/jellyfish
```

### 4. Imposta `.env`

```bash
cd docker
cp .env.example .env
nano .env
```

| Voce | Cosa mettere |
|---|---|
| `PUID`, `PGID` | i numeri detti da `id -u` e `id -g` |
| `TZ` | il fuso orario, per esempio `Europe/Rome` |
| `DATI` | impostazioni e basi di dati, per esempio `/srv/jellyfish/dati` |
| `MEDIA` | film, serie e download insieme, per esempio `/srv/jellyfish/media`: così un file scaricato entra in libreria senza essere copiato |
| `PORTA`, `PORTA_TORRENT` | da cambiare solo se 8096 o 6881 sono occupate |

### 5. Compila e accendi

```bash
docker compose up -d --build
docker compose logs -f jellyfin      # Ctrl-C per uscire
```

La prima volta scarica immagini, pacchetti e sorgenti dei motori: serve un po' di pazienza. La guida estesa, con la soluzione dei problemi, è in **[docker/LEGGIMI.md](docker/LEGGIMI.md)**.

## Primo avvio

1. **Amministratore.** Apri `http://indirizzo-del-server:8096` **subito**, scegli la lingua e crea l'utente con una password robusta: finché la procedura non è finita, chi raggiunge la pagina può farlo al posto tuo.
2. **Librerie.** Aggiungi Film su `/media/film` e Serie su `/media/serie`.
3. **qBittorrent.** La password provvisoria dell'utente `admin` è in `docker compose logs qbittorrent`. Apri `http://localhost:8080` dal server (da un altro computer: vedi `QBITTORRENT_INDIRIZZO` in `.env`), cambiala e controlla che la cartella dei download sia `/downloads`.
4. **Collega il client**: *Pannello di controllo › Download*, poi **Salva**.

   | Campo | Valore |
   |---|---|
   | Server, porta | `qbittorrent`, `8080` |
   | Utente, password | quelli di qBittorrent |
   | Categorie di film e serie | `film`, `serie` |
   | Cartelle di film e serie | `/media/film`, `/media/serie` |
   | Percorso nel client → sul server | `/downloads` → `/media/download` |

5. **Anti-bot**: *Acquisizione › Risoluzione delle verifiche anti-bot*, indirizzo `http://byparr:8191/`, **Salva** e **Prova**.
6. **Fonti**: *Acquisizione › Aggiungi dal catalogo* (per i siti protetti spunta la verifica anti-bot), oppure un indirizzo Torznab con la sua chiave; poi **Prova**.
7. **Qualità e utenti**: scegli il profilo delle richieste in *Qualità*, crea gli utenti e i loro limiti.

Non esporre la porta direttamente su Internet: da fuori casa usa una VPN o un proxy con HTTPS.

## Aggiornamento

1. Fai una copia dei dati (sotto) e tieni da parte l'immagine in uso: `docker tag jellyfish:0.1.0 jellyfish:precedente`.
2. Prendi la versione nuova: `git pull` (con l'archivio, estrailo in una cartella **nuova** e portaci il tuo `.env`).
3. Dalla cartella `docker`: `docker compose up -d --build`.

Impostazioni e basi di dati restano. Per tornare indietro non basta il programma di prima, serve anche la copia dei dati fatta prima: i passi sono in [docker/LEGGIMI.md](docker/LEGGIMI.md).

## Copie

Ogni giorno Jellyfish copia da solo le basi di dati dei moduli e tiene le più recenti, in `jellyfin/data/jellyfish/copie` dentro la cartella dei dati. Non basta: quelle copie stanno sullo stesso disco e non comprendono utenti e cronologia di Jellyfin.

Ogni tanto, e prima di ogni aggiornamento, copia tutta la cartella dei dati a server fermo e porta l'archivio su un altro disco. Dalla cartella `docker`:

```bash
docker compose stop
sudo tar -C /srv/jellyfish/dati --exclude=./cache -czf "jellyfish-$(date +%Y%m%d).tar.gz" .
sudo chmod 600 jellyfish-*.tar.gz
docker compose start
```

L'archivio contiene password e chiavi: tienilo al sicuro. I video non sono compresi. Il ripristino è spiegato in [docker/LEGGIMI.md](docker/LEGGIMI.md).

## Limiti noti

- È un progetto giovane, provato su pochissime installazioni. L'interfaccia nuova è curata in italiano e inglese.
- Solo **torrent**, con qBittorrent; niente Usenet.
- **Non c'è un calendario** delle uscite. Mancano anche le pagine per lo stato dei moduli, per le copie e per l'importazione dagli altri programmi, che per ora si fa solo con le API o con un file.
- Serie anime, serie quotidiane e pacchetti di stagione completi sono provati solo in parte.
- Rispetto a Seerr mancano le richieste 4K separate, le segnalazioni di problemi e il motivo del rifiuto; le notifiche sono solo su Telegram.
- I titoli degli episodi possono non essere in italiano.
- Le app Jellyfin per telefono e TV dovrebbero funzionare, perché le API non cambiano, ma non sono state provate a fondo. Dentro le app native nome e icona restano quelli di Jellyfin.
- A ogni riavvio dall'interfaccia restano occupati circa 30 MB (circa 23 anche con il solo Jellyfin): si liberano riavviando il contenitore con `docker compose restart jellyfin`.
- Una chiave salvata per una fonte si può sostituire, ma non svuotare.

## Per chi sviluppa

| Cartella | Contenuto |
|---|---|
| `src/` | plugin e adattatori dei motori (.NET 10) |
| `web/` | interfaccia, derivata da jellyfin-web 12.4 |
| `patches/` | modifiche ai motori, applicate a versioni fissate |
| `docker/` | immagine, avvio e guida all'installazione |
| `tests/` | prove con servizi finti, senza uscire in rete (solo nel repository completo) |

## Crediti e licenze

Jellyfish nel suo insieme è distribuito con licenza **GPL-3.0**; la parte `web/`, presa da sola, resta GPL-2.0-or-later. Esiste grazie al lavoro di questi progetti:

| Progetto | Uso | Licenza |
|---|---|---|
| [Jellyfin](https://github.com/jellyfin/jellyfin) 12.4 | server, non modificato | GPL-2.0 |
| [jellyfin-web](https://github.com/jellyfin/jellyfin-web) 12.4 | base dell'interfaccia, modificata in `web/` | GPL-2.0-or-later |
| [Radarr](https://github.com/Radarr/Radarr) 7.1.2.11103 | motore dei film, con `patches/radarr` | GPL-3.0 |
| [Sonarr](https://github.com/Sonarr/Sonarr) 5 (sviluppo, commit `f8e9c8e`) | motore delle serie, con `patches/sonarr` | GPL-3.0 |
| [Prowlarr](https://github.com/Prowlarr/Prowlarr) 3.2.1.5871 | motore delle fonti, con `patches/prowlarr` | GPL-3.0 |
| [Seerr](https://github.com/seerr-team/seerr) 3.5.2 | aspetto e parte della logica di Scopri e Richieste | MIT |
| [qBittorrent](https://github.com/qbittorrent/qBittorrent) | programma separato | GPL-2.0-or-later |
| [Byparr](https://github.com/ThePhaseless/Byparr) | programma separato | GPL-3.0 |

Dati e immagini dei titoli vengono da [TMDB](https://www.themoviedb.org). Questo prodotto usa l'API di TMDB ma non è approvato né certificato da TMDB.

Il codice di Jellyfish, l'interfaccia modificata e tutte le patch sono in questo repository. I sorgenti di Radarr, Sonarr e Prowlarr non sono copiati qui: la compilazione li prende dai repository ufficiali, alle versioni indicate sopra, e vi applica le patch. Chi distribuisce Jellyfish già compilato, per esempio come immagine Docker, deve rispettare la GPL e quindi mettere a disposizione anche i sorgenti corrispondenti. Le licenze sono in `LICENSE`, in `web/LICENSE` e, componente per componente, in [docker/LICENZE.md](docker/LICENZE.md).

Il software è fornito senza alcuna garanzia.

## Uso lecito

Jellyfish organizza una raccolta personale e automatizza programmi che hanno molti usi legittimi. Non contiene e non fornisce film, serie o accessi a siti, e nessuna fonte è configurata in partenza.

Scarica e condividi solo ciò che hai il diritto di scaricare e condividere: opere di pubblico dominio, con licenza libera o per cui hai il permesso. Con i torrent, mentre scarichi di solito condividi anche. Rispetta le leggi del tuo paese e le regole dei siti che usi: la responsabilità è di chi configura e usa il server.
