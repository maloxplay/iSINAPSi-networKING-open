# Contribuire a networKING / Contributing to networKING

Grazie per l'interesse! Thank you for your interest!

## Licenza, marchi e CLA / Licence, trademarks and CLA

- Il codice è **GPL-3.0-only** (file [LICENSE](LICENSE)). The code is **GPL-3.0-only**.
- Il nome «iSINAPSi | networKING» e il logo sono marchi riservati: vedi [TRADEMARKS.md](TRADEMARKS.md). The name and logo are reserved trademarks.
- **Ogni pull request richiede l'accettazione del [CLA](CLA.md).** Si accetta aggiungendo a ogni commit la riga `Signed-off-by: Nome Cognome <email>` (`git commit -s`) oppure scrivendo nella PR «Ho letto e accetto il CLA in CLA.md.».
  **Every pull request requires accepting the [CLA](CLA.md).** Accept it by adding `Signed-off-by: Your Name <email>` to every commit (`git commit -s`) or by writing “I have read and agree to the CLA in CLA.md.” in the PR.
- Ogni nuovo file sorgente inizia con / every new source file starts with: `// SPDX-License-Identifier: GPL-3.0-only`

## Requisiti / Requirements

- .NET SDK 10 (https://dotnet.microsoft.com/)
- Linux, Windows o macOS per compilare; l'app gira su Windows 10/11 x64 (anche macOS x64/arm64, non firmata).
- Per i test SSH live: un server OpenSSH locale (facoltativo: `SKIP_SSH_TESTS=1`).
- Per alcuni controlli dei PDF: `pdftotext` (poppler-utils), facoltativo.

## Compilare / Build

```bash
./build-check.sh          # compila l'app (Release): stampa solo OK o le righe di errore
./test.sh                 # test del nucleo, dell'interfaccia (Avalonia.Headless) e SSH live: OK o errori
SKIP_SSH_TESTS=1 ./test.sh
```

Pubblicazione portable / portable publish (Windows x64):

```bash
dotnet publish src/ISinapsiNetworking.csproj -c Release -r win-x64 -o publish/win-x64 -p:DebugType=none
```

Il risultato è un solo eseguibile `iSINAPSi-networKING.exe` (single-file, nessuna installazione). Al primo avvio crea accanto a sé la cartella dati portable.
The output is a single `iSINAPSi-networKING.exe` (single file, no installation). On first start it creates the portable data folder next to itself.

Pacchetto completo / full package: `./build.sh` (zip portable win-x64, osx-x64, osx-arm64 e SHA256SUMS in `release/<versione>/`; `WIN_ONLY=1` per il solo Windows).

## Struttura / Layout

| Cartella | Contenuto |
|---|---|
| `src/Core` | modelli, calcoli (subnet, VLAN, DHCP), sessioni, cartella dati portable |
| `src/Net` | scansione, qualità rete, speed test, Wi-Fi, prova cavo/link, client iperf3 scritto da zero, chiavi SSH |
| `src/Services` | scanner, trasporti SSH/Telnet/seriale del terminale, informazioni di rete |
| `src/Modules` | le sezioni dell'interfaccia (Avalonia) |
| `src/Report` | esportazioni CSV/HTML/PDF/XML nmap, grafici |
| `src/Platform` | codice specifico per Windows/macOS |
| `tests`, `uitests`, `tests/ssh` | test del nucleo, dell'interfaccia headless, SSH live |
| `tools` | script di supporto (icone, licenze di terze parti, pacchetto macOS, anteprime) |
| `packaging` | file inclusi nell'archivio portable |

## Regole del codice / Code rules

- Testi dell'interfaccia in italiano; i testi su più righe nei rapporti sono giustificati senza sillabazione.
- Nessuna azione di sistema all'avvio; i comandi che modificano il sistema partono solo da un clic, con conferma e UAC visibile.
- Niente PowerShell nascosto o codificato, niente `ExecutionPolicy Bypass` (c'è un test che lo controlla).
- Nuove dipendenze: solo con licenza compatibile con la GPL-3.0, da aggiungere a [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
- Prima della PR: `./build-check.sh` e `./test.sh` devono stampare `OK`.

---

iSINAPSi · developed by Manuele Cesarini overnext
