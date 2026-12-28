# NotFramework

Framework für die modulare Entwicklung von SPA-Modulen und -Applikationen.

Die Kernidee: UI-Struktur (Forms, Layouts, etc.) wird **server-seitig deklariert** und als JSON-Modell an den Client gesendet. Der Client rendert daraus die Oberfläche — ohne dass Frontend-Code für jede neue UI geschrieben werden muss.

---

## Vision

```
┌─────────────────────────────────────────────────────┐
│                    Developer                        │
│  definiert Modell + UI-Deklaration (server-seitig)  │
└──────────────────────┬──────────────────────────────┘
                       │
                       ▼
┌─────────────────────────────────────────────────────┐
│                  .NET Backend                       │
│  - Business-Objekte (ORM via EF Core)               │
│  - UI-Modell generieren & als JSON serialisieren    │
│  - REST API                                         │
└──────────────────────┬──────────────────────────────┘
                       │ JSON (UI-Modell + Daten)
                       ▼
┌─────────────────────────────────────────────────────┐
│                React Frontend                       │
│  - empfängt JSON-Modell                             │
│  - rendert UI dynamisch daraus                      │
│  - keine manuellen UI-Komponenten pro Feature       │
└─────────────────────────────────────────────────────┘
```

---

## Technologie-Stack

| Schicht | Technologie |
|--------|-------------|
| Backend | .NET 10 |
| Datenpersistenz | Entity Framework Core |
| Datenbank | PostgreSQL (via Npgsql) |
| Frontend | React |
| Kommunikation | REST / JSON |

---

## Architektur

### Backend (`/Core`)

```
NotFramework.sln
└── Core/
    ├── NotModel/    – Business-Objekte, Metamodell (ClassInfo, PropertyInfo)
    ├── NotCore/     – Kern-Abstraktionen (ISession, ISessionFactory, IEntityBroker)
    ├── NotEFCore/   – EF Core Implementierung (Session, ModelDefinition, Mapping-Strategien)
    └── NotPgSql/    – PostgreSQL-Provider
```

**Kernprinzipien:**

- Alle Domain-Objekte erben von `BusinessObject` (mit `OID` als Primary Key)
- `ClassInfo` / `PropertyInfo` beschreiben das Metamodell typsicher — Basis für spätere visuelle Modellierung
- `ISession` / `IEntityBroker` kapseln alle Persistenzoperationen
- Inheritance-Mapping pluggbar: **TPH** (Table-per-Hierarchy) und **TPT** (Table-per-Type)
- Modelle können via `ModelDefinition.Include()` modular zusammengesetzt werden

**Geplant:**
- Das Datenmodell soll in einer späteren Ausbaustufe **visuell erstellt** werden können (Low-Code-Designer)

### Frontend

- React SPA
- Empfängt ein JSON-Modell vom Server
- Rendert UI-Elemente (Forms, Listen, etc.) **deklarativ** basierend auf dem Modell
- Kein manuelles Schreiben von UI-Code pro Feature nötig

---

## Aktueller Stand

> Stand: 2026-03-28 — früher Prototyp

### Implementiert

- [x] `BusinessObject` Basisklasse mit `OID`
- [x] `ClassInfo` / `PropertyInfo` Metamodell-Infrastruktur
- [x] Property-Typen: `String`, `Int`, `Bool`
- [x] `ISession`, `ISessionFactory`, `IEntityBroker` (Abstraktion)
- [x] `Session`, `SessionFactory`, `EntityBroker` (EF Core Implementierung)
- [x] `ModelDefinition` mit Modell-Komposition (`Include()`)
- [x] TPH- und TPT-Inheritance-Mapping-Strategien
- [x] PostgreSQL-Provider
- [x] `IWebNativeSupport` / `JsonWriter` (Stub für JSON-Serialisierung)
- [x] `Culture` / Lokalisierung (Grundstruktur)

### Noch offen / geplant

- [ ] REST API Layer (.NET — Endpunkte für UI-Modell + Daten)
- [ ] JSON UI-Modell-Definition (Schema für Forms, Listen, Navigation etc.)
- [ ] React Frontend (dynamisches Rendering aus JSON-Modell)
- [ ] Weitre PropertyInfo-Typen (DateTime, Decimal, Enum, Navigation/Reference)
- [ ] Query-Builder / LINQ-Integration über `ISession.Query<T>()`
- [ ] Visueller Modell-Designer (Low-Code, spätere Stufe)
- [ ] Unit Tests
- [ ] SQLite-Provider (für Tests)
- [ ] NuGet-Packaging

---

## Sample ausprobieren

Der Sample-Host (`Samples/NotFramework.Sample.Web`) liefert die UI-Endpunkte unter `/ui` und den Client unter `/` aus,
mit einer SQLite-Datei und Beispieldaten:

```
cd Samples/NotFramework.Sample.Web/ClientApp && npm install && npm run build
cd .. && dotnet run --urls http://localhost:5180
```

Mit `dotnet run -- --ui-files` liest der Host die UI-Dateien statt der kompilierten UI; `POST /ui/reload` zeigt
Änderungen dann ohne Neustart. Für die Client-Entwicklung: Host starten, dann im `ClientApp`-Ordner `npm run dev`
(leitet `/ui` an den Host weiter). Die wiederverwendbare Client-Bibliothek liegt in `Client/` (siehe `Client/README.md`).

## Datenbank: Update-Skripte

Eine Anwendung bringt ihre Datenbank mit SQL-Skripten auf den Stand des Modells: `SchemaUpdates/*.sql` neben der
`.notproject`-Datei, in der Reihenfolge ihrer Namen, jedes einmal (`__NotSchemaVersion` hält fest, welche gelaufen
sind). Der Build legt sie in die Modell-Assembly, `app.UpdateNotSchema()` führt beim Start die noch offenen in einer
Transaktion aus.

The designer writes the scripts: when the model is saved in the Model tab, it compares the model with
`SchemaUpdates/schema.json`, the schema the scripts lead to, and writes the next script if there are changes (it builds
the application for that). It does the same when the project's modules or languages change while it is open, and when asked with
"Update schema" in the Model tab, e.g. after changes to the YAML files by hand. Tables and columns are recognised by
their ids in the model (`cid`, the `id` of properties and associations), so a rename keeps their data. Changes that may
lose data are marked. SQL of your own (moving data, corrections) goes into such a script or into one of its own. In
Development the application warns at its start when the model has changes no script covers yet.

## Das Werkzeug `not` (Designer, Prüfung, KI-Agenten)

Der Designer ist ein .NET-Tool (`NotFramework.Tool`, Projekt `Designer/NotDesigner`). Der Workflow `tool` baut bei
jedem Push auf `main` und jedem Pull Request das Artefakt `not-tool-<version>`, bei einem Release zusätzlich
`not-tool-<version>.zip` am GitHub-Release. Entpacken, dann `install.cmd` (Windows) oder `bash install.sh` (macOS,
Linux). Voraussetzung: .NET SDK 10 und git.

```
not designer [projekt]   # Designer im Browser (installierbar als App); jeder Aufruf eine eigene Instanz, ein Projekt pro Tab
not validate [projekt]   # prüft das Projekt wie der Build
not mcp                  # MCP-Server für KI-Agenten (Claude Code, Copilot, ...)
not schemas [ordner]     # JSON-Schemas der Projektdateien (im Repo: Schemas/)
```

Ohne Installation, direkt aus dem Framework-Ordner (z.B. dem Submodul eines Projekts): `not.cmd` (Windows) oder
`./not.sh` (macOS, Linux) tun dasselbe wie `not`, etwa `Not\not.cmd designer .` im Ordner des Projekts. Sie bauen das
Werkzeug vorher (beim ersten Mal auch seinen Client, dafür braucht es Node.js); nichts muss gehostet oder veröffentlicht
sein. Die Ausgabe des Builds geht nach stderr, `not.cmd mcp` taugt also auch als MCP-Server.

Mehrere Designer laufen nebeneinander: Der erste nimmt Port 5190, jeder weitere einen freien. Ein Designer zeigt
mehrere Projekte gleichzeitig, eines pro Browser-Tab (das Projekt steht in der Adresse). Ändert ein Editor, ein
KI-Agent oder git die Dateien, lädt der Designer sie neu. Hat er selbst ungespeicherte Änderungen, weist er darauf
hin. Neue Projekte bringen `AGENTS.md`, die MCP-Konfiguration (`.mcp.json`, `.vscode/mcp.json`) und die
Schema-Zuordnung für VS Code mit. Während der Entwicklung am Framework: `dotnet run --project Designer/NotDesigner`
(der erste Build baut den Client; nach Änderungen daran in `ClientApp` `npm run build`, oder `npm run dev`). Nach einer Änderung an den Definitionen in
`Core/NotSchema` die Schemas neu schreiben: `dotnet run --project Designer/NotDesigner -- schemas`.

## Akzentfarbe

Die Akzentfarbe der Anwendung (Buttons, Links, Auswahl) setzt ein Layer oben in seiner UI-Datei, im Designer unter
Overview (für alle Themes) oder UI → Application (auch für einzelne):

```yaml
accent: teal                        # für alle Themes
accent: "#12b886"                   # eine eigene Farbe (in Anführungszeichen: # beginnt sonst einen Kommentar)
accent: { "": teal, dark: cyan }    # für das Dark Theme eine eigene
```

Ein Theme ohne eigene Farbe nimmt die für alle Themes (`""`); setzt kein Layer eine, gilt der Default des Clients (Blau).
Ein höherer Layer überschreibt: Setzt er die Farbe für alle Themes, gelten auch die Farben einzelner Themes aus den
Layern darunter nicht mehr; nennt er nur einzelne Themes, kommen sie dazu. Ob die Anwendung hell oder dunkel erscheint,
sagt ihr Client (`<NotApp colorScheme="dark" />` oder `"auto"`, siehe `Client/README.md`).

## Languages

The project file names the languages of the application, by code; the designer edits them under Overview:

```yaml
languages: [en, de, fr]
```

The first one is the invariant language, so there is always exactly one: texts without a language (`""` in the YAML
files, the main column of a localized property) are in it, and every other language falls back to it. The others follow
in the order the application shows them in: in the language switch of the client, in the tabs of a localized text and in
the designer. The project that is hosted decides; the languages of its modules do not count. Without `languages` it is
`[en, de]`.

`AddNotLayers` sets them (`LocalizationConfig`), and `app.UseNotLanguages()` answers requests in them; an older host has
`app.UseRequestLocalization(...)` with languages of its own there, to be replaced. A change needs a build and, for the
columns of localized properties, an update script, which the designer writes (a removed language's column goes, with its
texts). Another invariant
language does not translate or move any texts: those in the main column count as the new language, and the script drops
the column that language had until then. To keep its texts, move them in the script.

## Was ein Layer mitbringt: Module Services

Jeder Layer registriert in seinem Code, was er mitbringt: Module Services, Known Objects und Lookup-Filter. Der
Generator legt dafür pro Layer die Klasse `<Layer>Layer` im Namespace des Layers an; der Layer implementiert ihre
partielle Methode `Register` (die Templates legen sie unter `Logic/` an):

```csharp
static partial class ShopLayer
{
    static partial void Register(NotLayerBuilder layer) => layer
        .Known(typeof(ShopKnown))
        .Service<DocumentService>(s => s.Folder = "data/templates")
        .LookupFilter<Customer>("Active", q => q.Where(c => c.IsActive));
}
```

Der Host nimmt alles mit einer Zeile, ohne die Module einzeln zu kennen: `builder.Services.AddNotLayers<ShopLayers>()`
(die Klasse erzeugt der Generator für den obersten Layer). Jede Anwendung hat damit alles aus den Layern darunter, so
wie diese es festlegen.

Ein Module Service nennt sich selbst als den Service, der er ist:

```csharp
public class DocumentService : ModuleService<DocumentService>
{
    public string Folder { get; set; } = "templates";          // eine Einstellung: eine Property
    public Dictionary<string, string> Templates { get; } = new() { ["invoice"] = "invoice.docx" };

    public string PathOf(string name) => Path.Combine(Folder, Templates[name]);
}

public class ShopDocumentService : DocumentService                // derselbe Service, in einem höheren Layer
{
    public ShopDocumentService() => Templates["delivery-note"] = "delivery-note.docx";

    protected override ModuleServiceMerge Merge(DocumentService lower)
    {
        foreach (var (name, file) in Templates)
            lower.Templates[name] = file;
        return ModuleServiceMerge.Merge;
    }
}
```

- Registriert ein höherer Layer denselben Service noch einmal oder eine Ableitung davon (über beliebig viele Ebenen),
  ruft der Start `Merge(lower)` des höheren auf, typisiert auf den Service. Die Antwort entscheidet: `Replace` (der
  höhere tritt an die Stelle des unteren, auch in der Startreihenfolge; der Default), `Merge` (der höhere hat seinen
  Inhalt in den unteren gegeben, der bleibt) oder `Parallel` (beide laufen; nach dem Typ gefragt kommt der höhere,
  `GetServices` gibt beide). Derselbe Service zweimal im selben Layer ist ein Fehler.
- `Service<IMailService, SmtpMailService>()` registriert einen Service, der auch unter einer Schnittstelle zu holen ist.
- Ein Lookup-Filter mit demselben Namen in einem höheren Layer tritt an die Stelle des unteren.
- Known Objects werden nur angelegt, wenn sie fehlen, und nie geändert. Zwei mit demselben Schlüssel sind dasselbe
  Objekt: Der untere Layer legt es an, beide finden es.

Ein Module Service ist einmal pro Anwendung da und wird wie jeder Service geholt (`session.GetService<DocumentService>()`
oder im Konstruktor). Beim Start laufen erst die Update-Skripte, dann werden die Services erzeugt und zusammengeführt,
dann die fehlenden Known Objects angelegt, dann starten die Services in Layer-Reihenfolge (`StartAsync`, mit einer
System-Session); beim Beenden stoppen sie in umgekehrter Reihenfolge. Das alles ist fertig, bevor der Server Anfragen
annimmt. Für eigene Arbeit eines Services gibt `ISessionFactory.CreateSystem()` eine Session mit allen Rechten, auch
mitten in einem Request.

Die Einstellungen eines Services sind seine Properties. Sie setzen sich in dieser Reihenfolge zusammen, das Spätere
gewinnt:

1. die Defaults im Code,
2. die Setter beim Registrieren (`Service<DocumentService>(s => s.Folder = ...)`), für die Instanz dieses Layers,
3. die `settings:`-Dateien der Layer, in Layer-Reihenfolge, Wert für Wert (eine Liste als Ganzes):
   ```yaml
   Shop.Base.DocumentService:
     Folder: data/templates
   ```
4. die Konfiguration des Hosts unter `Not:Services:<voller Name>` (appsettings, Umgebungsvariablen, User Secrets),
   für alles, was davon abhängt, wo die Anwendung läuft.

Die Einstellungen stehen unter dem vollen Namen (mit Namespace) des Services und gelten für jede Instanz davon; sie
sind gesetzt, bevor `Merge` läuft. Eine Einstellung, die zu keinem Service oder zu keiner Property passt, stoppt den
Start.

### Module Services in Workflows

Logik in Code ruft ein Workflow über einen Module Service auf: Der Step `service` legt ihn in eine Variable, spätere
Steps rufen seine Methoden in Ausdrücken auf. So ersetzt oder ergänzt ein höherer Layer auch diese Logik, indem er den
Service ableitet.

```yaml
- service: { type: Sample.Product.ContactService, variable: contacts }
- set: { variable: count, value: contacts.Count(session) }
- message: { text: { ref: Sample.Base.Contact/Counted }, args: [count] }
```

Ob es den Service gibt, prüft der Start, wie die übrigen Ausdrücke. Events können ihn genauso nutzen.
