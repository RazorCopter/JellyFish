# Jellyfish

Un solo server di casa per guardare film e serie, cercarli, richiederli e scaricarli.

Jellyfish è [Jellyfin](https://jellyfin.org) 12.4 con un plugin che porta al suo interno i motori di Radarr (film), Sonarr (serie) e Prowlarr (fonti), le richieste degli utenti nello stile di Seerr e un'interfaccia propria. Invece di cinque programmi, cinque pagine e cinque accessi ce n'è uno: chi guarda e chi amministra usano lo stesso indirizzo e lo stesso account. Il server resta compatibile con le API di Jellyfin.

Restano programmi a parte, già previsti nell'installazione, solo **qBittorrent** (scarica) e **Byparr** (supera le verifiche anti-bot di alcuni siti).

> Progetto personale e non ufficiale: non è affiliato a Jellyfin, Radarr, Sonarr, Prowlarr, Seerr o TMDB. Prima di usarlo leggi i [limiti noti](#limiti-noti) e l'[avviso sull'uso lecito](#uso-lecito).

![Pagina iniziale](docs/schermate/readme/01-home.png)

*Titoli, trame, locandine, utenti e fonti di tutte le schermate sono inventati.*

## Che cosa fa

- **Libreria e riproduzione**: tutto ciò che fa Jellyfin (utenti, controllo parentale, conversione dei video, sottotitoli, ripresa da dove si era rimasti).
- **Scopri**: tendenze, titoli popolari e in arrivo, generi, filtri, lista personale; su ogni locandina si vede se il titolo c'è già, è in arrivo o si può richiedere.
- **Richieste**: gli utenti chiedono un film o una stagione, l'amministratore approva o rifiuta. Per ogni utente si possono fissare limiti o l'approvazione automatica.
- **Ricerca e download automatici**: la versione migliore secondo i profili di qualità, inviata a qBittorrent, poi rinominata e aggiunta alla libreria. Si può anche scegliere la versione a mano.
- **Fonti**: si aggiungono dal catalogo di Prowlarr o con un indirizzo Torznab; si modificano, provano, spengono ed eliminano dalla stessa pagina.
- **Impostazioni in un solo pannello**: qualità, formati personalizzati, nomi dei file, dimensioni, ritardi.
- **Notifiche su Telegram** per le richieste.
- **Copie automatiche** giornaliere delle basi di dati dei moduli.
- **Importazione** da Radarr, Sonarr, Prowlarr e Seerr già in uso (per ora senza una pagina: vedi i limiti).

## Schermate

| | |
|---|---|
| **Scheda di un film** ![Scheda di un film](docs/schermate/readme/02-film.png) | **Scheda di una serie** ![Scheda di una serie](docs/schermate/readme/03-serie.png) |
| **Scopri** ![Scopri](docs/schermate/readme/04-scopri.png) | **Un titolo da richiedere** ![Titolo da richiedere](docs/schermate/readme/05-scheda-richiesta.png) |
| **Gestione delle richieste** ![Gestione delle richieste](docs/schermate/readme/06-richieste.png) | **Download in corso** ![Download in corso](docs/schermate/readme/07-download.png) |
| **Fonti** ![Fonti](docs/schermate/readme/08-acquisizione.png) | **Aggiungi dal catalogo** ![Aggiungi dal catalogo](docs/schermate/readme/09-catalogo.png) |
| **Profili di qualità** ![Profili di qualità](docs/schermate/readme/10-qualita.png) | |

## Requisiti

- Un computer **Linux a 64 bit (x64)** con Docker 23 o successivo e Docker Compose v2. ARM non è provato.
- **Memoria**: 4 GB liberi, meglio 8. Nelle prove Jellyfin con i tre moduli occupava 270-400 MB a riposo; una libreria grande e la conversione dei video ne chiedono di più, e Byparr può arrivare a 2 GB.
- **Disco**: circa 20 GB liberi per compilare e conservare le immagini, più lo spazio per i video. È una stima, non una misura. Impostazioni e basi di dati vanno su un disco locale, non su una cartella di rete.
- **Rete**: la prima compilazione scarica immagini Docker, pacchetti e i sorgenti dei motori. Durante l'uso il server contatta TMDB, i servizi di metadati di Radarr e Sonarr, l'elenco delle definizioni di Prowlarr, le fonti che configuri e, se lo accendi, Telegram.
- Facoltativa: una scheda grafica Intel o AMD per convertire i video.

## Installazione

La guida completa, con la soluzione dei problemi, è in **[docker/LEGGIMI.md](docker/LEGGIMI.md)**. In breve, dalla cartella di Jellyfish (archivio estratto o repository clonato):

```bash
# cartelle per dati e video: qui /srv/jellyfish, ma va bene qualsiasi posto
sudo mkdir -p /srv/jellyfish/dati/{jellyfin,cache,qbittorrent} /srv/jellyfish/media/{film,serie,download}
sudo chown -R "$(id -u):$(id -g)" /srv/jellyfish

cd docker
cp .env.example .env
nano .env                       # adattare utente, cartelle e porte
docker compose up -d --build    # la prima volta compila tutto: ci vuole un po'
```

In `.env`:

- `PUID` e `PGID`: il proprietario delle cartelle (li dicono `id -u` e `id -g`);
- `DATI`: impostazioni e basi di dati, nell'esempio `/srv/jellyfish/dati`;
- `MEDIA`: film, serie e download insieme, nell'esempio `/srv/jellyfish/media`; stando nella stessa cartella, un file scaricato può entrare in libreria senza essere copiato;
- le porte, se quelle iniziali sono occupate.

## Primo avvio

1. **Procedura iniziale di Jellyfin**. Apri `http://indirizzo-del-server:8096`, scegli la lingua e crea l'amministratore con una password robusta. Fallo subito: finché non è completata, chiunque raggiunga la pagina può farlo al posto tuo.
2. **Librerie**. Aggiungi una libreria Film e una Serie, sulle cartelle dentro `/media` (per esempio `/media/film` e `/media/serie`).
3. **Client di download**. qBittorrent al primo avvio scrive una password provvisoria nel suo registro (`docker compose logs qbittorrent`): entra nella sua pagina e cambiala. Poi in *Pannello di controllo › Download* indica:
   - server `qbittorrent`, porta `8080`, utente e password;
   - le stesse cartelle delle librerie per film e serie;
   - il percorso `/downloads` nel client, che su questo server è `/media/download`.
4. **Fonti**. In *Pannello di controllo › Acquisizione* scegli «Aggiungi dal catalogo», oppure inserisci un indirizzo Torznab con la sua chiave, e premi «Prova». Se una fonte ha una verifica anti-bot, aggiungi prima il risolutore con l'indirizzo `http://byparr:8191`.
5. **Qualità**. In *Qualità* scegli il profilo delle nuove richieste.
6. **Utenti**. Creali in *Utenti*; permessi e limiti delle richieste sono in *Richieste*.

Non esporre la porta direttamente su Internet: da fuori casa usa una VPN o un proxy con HTTPS. La pagina di qBittorrent si apre solo dal server stesso, se non cambi `.env`.

## Aggiornamento

1. Fai una copia dei dati (sotto) e tieni da parte l'immagine in uso: `docker tag jellyfish:0.1.0 jellyfish:precedente`.
2. Prendi la versione nuova: estrai l'archivio in una cartella **nuova** e portaci il tuo `.env`, oppure `git pull`.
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

Le schermate di questa pagina si rifanno con `python -B tests/interfaccia/leggimi.py .run/readme web/dist docs/schermate/readme` (serve Pillow).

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
