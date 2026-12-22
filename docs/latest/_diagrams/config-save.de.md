```mermaid
sequenceDiagram
%% Marshal: Konfigurationseditor, Datei speichern (deutsche Fassung von config-save.md)
%% KEEP UP TO DATE: must match the config editor (config-editing spec: ConfigEditor, file kinds, store and history).
%% Update it together with config-save.md in the same change (see docs/latest/diagrams/README.md).
%% Keep every message on one short line: the site draws sequence diagrams at build time, and multi-line labels overlap.
    actor Admin
    participant API
    participant Kind as Dateityp
    participant History as Verlauf
    participant Store as /config

    Admin->>API: Datei + Version
    API->>Store: Version vergleichen
    Store-->>API: gleich oder 409
    API->>Kind: Text prüfen
    Kind-->>API: ok oder 422
    API->>History: alte Datei kopieren
    API->>Store: Datei ersetzen
    API->>Kind: neu laden
    API-->>Admin: Version + Lade- oder Audit-Warnung
```
