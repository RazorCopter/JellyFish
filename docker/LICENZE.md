# Licenze

Verifica del 30/12/2026 sui file delle versioni usate. È una lettura delle licenze, non un parere legale.

**Jellyfish nel suo insieme si distribuisce con licenza GPL-3.0** (`LICENSE` alla radice). La parte `web/`, presa da sola, resta GPL-2.0-or-later.

| Componente | Licenza | Dove è scritto | Come è usato |
|---|---|---|---|
| Jellyfin 12.4, server | GPL-2.0 il testo; i sorgenti dicono «GNU General Public License» senza versione | `LICENSE`, `AssemblyInfo.cs` | immagine ufficiale, non modificato |
| Pacchetti `Jellyfin.*` 12.4.0 (Controller, Model, …) | GPL-3.0-only | `.nuspec` di ogni pacchetto | il plugin è compilato con questi |
| jellyfin-web 12.4 | GPL-2.0-or-later | `web/package.json`, `web/LICENSE` | **modificato**: è `web/` |
| Radarr 7.1.2.11103 | GPL-3.0 | `LICENSE`, `README.md` | **modificato** (`patches/radarr`), dentro il plugin |
| Sonarr 5.0.0.3190 | GPL-3.0 | `LICENSE.md`, `README.md` | **modificato** (`patches/sonarr`), dentro il plugin |
| Prowlarr 3.2.1.5871 | GPL-3.0 | `LICENSE`, `README.md` | **modificato** (`patches/prowlarr`), dentro il plugin |
| Seerr 3.5.2 | MIT, Copyright (c) 2020 sct | `LICENSE` | alcune parti riprese in `web/` e in `SeerrTiles.cs`, con l'avviso |
| ffprobe (Openur.FFprobeStatic 9.1.0.534) | LGPL-3.0-or-later; il pacchetto non lo dichiara | testo e opzioni di compilazione dentro il programma (`--enable-version3`, senza `--enable-gpl`) | programma a sé, chiamato dai motori |
| qBittorrent 5.3.2 | sorgente GPL-2.0-or-later, programma GPL-3.0-or-later, con eccezione | `COPYING` | contenitore a parte, non modificato |
| Byparr 3.1.1 | GPL-3.0 | `LICENSE` nel repository ufficiale (letto in rete, ramo `main`) | contenitore a parte, non modificato |

## Sono compatibili?

Sì, distribuendo l'insieme con la **GPL-3.0**:

- Radarr, Sonarr e Prowlarr sono caricati nello stesso processo del plugin e ne fanno un'unica opera: la loro licenza decide per tutti.
- I pacchetti `Jellyfin.*` sono dati dal progetto Jellyfin stesso con GPL-3.0-only: il plugin è sullo stesso piano.
- jellyfin-web è «versione 2 o successiva», quindi può stare in un insieme GPL-3.0.
- Il solo punto non lineare è il file `LICENSE` del server, che ha il testo della versione 2. I sorgenti non indicano una versione, e in quel caso
  la GPL-2.0 (punto 9) lascia scegliere qualunque versione pubblicata; i pacchetti NuGet dello stesso codice confermano la 3.
- MIT, BSD, Apache-2.0, MPL-2.0, PostgreSQL e LGPL-3.0 si possono unire alla GPL-3.0. Apache-2.0 **non** è compatibile con la sola GPL-2.0:
  un altro motivo per non usarla per l'insieme.
- qBittorrent e Byparr sono programmi separati, che parlano in rete: ognuno resta con la sua licenza.

Librerie dentro il plugin (dai `.nuspec`): 52 MIT; Apache-2.0 (Dapper, FluentMigrator, FluentValidation, NLog.Layouts.ClefJsonLayout); BSD (NLog, Polly);
MPL-2.0 (IPAddressRange); PostgreSQL (Npgsql); MIT nel file (MonoTorrent, Mono.Nat, ReusableTasks, Equ); pubblico dominio (SQLite, System.Data.SQLite).
**SixLabors.ImageSharp 3.1.12** ha una licenza divisa: vale la Apache-2.0 perché è usato in un programma open source; in un prodotto chiuso potrebbe servire
quella a pagamento.

## Cosa bisogna dare con il programma

- **Dando i sorgenti** (l'archivio di `esporta.sh`): `LICENSE`, `web/LICENSE`, `LICENSE.seerr`, questo file, le patch. Ci sono già. I sorgenti ufficiali
  dei motori si scaricano ai commit scritti in `tools/prepara-motori.sh`.
- **Dando l'immagine già compilata** (registro, `docker save`): insieme vanno dati i **sorgenti corrispondenti**, cioè lo stesso archivio di `esporta.sh`
  e i sorgenti dei tre motori a quei commit. Il testo delle licenze e le patch sono già nell'immagine, in `/opt/jellyfish/licenze`. L'immagine contiene
  anche tutto ciò che c'è in quella ufficiale di Jellyfin (Debian, ffmpeg, driver grafici), con le rispettive licenze, qui non esaminate.
- Chi riceve può usare, modificare e ridistribuire con la stessa licenza: non si possono aggiungere divieti. Nessuna garanzia.
- Non togliere gli avvisi di copyright e la pagina «Informazioni», che elenca i progetti di origine.

## Avviso di modifica

Jellyfish è una versione modificata, non ufficiale e non sostenuta da Jellyfin, Radarr, Sonarr, Prowlarr o Seerr. Modifiche dal 29 al 30 dicembre 2026:

- **web/**: interfaccia propria derivata da jellyfin-web 12.4 (nome, aspetto, catalogo, richieste, impostazioni dei moduli).
- **Radarr e Sonarr**: caricamento dentro il plugin, ffprobe accanto al motore, migrazioni con la SQLite del motore, torrent presi dall'indexer interno, limite
  alle risposte, controllo degli indirizzi nei download, comandi che non trattengono la chiusura.
- **Prowlarr**: YamlDotNet 18.1.2 e le stesse modifiche, tranne ffprobe e torrent.

## Non verificato

Le licenze di ogni libreria JavaScript unita nelle pagine: `package-lock.json` dichiara quasi solo MIT, ISC, BSD, Apache-2.0, MPL-2.0, OFL-1.1 (caratteri) e
LGPL (`@jellyfin/libass-wasm`), ma circa cento voci non hanno il campo licenza. I marchi e i loghi dei progetti, che la GPL non concede.
