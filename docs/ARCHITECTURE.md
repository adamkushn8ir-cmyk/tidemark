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

## What is kept about a project

A project has a status, an aim, a next step and notes, as before. It now also has a history: one row
in `Events` for each thing that happened, with what it replaced and when.

| Kind | Written when | Holds |
|---|---|---|
| `started` | The project is created | Nothing but the day |
| `next` | The next step is set or changed | The step, and the one before it |
| `done` | The next step is ticked off | The step that was finished |
| `status` | The status changes | The new status, and the old |
| `aim` | The aim changes | The new aim, and the old |

A change is written only when the value is different, because the page sends every field on every
save. Notes are not copied into the history. They are read from their own table and merged in by
date, so a note that is deleted is gone from the history as well.

Ticking a step off and setting the next one is a single request. A project whose step is done and
which has nothing to follow is the state the app exists to prevent, so the question is asked at the
moment the answer is fresh. It can be left empty.

`LastActivityAt` moves when the project changes: a step, a status, an aim, a note. A conversation
about the project does not move it. If it did, asking "what should I pick up?" from inside a project
would push that project down the list it was asking for.

## What to pick up

`Pickup.Order` is the whole rule, and both the list on the page and the answer in conversation call
it. Projects under way with a next step come first, the one untouched longest at the top. Those with
no next step follow. Those whose status says they are over or put down come last and are never
suggested.

Whether a project is over is read from the status the user wrote, since there is no second switch to
forget to flip. "Finished", "done", "paused" and "on hold" close it; "nearly done" and "not finished"
do not. A status read wrongly would silently drop a project, so wherever the list is shown, what was
left out is named.

Days are counted in 24 hours from the server's clock. The server does not know where the reader's
midnight falls, so it says "quiet for 22 days" and "touched in the last day", never "yesterday".

## Answers with no AI key

`StoredAnswers` builds a reply out of the project's own record. It has no model behind it and makes
nothing up: each line is a field, a note, a step or a date. It reads the question for one of four
things (what is done, when it was last touched, what is next, which project to pick up) and otherwise
gives where the project stands.

If the question names a subject, the notes and earlier conversations that mention it are added. Three
rules keep that useful:

- Only the lines that say most are shown. A note about the left door seal answers a question about
  the left door seal; a note that only says "left" does not.
- The last word of the question counts double. In an English question the thing asked about tends to
  come last, so "how thick is the plywood?" is about plywood.
- An earlier conversation is quoted once, from its best line, and a line that is only a question is
  never quoted.

A reply made this way is saved with `ReadBack` set. It stays in the conversation, and is left out of
search and of anything quoted later. Without that, the project's notes would come back from search as
a second copy that nobody ever said.

## What the assistant is told

With a key, each question goes out with the selected project's status, aim, next step, up to 40 of
its newest notes and its last 30 events, plus the last 12 messages of the conversation. Each event
carries how many days ago it was, so the model is told the dates and never asked to work them out.

Nothing from other projects is included, with one exception: a question about which project to pick
up is sent the name, status, next step and quiet days of every project under way. Voice sessions get
that list from the start, because a call's instructions are set once.

## Moving from an earlier version

There are no migrations. A new install gets its tables from the model. An existing one is brought up
to date on start by a short list of statements, each safe to run again: create the history table if
it is missing, give every project without history its starting line, add the `ReadBack` column, and
mark the read-back answers already saved (they all ended with the same line, which is how they are
told from a model's). A test drops the table and the column, runs the upgrade twice, and checks the
result has the same columns, indexes and constraints as a new install.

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
