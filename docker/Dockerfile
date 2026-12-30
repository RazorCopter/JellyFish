# Jellyfish: Jellyfin 12.4 con interfaccia propria e plugin con i motori di Radarr, Sonarr e Prowlarr.
# Il contesto e' la radice del repository: docker compose -f docker/compose.yaml build   (serve BuildKit, predefinito da Docker 23)
# Le immagini di partenza sono fissate per impronta; il numero di versione accanto serve solo a chi legge.

FROM node:24.12.0-bookworm-slim@sha256:7326fb2dbdce998edd72140946851be64ef4a643e8715e138ca467e8e9d92c99 AS interfaccia
WORKDIR /web
COPY web/package.json web/package-lock.json web/.npmrc ./
RUN npm ci --ignore-scripts
COPY web/ ./
RUN npm run build:production && test -s dist/index.html

FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS plugin
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /jellyfish
COPY tools/prepara-motori.sh tools/
COPY patches/ patches/
RUN bash tools/prepara-motori.sh
COPY Directory.Build.props global.json ./
COPY src/ src/
COPY docker/compila-plugin.sh docker/
# L'impronta dice a docker/avvio.sh se il plugin nella cartella dei dati e' quello di questa immagine.
RUN bash docker/compila-plugin.sh /uscita/plugin \
    && cd /uscita/plugin && find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum | sha256sum | cut -d' ' -f1 > /uscita/impronta \
    && mkdir /uscita/licenze && for m in radarr sonarr prowlarr; do cp /jellyfish/engines/$m/LICENSE* /uscita/licenze/$m-LICENSE; done

FROM jellyfin/jellyfin:12.4@sha256:fea863d0cd9ec445985d9c75fc6ed64e38a1d2766cf0c250a33d553f4fc1b771
COPY --from=plugin /uscita/ /opt/jellyfish/
COPY --from=interfaccia /web/dist/ /opt/jellyfish/web/
COPY LICENSE docker/LICENZE.md /opt/jellyfish/licenze/
COPY web/LICENSE /opt/jellyfish/licenze/web-LICENSE
COPY web/src/apps/modern/features/catalog/discover/LICENSE.seerr /opt/jellyfish/licenze/seerr-LICENSE
COPY patches/ /opt/jellyfish/licenze/patches/
COPY docker/avvio.sh /opt/jellyfish/
ENV JELLYFIN_WEB_DIR=/opt/jellyfish/web
LABEL org.opencontainers.image.title="Jellyfish" org.opencontainers.image.licenses="GPL-3.0-only"
ENTRYPOINT ["/bin/sh", "/opt/jellyfish/avvio.sh"]
