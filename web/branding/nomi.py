"""Riapplica il nome visibile alle traduzioni (rieseguibile dopo un aggiornamento di jellyfin-web).

Uso, da web/:  python -I branding/nomi.py
Cambia solo i valori: chiavi, indirizzi e i rimandi al progetto Jellyfin restano come sono.
"""
import re
from pathlib import Path

# indicano il progetto originale: guide ai libri e ai film, progetto di traduzione
ESCLUSE = {"BookLibraryHelp", "LabelDisplayLanguageHelp", "MovieLibraryHelp"}
# grafie irregolari del nome del prodotto presenti in alcune lingue
VARIANTI = {"da.json": "JellyFin", "ga.json": "jellyfin"}
RIGA = re.compile(r'^(\s*"(?P<chiave>[^"]+)"\s*:\s*)(?P<valore>".*")(,?\r?\n?)$')
NOME = re.compile(r'(?<![/.\w])Jellyfin(?![\w-]*\.org)', re.ASCII)

totale = 0
for file in sorted((Path(__file__).resolve().parent.parent / "src" / "strings").glob("*.json")):
    righe = file.read_bytes().decode("utf-8").splitlines(keepends=True)
    for i, riga in enumerate(righe):
        m = RIGA.match(riga)
        # le chiavi Jellyfish* sono nostre e citano apposta i progetti originali
        if m and m["chiave"] not in ESCLUSE and not m["chiave"].startswith("Jellyfish"):
            valore, n = NOME.subn("Jellyfish", m["valore"])
            if file.name in VARIANTI:
                valore, k = re.subn(rf"(?<![/.\w]){VARIANTI[file.name]}(?![\w-]*\.org)", "Jellyfish", valore, flags=re.ASCII)
                n += k
            if n:
                righe[i] = m[1] + valore + m[4]
                totale += n
    file.write_bytes("".join(righe).encode("utf-8"))
print(f"{totale} sostituzioni")
