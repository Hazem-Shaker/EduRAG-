# RAG — Document & SQL Server Chat (ASP.NET Core)

A **retrieval-augmented generation (RAG)** web app built with **ASP.NET Core**, **MongoDB**, **OpenAI** (via **Semantic Kernel**), and optional **MongoDB Atlas Vector Search**. You can ground answers on **uploaded documents** or on an **educational SQL Server database** (schema + sampled rows), with a conversational UI, sidebar history, and markdown-rendered replies.

---

## Table of contents

- [Features](#features)
- [Architecture](#architecture)
- [Tech stack](#tech-stack)
- [Prerequisites](#prerequisites)
- [Configuration](#configuration)
- [How it works](#how-it-works)
- [Project structure](#project-structure)
- [Running locally](#running-locally)
- [API & routes](#api--routes)
- [MongoDB data model](#mongodb-data-model)
- [Atlas vector search](#atlas-vector-search)
- [SQL Server indexing](#sql-server-indexing)
- [Security & privacy](#security--privacy)
- [Troubleshooting](#troubleshooting)

---

## Features

| Area | Description |
|------|-------------|
| **Dual source** | New chat screen: **upload** a file **or** **start a database chat** (no file). |
| **Document RAG** | Extract text from `.txt`, `.md`, `.csv`, `.log`, `.pdf`, `.docx`; chunk; embed; store in MongoDB; answer with context. |
| **Database RAG** | Read SQL Server `INFORMATION_SCHEMA` (tables, columns, PK, FK) plus **optional row samples** per table; chunk and embed like documents. |
| **Vector retrieval** | Per-conversation chunk retrieval: **Atlas `$vectorSearch`** when configured, otherwise **in-memory cosine** over that conversation’s chunks. |
| **Chat UI** | Sidebar conversation list, composer (Enter to send, Shift+Enter newline), markdown + sanitization, optional **retrieval similarity** line on assistant messages when stored. |
| **Persistence** | Conversations and messages in MongoDB; uploads on disk under `Data/Uploads/{conversationId}/`. |

---

## Architecture

```mermaid
flowchart TB
  subgraph ui [Browser]
    Shell[Rag Shell view]
  end
  subgraph app [ASP.NET Core]
    RC[RagController]
    DIS[DocumentIngestionService]
    SIS[SqlSchemaIngestionService]
    CIS[ChunkIndexService]
    RCS[RagChatService]
  end
  subgraph external [External services]
    OAI[OpenAI Chat + Embeddings]
    SQL[(SQL Server)]
  end
  subgraph data [Data]
    M[(MongoDB)]
    Disk[Data/Uploads]
  end
  Shell --> RC
  RC --> DIS
  RC --> SIS
  DIS --> Disk
  DIS --> CIS
  SIS --> SQL
  SIS --> CIS
  CIS --> OAI
  CIS --> M
  RCS --> OAI
  RCS --> M
  RCS --> SQL
```

**Request flow (chat message):** user message → embed query → retrieve top‑K chunks for that **conversation** → build system prompt with context → LLM reply → persist user + assistant messages (assistant may store **similarity percents** per chunk when present).

---

## Tech stack

- **.NET** (target `net10.0`) — web app, MVC + Razor
- **MongoDB.Driver** — `conversations`, `document_chunks`
- **SemanticKernel** — OpenAI chat completion + text embeddings
- **Microsoft.Data.SqlClient** — schema + data sampling for educational DB
- **PdfPig** — PDF text extraction
- **DocumentFormat.OpenXml** — DOCX text extraction
- **Bootstrap 5** — layout, offcanvas sidebar
- **marked + DOMPurify** (CDN) — client-side markdown for assistant bubbles

---

## Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) matching the project (e.g. 10.x)
- **MongoDB** (local or Atlas) — connection string required at startup
- **OpenAI API key** — required at startup
- **SQL Server** — optional; only if you use **Educational database** chat (`ConnectionStrings:EducationalSql`)
- **MongoDB Atlas Vector Search** — optional; if `Rag:AtlasVectorSearchIndex` is set, you need a matching vector index on `document_chunks` (see below)

---

## Configuration

### Files

| File | Purpose |
|------|---------|
| `appsettings.json` | Non-secret defaults (empty connection strings / API key placeholders). |
| `appsettings.Development.json` | Development logging overrides. |
| `appsettings.Secrets.json` | **Local secrets** — loaded in `Program.cs`, **gitignored**. Copy from `appsettings.Secrets.example.json`. |

### Required secrets (`appsettings.Secrets.json` or User Secrets)

```json
{
  "ConnectionStrings": {
    "MongoDB": "mongodb+srv://... or mongodb://..."
  },
  "OpenAI": {
    "ApiKey": "sk-..."
  }
}
```

### Optional: SQL Server (database chat)

```json
"ConnectionStrings": {
  "EducationalSql": "Server=...;Database=...;User Id=...;Password=...;Encrypt=True;TrustServerCertificate=False"
}
```

Use a **read-only** SQL login when possible. The UI hides **Start database chat** until this string is non-empty.

### `MongoDB` section

| Key | Description |
|-----|-------------|
| `DatabaseName` | Mongo database name (default `RagChat`). |

### `OpenAI` section

| Key | Description |
|-----|-------------|
| `ApiKey` | OpenAI API key (also settable via secrets). |
| `ChatModel` | e.g. `gpt-4o-mini` |
| `EmbeddingModel` | e.g. `text-embedding-3-small` (dimensions must match Atlas index if used). |

### `Rag` section (`RagOptions`)

| Key | Typical use |
|-----|-------------|
| `UploadPath` | Relative folder for saved uploads (`Data/Uploads`). |
| `MaxUploadBytes` | Max multipart upload size (Kestrel/FormOptions aligned in `Program.cs`). |
| `ChunkMaxTokens` / `ChunkOverlapTokens` | Text chunking (Semantic Kernel `TextChunker`). |
| `TopK` | Chunks retrieved per question. |
| `MaxHistoryMessages` / `MaxHistoryChars` | Chat history truncation before LLM call. |
| `EmbeddingBatchSize` | Batch size for embedding API calls. |
| `AtlasVectorSearchIndex` | Atlas index name on `document_chunks`; **empty** = in-process cosine only. |
| `VectorSearchNumDimensions` | Expected embedding width (e.g. 1536); logged if mismatch. |
| `VectorSearchNumCandidates` | `$vectorSearch` candidate pool (also scaled vs `TopK` in code). |
| `VectorSearchEmbeddingPath` | BSON path for vectors in Mongo (must match Atlas index path, e.g. `embedding`). |
| `VectorSearchConversationIdPath` | Filter field for conversation scope (e.g. `ConversationId`). |
| `SqlSchemaMaxTables` | Cap tables enumerated for SQL ingest. |
| `SqlDataIncludeRowSamples` | Include sampled rows in SQL ingest text. |
| `SqlDataMaxRowsPerTable` | `TOP n` per table. |
| `SqlDataMaxCellChars` | Truncate cell strings in samples. |
| `SqlDataExcludedTables` | Table names (no schema) to **skip row samples** (schema still indexed). |

---

## How it works

### 1. New chat — document

1. User selects a file and submits **Upload**.
2. `DocumentIngestionService` creates a `ConversationEntity` (`SourceKind = Document`), saves the file, extracts text (`FileTextExtractor`), chunks (`RagTextChunking`), embeds via `ChunkIndexService`, inserts `DocumentChunkEntity` documents.
3. User is redirected to `Rag/Index/{conversationId}`.

### 2. New chat — database

1. User submits **Start database chat** (anti-forgery POST).
2. `SqlSchemaIngestionService` connects with `EducationalSql`, builds a large markdown document (per table: columns, PK, FK, then optional samples), chunks + embeds like a file, creates `ConversationEntity` (`SourceKind = SqlDatabase`, title like `Educational DB — {catalog}`).
3. Redirect to the new conversation id.

### 3. Send message

- **POST** `Rag/Send` with conversation id, message, anti-forgery token.
- `RagChatService` loads conversation, embeds the user query, retrieves scored chunks (Atlas or in-memory), composes `ChatHistory` with system + history + user message, calls OpenAI, appends messages to MongoDB.

---

## Project structure

```
RAG/
├── Controllers/
│   ├── RagController.cs      # Index, Upload, StartDatabaseChat, Send (JSON)
│   └── HomeController.cs     # Home / error entry
├── Models/
│   ├── RagOptions.cs         # "Rag" configuration binding
│   ├── RagShellViewModel.cs, RagChatViewModel.cs, ConversationListItemViewModel.cs, …
│   └── Mongo/                # BSON entities + ConversationSourceKind
├── Services/
│   ├── RagChatService.cs     # Retrieval + LLM orchestration
│   ├── DocumentIngestionService.cs
│   ├── SqlSchemaIngestionService.cs
│   ├── ChunkIndexService.cs  # Embed + insert document_chunks
│   ├── RagTextChunking.cs    # Shared chunking
│   ├── ConversationRepository.cs, DocumentChunkRepository.cs
│   ├── FileTextExtractor.cs  # PDF / DOCX / text
│   ├── MongoIndexInitializer.cs  # idx on ConversationId for chunks
│   └── … (interfaces)
├── Views/
│   ├── Rag/Shell.cshtml      # Sidebar + chooser + chat
│   └── Shared/_RagLayout.cshtml, _Layout.cshtml, …
├── wwwroot/
│   ├── css/site.css          # RAG layout, composer, chooser cards
│   └── js/rag-app.js         # Send, markdown, upload drop zone
├── Program.cs                # DI, routes, secrets file, limits
├── appsettings*.json
└── Data/Uploads/             # Created at runtime (gitignored)
```

---

## Running locally

```bash
cd RAG
# Ensure appsettings.Secrets.json exists with MongoDB + OpenAI
dotnet restore
dotnet run --launch-profile https
```

Default URLs (see `Properties/launchSettings.json`):

- HTTPS: `https://localhost:7061`
- HTTP: `http://localhost:5208`

Open **`/Rag/Index`** or `/` (default controller is `Rag`).

**Build tip:** If `RAG.dll` is locked, stop the running app. Debug builds set `UseAppHost=false` so copying `RAG.exe` is avoided; `dotnet run` hosts the DLL.

---

## API & routes

| Method | Route / pattern | Description |
|--------|-----------------|-------------|
| GET | `Rag/Index` | New chat chooser (no `id`). |
| GET | `Rag/Index/{id}` | Active chat for conversation `id` (GUID). |
| POST | `Rag/Upload` | Multipart file upload + anti-forgery. |
| POST | `Rag/StartDatabaseChat` | Start SQL-backed conversation + anti-forgery. |
| POST | `Rag/Send` | Form POST → JSON `{ ok, reply, similarityPercents? }`. |

**Routing note:** A named route `rag_index` maps `Rag/Index/{id?}` so a GUID in the path is not mistaken for an action name (`Program.cs`).

---

## MongoDB data model

| Collection | Purpose |
|------------|---------|
| `conversations` | `ConversationEntity`: id, timestamps, `SourceKind`, `SourceFileName`, `SqlCatalogName`, `StoredRelativePath`, `Messages` (`ChatMessageEntity`: role, content, optional `SimilarityPercents`). |
| `document_chunks` | `DocumentChunkEntity`: id, `ConversationId`, `ChunkIndex`, `Text`, `Embedding` (BSON element `embedding`), `SourceFileName`. |

Startup: `MongoIndexInitializer` creates `idx_document_chunks_conversationId` if missing.

---

## Atlas vector search

When `Rag:AtlasVectorSearchIndex` is non-empty, `DocumentChunkRepository.VectorSearchAsync` runs an aggregation with `$vectorSearch` filtered by `ConversationId`.

Your Atlas vector index definition should align with stored documents, for example:

- **Index name:** e.g. `vector_index` (must match config)
- **Path:** `embedding` (must match `VectorSearchEmbeddingPath` and `[BsonElement("embedding")]` on `DocumentChunkEntity.Embedding`)
- **Dimensions:** e.g. **1536** for `text-embedding-3-small`
- **Similarity:** e.g. **cosine** (defined on the index, not in the C# query)

Include a **filter** field for `ConversationId` if you pre-filter in Atlas.

If the index is missing or misconfigured, the app logs a warning and **falls back** to loading chunks for that conversation and ranking in memory.

---

## SQL Server indexing

- **Metadata:** Tables (`BASE TABLE`), columns, primary keys, foreign keys via `INFORMATION_SCHEMA`.
- **Row samples:** For each table not in `SqlDataExcludedTables`, `SELECT TOP (n)` over **non-sensitive** columns (`PasswordHash` / `PasswordSalt` omitted; binary/spatial/rowversion types skipped).
- Samples are **not** a full dump: increase `SqlDataMaxRowsPerTable` if needed, or start a **new** database chat to re-index after data changes.

---

## Security & privacy

- Never commit **`appsettings.Secrets.json`** (see `.gitignore`).
- SQL login should be **least privilege** (read-only for introspection + `SELECT` samples).
- Uploaded files live under **`Data/Uploads/`**; restrict server filesystem permissions in production.
- RAG context may contain **PII** if present in documents or SQL samples; treat logs and MongoDB accordingly.

---

## Troubleshooting

| Issue | What to check |
|-------|----------------|
| Startup: MongoDB missing | `ConnectionStrings:MongoDB` in secrets. |
| Startup: OpenAI missing | `OpenAI:ApiKey` in secrets. |
| Database button missing | `ConnectionStrings:EducationalSql` empty → set in secrets. |
| Build: DLL copy failed | Stop `dotnet`/IIS using `RAG.dll`; or build to another output path. |
| Atlas returns no hits | Index name, path `embedding`, dimensions, filter fields; fallback path in logs. |
| “Student X not found” | Row may be outside `TOP n` sample; increase `SqlDataMaxRowsPerTable` or re-ingest. |
| Old chats without similarity line | `SimilarityPercents` stored only on newer assistant messages. |

---

## License / course use

Use and attribution per your institution’s policy. This README describes the codebase as implemented in the lab project; adjust endpoints and secrets for your own deployments.
