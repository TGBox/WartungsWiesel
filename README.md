# WartungsWiesel

Eine portable Support-Diagnose-Anwendung für Windows 10 und Windows 11 (C# / .NET 10, WPF), mit der Support-Mitarbeiter per Fernwartung schnell die wichtigsten System- und Umgebungskennzahlen auf Kundensystemen auslesen können.

WartungsWiesel arbeitet **strikt lesend (Read-Only)**, startet ohne Administrator-Abfrage (`asInvoker`) und lässt sich als einzelne, eigenständige `.exe`-Datei ohne Installation beim Kunden ausführen.

---

## Funktionsumfang

### 7 parallele Diagnosemodule

Schnelle lokale Prüfungen starten beim Programmstart automatisch und aktualisieren die Oberfläche live, sobald ein Modul fertig ist:

1. **System & Ressourcen**
   - Windows-Version, DisplayVersion & Build-Nummer
   - CPU-Modell, logische Kerne & aktuelle Auslastung
   - Physischer Arbeitsspeicher (belegt / verfügbar)
   - Echte System-Laufzeit (Uptime) inkl. Hinweis auf aktivierten Windows-Schnellstart
   - Ausstehende Neustarts (`CBS`, `Windows Update`, `PendingFileRenameOperations`)
   - Top-5-Prozesse nach RAM und CPU
2. **Speicher & Dateisystem**
   - Alle Festplatten und Netzlaufwerke mit freiem Speicherplatz (GB und %)
   - Größe des Benutzer-Temp-Ordners (`%TEMP%`)
   - Rein lesende NTFS-ACL-Prüfung auf Schreibrechte (ohne Testdateien anzulegen)
   - Erkennung von Cloud-Sync-Verzeichnissen (z. B. OneDrive, Dropbox)
3. **Updates & Treiber**
   - Datum des letzten installierten Windows-Updates (`Win32_QuickFixEngineering` / Registry)
   - Lokale Offline-Prüfung des Windows Update Agents beim Start
   - *Auf bewussten Klick:* Online-Suche nach ausstehenden Windows-Updates
   - Fehlerhafte oder fehlende Gerätetreiber im Geräte-Manager (`Win32_PnPEntity`)
4. **Hilfsprogramme & Config**
   - Status konfigurierter Windows-Dienste und laufender Hilfsprozesse
   - Auslesen und Prüfen von Einstellungen aus Registry, JSON, INI und XML
   - Prüfung lokaler TCP-Ports (erwartete Dienste oder Port-Konflikte)
5. **Netzwerk & Tempo**
   - Aktive Netzwerkadapter, DNS-Server und VPN-Erkennung
   - System-Proxy-Konfiguration (`ProxyServer` / `AutoConfigURL`)
   - DNS-Auflösung, TCP-Latenz und TLS-Zertifikatsprüfung gegen konfigurierte Ziel-Server
   - *Auf bewussten Klick:* Download-Geschwindigkeitstest (HTTPS)
6. **Ereignisse & Sicherheit**
   - Kritische Anwendungs- und Systemfehler der letzten 72 Stunden (z. B. `.NET Runtime`, `Application Error`, `Disk`, `ntfs`, `Kernel-Power`, `BugCheck`)
   - Sicherheitsprotokoll (`Security` Event Log – bei Standardbenutzern klar als *„Admin-Rechte erforderlich“* markiert)
   - Antivirus-Status (`SecurityCenter2`) und Windows-Firewall-Profile
   - Systemzeit- und Zeitzonen-Abgleich per NTP / HTTPS-Date-Header
7. **Grafik, Runtimes & Logs**
   - Angeschlossene Monitore, Auflösungen und Per-Monitor-DPI-Skalierung
   - Grafikkarten, Treiberversion und Treiber-Alter
   - Installierte Runtimes (`.NET Desktop Runtime`, `.NET Framework 4.x`, `Visual C++ Redistributables`, `WebView2 Runtime`)
   - Logfile-Schnellansicht mit Fehlerzählung und Vorschau der letzten Zeilen

### Live-Monitor, Oberfläche, Export & Datenschutz

- **60-Sekunden-Live-Monitor:** Echtzeitverlauf (1-Sekunden-Intervall) für CPU, RAM, Datenträger-Aktivität und Netzwerkdurchsatz mit Pause/Fortsetzen-Funktion.
- **Oberfläche:** Sidebar-Dashboard mit Ampel-Übersicht (`OK`, `Info`, `Warnung`, `Kritisch`, `Admin-Rechte erforderlich`), Detailansichten je Kategorie, umschaltbares **Hell-/Dunkel-Design** sowie **Fenstermodus und Vollbildmodus** (`F11` bzw. `Esc` zum Verlassen).
- **Rechte & sichere Sprungmarken:** Optionaler Button **„Admin-Neustart“** zur bewussten Rechteerhöhung sowie direkte Sprungmarken zu integrierten Windows-Werkzeugen (Windows Update, Geräte-Manager, Dienste, Ereignisanzeige, Netzwerkverbindungen, Proxy-Einstellungen, Datum & Uhrzeit, Anzeige, Speicher, Windows-Sicherheit).
- **Berichte & Datenschutz-Modus:**
  - **Ticket kopieren:** Kompakte deutsche Markdown-Zusammenfassung in die Zwischenablage
  - **HTML-Bericht:** Eigenständige, offline lesbare HTML5-Datei
  - **Diagnose-ZIP:** Paket aus HTML-Bericht, Markdown-Bericht, JSON-Daten und eingesammelten Logfiles (bis 2 MB je Datei)
  - **Datenschutz-Modus:** Maskiert auf Wunsch Rechnername, Benutzername (inkl. `C:\Users\...`-Pfade), IPv4/IPv6-Adressen (außer `127.0.0.1` / `0.0.0.0`) und E-Mail-Adressen in Berichten und gezippten Logs.

---

## Projektstruktur

- `src/WartungsWiesel.Core/` – UI-freie Diagnose-Engine, Modelle, zentrale Konfiguration, Live-Monitor, Datenschutz-Maskierung und Berichts-Exporte
- `src/WartungsWiesel.App/` – WPF-Oberfläche (MVVM), Themes, Vektor-Icons, `SparklineChart`-Control und Manifest
- `tests/WartungsWiesel.Tests/` – Automatisierte xUnit-Testsuite
- `assets/WartungsWiesel.ico` – Anwendungs-Icon
- `WartungsWiesel.sln` – Visual-Studio-/dotnet-Projektmappe

---

## Firmenspezifische Konfiguration

Alle firmenspezifischen Schwellenwerte und Prüfregeln werden zentral in `src/WartungsWiesel.Core/Configuration/CompanyDiagnosticProfile.cs` gepflegt:

- `Thresholds`: Schwellenwerte für Speicherplatz, CPU, RAM, Uptime, Update-Alter, Latenz, Geschwindigkeit, Uhrzeitabweichung und Event-Log-Zeitraum
- `Services` & `Processes`: Zu prüfende Windows-Dienste und Hilfsprozesse
- `ConfigRules`: Registry-, JSON-, INI- und XML-Einstellungsprüfungen
- `Ports` & `Directories`: Erwartete lokale TCP-Ports sowie Schreibrechts-/Cloud-Sync-Prüfungen
- `Endpoints` & `SpeedTestUrl`: Eigene API-, Lizenz- oder Update-Server und Test-Download-URL
- `LogSources`: Log-Verzeichnisse und Dateimuster für die Schnellansicht und den ZIP-Export

Einträge mit `IsExamplePlaceholder: true` dienen als Vorlage und liefern lediglich einen `Info`-Hinweis, bis sie durch eure realen Pfade, Dienste und Endpunkte ersetzt werden.

---

## Entwicklung, Tests & Build

### Voraussetzungen

- Windows 10 oder Windows 11 (`win-x64`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (getestet mit SDK `10.0.400`)

### Befehle

```powershell
# Solution bauen (Release)
dotnet build WartungsWiesel.sln -c Release

# Automatisierte Tests ausführen
dotnet test WartungsWiesel.sln -c Release

# Anwendung direkt starten
dotnet run --project src/WartungsWiesel.App/WartungsWiesel.App.csproj

# Portable Single-File-EXE für den Support-Einsatz erzeugen
dotnet publish src/WartungsWiesel.App/WartungsWiesel.App.csproj -c Release -r win-x64 -o publish
```

Die fertige Einzeldatei liegt anschließend unter `publish\WartungsWiesel.exe` (Self-Contained, ohne separate .NET-Installation auf dem Kundenrechner lauffähig).

---

## Release-Workflow & Git-Hooks

Das Repository nutzt versionierte Git-Hooks unter `.githooks/` sowie einen automatischen GitHub-Actions-Release-Workflow unter `.github/workflows/release.yml`.

### Einmalige Aktivierung der Hooks nach dem Klonen

```powershell
git config core.hooksPath .githooks
```

### Ablauf über Feature-Branch & Pull Request auf `main`

1. Der lokale `pre-push`-Hook blockiert direkte Pushes auf `main`/`master`, prüft Markdown/JSON und führt bei Codeänderungen `dotnet test` aus (ohne SemVer-Rückfragen auf Feature-Branches).
2. Sobald ein Pull Request auf GitHub in **`main` gemergt** wird, startet automatisch der Workflow **Release WartungsWiesel EXE** (`.github/workflows/release.yml`).
3. Der Workflow ermittelt die nächste **SemVer-Version** automatisch:
   - Über PR-Labels (`major`, `minor`, `patch` oder `skip-release` zum Überspringen), sonst
   - anhand der Conventional Commits seit dem letzten Tag (`BREAKING CHANGE` / `!:` -> Major, `feat:` -> Minor, sonst Patch).
4. Nach erfolgreichem Build und Testlauf unter Windows 64-Bit taggt der Workflow automatisch `vX.Y.Z` und stellt **`WartungsWiesel.exe`** samt **`WartungsWiesel.exe.sha256`** sowohl als **GitHub Release Asset** (unter *Releases*) als auch als **Workflow-Artefakt** (unter *Actions*) zum Download bereit.
5. Alternativ lässt sich ein Release jederzeit manuell über GitHub Actions (**Run workflow** / `workflow_dispatch`) mit wählbarem Bump oder fester Versionsnummer anstoßen.

---

## Bekannte Einschränkungen & Hinweise

- **Standardbenutzer vs. Admin-Rechte:** Ohne Administratorrechte sind bestimmte Prüfungen (z. B. das Windows-Sicherheitsprotokoll oder Prozess-CPU-Zeiten geschützter Systemprozesse) eingeschränkt und werden entsprechend gekennzeichnet.
- **Keine automatischen Reparaturen:** WartungsWiesel verändert bewusst keine Kundensysteme, sondern unterstützt die Analyse und verlinkt auf die passenden Windows-Dialoge.
- **Code-Signing empfohlen:** In restriktiven Unternehmensumgebungen (SmartScreen, AppLocker, EDR) sollte die veröffentlichte `.exe` vor dem Einsatz beim Kunden digital signiert werden.

---

## Projektinformationen

- **Autor:** Daniel Rösch (`daniel.roesch91@gmail.com`)
- **Lizenz:** MIT
