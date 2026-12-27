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

Die Skripte schreibt der Designer (Overview → Database): Er vergleicht das Modell mit `SchemaUpdates/schema.json`,
dem Schema, zu dem die Skripte führen. Tabellen und Spalten erkennt er an ihren Ids im Modell (`cid`, Property- und
Assoziations-`id`), eine Umbenennung behält also ihre Daten. Änderungen, die Daten verlieren können, sind markiert.
Eigenes SQL (Daten umziehen, Korrekturen) kommt in ein Skript dazu oder in ein eigenes. Im Development warnt die
Anwendung beim Start, wenn das Modell Änderungen hat, für die es noch kein Skript gibt.
