# Tidemark

[![Tests](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml/badge.svg)](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml)

**A private assistant that remembers where each of your projects got to.**

<img src="docs/images/demo.webp" alt="Asking about a half marathon and then a van conversion: Tidemark answers from each project's own status, next step and notes" width="100%">

You put something down for three weeks, come back, and can't remember what you were about to do. Tidemark keeps the status, aim, next step and notes for each project in one place. Ask it where you got to and it tells you.

The clip shows it running with no AI key at all, reading back what's stored. Add an OpenAI key and it answers in full sentences, and you can talk to it out loud.

## What it does

- **Keeps your place.** A status, an aim, the next step and notes for each project.
- **Answers about one project at a time.** A question about the van is never answered with something from the marathon.
- **Talks.** Spoken conversations over WebRTC. You can interrupt, and it reconnects if the line drops.
- **Takes in your history.** Import your ChatGPT export and each conversation is filed under the project it mentions.
- **Finds things.** Search everything you've said or imported.

<table>
<tr>
<td width="50%"><img src="docs/images/project.webp" alt="A project with its next step, aim and notes on the right"></td>
<td width="50%"><img src="docs/images/search.webp" alt="Searching past conversations for the word shoe"></td>
</tr>
<tr>
<td>The next step is always the biggest thing in the project.</td>
<td>Search reaches every project, not only the open one.</td>
</tr>
</table>

## How it fits together

```mermaid
flowchart LR
    You((You)) --> Web[Angular app]
    Web -->|projects, notes, questions| API[ASP.NET Core API]
    API --> DB[(PostgreSQL)]
    API -.->|only with a key| AI[OpenAI]
    Web <-.->|voice, only with a key| AI
```

It runs on your own computer and needs an access key to open. The OpenAI key stays on the server, so the browser never sees it. More in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

Built with Angular 22, ASP.NET Core 10 and PostgreSQL 17.

## Run it

You need [Docker](https://www.docker.com/products/docker-desktop/).

```bash
git clone https://github.com/adamkushn8ir-cmyk/tidemark.git
cd tidemark
cp .env.example .env      # then set POSTGRES_PASSWORD and TIDEMARK_ACCESS_KEY
docker compose up --build
```

Open <http://localhost:56100> and enter your access key.

## Work on it

Start only the database, then run each half on its own:

```bash
docker compose up -d postgres

export ConnectionStrings__Tidemark="Host=localhost;Port=56132;Database=tidemark;Username=tidemark;Password=<from .env>"
export Tidemark__AccessKey="<from .env>"
dotnet run --project backend/Tidemark.Api --urls http://localhost:56101
```

```bash
cd frontend/tidemark-ui
npm install
npm start
```

## Tests

The tests drive the API over HTTP against a real PostgreSQL. Each run creates its own database and deletes it afterwards.

```bash
export TIDEMARK_TEST_POSTGRES="Host=localhost;Port=56132;Username=tidemark;Password=<from .env>"
dotnet test
```

They cover everything except live AI answers and voice, which need an OpenAI key.

The typefaces are Figtree, Barlow Condensed and Geist Mono, each under the SIL Open Font License: [FONTS.txt](FONTS.txt).

---

<sub>More of my projects, all built to the same look: [FrontierForge](https://github.com/adamkushn8ir-cmyk/frontierforge) · [Nightshift](https://github.com/adamkushn8ir-cmyk/nightshift) · [Lodestone](https://github.com/adamkushn8ir-cmyk/lodestone) · [Yardstick](https://github.com/adamkushn8ir-cmyk/yardstick) · [Offline Chatbot](https://github.com/adamkushn8ir-cmyk/offline-chatbot) · [Baseline Studio](https://github.com/adamkushn8ir-cmyk/baseline-studio)</sub>
