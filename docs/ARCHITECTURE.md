# How Tidemark fits together

```mermaid
flowchart LR
    User((You)) --> UI[Angular web app]
    UI -->|projects, notes, chat, search| API[ASP.NET Core API]
    UI -->|voice: SDP offer| RT[Realtime session endpoint]
    UI <-->|voice: WebRTC audio| Realtime[OpenAI Realtime API]
    API --> DB[(PostgreSQL)]
    API -.->|only with an API key| Responses[OpenAI Responses API]
    RT --> Realtime
```

## What the assistant is told

Each question goes out with the selected project's status, aim, next step and up to 40 of its newest
notes, plus the last 12 messages of the conversation. Nothing from other projects is included in a
typed conversation. Voice sessions also get a one-line summary of each project.

## Where the boundaries are

- The OpenAI key stays in the API. The browser gets a voice session, never the key.
- Every endpoint except `/api/health` needs the access key, compared in constant time. The API
  refuses to start without one.
- One access key means one user. For anything beyond your own machine, put real sign-in and HTTPS in
  front of it.
- Docker publishes the ports to `127.0.0.1` only.

## Importing ChatGPT history

The importer reads `conversations.json`, on its own or inside the export ZIP. Each conversation is
filed under the first project whose name appears in its title or opening messages. Importing the same
export twice adds nothing the second time. A conversation it can't read is skipped and counted rather
than stopping the import.
