```mermaid
sequenceDiagram
%% Marshal: config editor, saving a file
%% KEEP UP TO DATE: must match the config editor (config-editing spec: ConfigEditor, file kinds, store and history).
%% Update it together with config-save.de.md in the same change (see docs/latest/diagrams/README.md).
%% Keep every message on one short line: the site draws sequence diagrams at build time, and multi-line labels overlap.
    actor Admin
    participant API
    participant Kind as File kind
    participant History
    participant Store as /config

    Admin->>API: file + version
    API->>Store: compare version
    Store-->>API: same, or 409
    API->>Kind: validate text
    Kind-->>API: ok, or 422
    API->>History: copy old file
    API->>Store: replace file
    API->>Kind: reload
    API-->>Admin: version + reload or audit warning
```
