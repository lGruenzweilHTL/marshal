---
icon: fa-solid fa-sliders
description: "/config/plugins.yaml enthält die Einstellungen deiner Plugins: Server-URLs, Secret-Namen und Werte."
---

# `plugins.yaml`

`/config/plugins.yaml` enthält die Einstellungen deiner [Plugins](plugins-format.md): Server-URLs, Secret-Namen und Werte. Die Datei ist optional. Marshal lädt sie ohne Neustart neu, und eine Änderung braucht keine neue Freigabe.

## Beispiel

```yaml [/config/plugins.yaml]
plugins:
  sunshade:
    connections:
      api:
        url: http://shades.lan/
        authSecret: sunshade_token
    settings:
      maxWind: 35
```

## Schlüssel

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `plugins.<id>.enabled` | Wahrheitswert | `true` | `false` schaltet das Plugin aus. Seine Freigabe bleibt. |
| `plugins.<id>.connections.<name>.url` | URL | keiner | Adresse des Servers, `http` oder `https`. Pflicht, wenn das Plugin die URL nicht festlegt, sonst nicht erlaubt. |
| `plugins.<id>.connections.<name>.authSecret` | Secret-Name | keiner | Secret, mit dem sich Marshal anmeldet. Pflicht, wenn die Verbindung eine Anmeldung braucht. |
| `plugins.<id>.connections.<name>.username` | Zeichenkette | keiner | Benutzername, nur für Basic-Authentifizierung. |
| `plugins.<id>.connections.<name>.certificateFingerprint` | Zeichenkette | keiner | SHA-256-Fingerabdruck des Serverzertifikats. Marshal akzeptiert dann nur dieses Zertifikat, auch ein selbst signiertes. |
| `plugins.<id>.settings.<key>` | je nach Plugin | vom Plugin | Wert einer Einstellung, die das Plugin deklariert. |

Die Namen der Verbindungen und Einstellungen stehen in der [`plugin.yaml`](plugins-format.md) des Plugins.

> [!TIP]
> Schreib Fingerabdrücke mit Doppelpunkten (`AB:CD:...`). 64 Hex-Ziffern ohne Doppelpunkte sehen aus wie Zugangsdaten, und Marshal lehnt die Datei ab.

## Validierung

Eine fehlerhafte Datei verhindert den Start. Nach einem gescheiterten Neuladen bleiben die vorherigen Werte aktiv.

- `plugins.<id> is not a plugin id; it must match [a-z][a-z0-9]*.`
- `plugins.proxmox is a plugin that is part of Marshal; configure it in the proxmox section of marshal.yaml.`
- `plugins.<id>.connections.<name>.url must be an absolute http or https URL.`
- `plugins.<id>.connections.<name>.authSecret must name a secret.`
- Unbekannte Schlüssel, ungültiges YAML und wörtliche Secrets werden abgelehnt.

Werte, die nicht zum Plugin passen, etwa Text für eine Zahl, machen nur dieses Plugin inaktiv. Dasselbe gilt für eine fehlende URL, einen fehlenden Secret-Namen oder eine fehlende Pflichteinstellung. Die Seite des Plugins unter **System > Konfiguration** nennt die Schlüssel.

Einstellungen für ein Plugin, das es nicht gibt, stehen an derselben Stelle und haben keine Wirkung.

## Verwandt

::: cards
- [Plugin-Format](plugins-format.md)
- [Ein Plugin schreiben](../guides/integrations/plugins.md)
- [Secrets](../guides/secrets.md)
:::
