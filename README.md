# Tidemark

[![Tests](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml/badge.svg)](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml)

**A private assistant that remembers where each of your projects got to.**

<img src="docs/images/demo.webp" alt="Asking where the van conversion got to: insulated, last step ticked off 22 days ago, next is the floor panels. Pressing Done, typing what comes next, and the history gains two lines. Then 'What to pick up' puts the piano first, quiet for 8 days" width="100%">

You put something down for three weeks, come back, and can't remember what you were about to do. Tidemark keeps the status, aim, next step, notes and a dated history for each project. Ask it where you got to and it tells you. Ask what to pick up and it names the one you've left longest.

The clip shows it running with no AI key at all, reading back what's stored. Add an OpenAI key and it answers in full sentences, and you can talk to it out loud.

## What it does

- **Keeps your place.** A status, an aim, the next step and notes for each project.
- **Ticks steps off.** Press **Done** and say what comes next. The step you finished is dated and kept.
- **Remembers how it got here.** Every step, change of status and note, in order, on one list.
- **Tells you what to pick up.** Every project under way, the one left longest first.
- **Answers about one project at a time.** A question about the van is never answered with something from the marathon.
- **Talks.** Spoken conversations over WebRTC. You can interrupt, and it reconnects if the line drops.
- **Takes in your history.** Import your ChatGPT export and each conversation is filed under the project it mentions.
- **Finds things.** Search everything you've said or imported.

## What to pick up

<table>
<tr>
<td width="50%"><img src="docs/images/pickup.webp" alt="What to pick up: Van conversion first, quiet for 22 days, then Learn the piano at 8 days and Half marathon at 3. Clear the loft has no next step set. Paint the fence is left out as finished"></td>
<td width="50%"><img src="docs/images/project.webp" alt="The van conversion: its next step with a Done button, its aim, its notes, and a history running from 'Next: Cut the floor panels' back through each step ticked off"></td>
</tr>
<tr>
<td><b>The one you've let slide.</b> Projects with a next step written down, the one left longest at the top.</td>
<td><b>How it got here.</b> The next step is the biggest thing in the project. Its history is underneath.</td>
</tr>
</table>

The order is one rule: how long since anything about the project changed. A step ticked off, a new status or a note all count. Asking about a project doesn't, so asking never moves the list.

A project with no next step comes after the ones that have one, because there is nothing to pick up until you decide. A status that says finished, paused or on hold keeps a project off the list, and the list names what it left out. "Nearly done" is still under way.

## Answers with no AI behind them

<table>
<tr>
<td width="50%"><img src="docs/images/answers.webp" alt="Asking what was worked out about the heater: Tidemark quotes an imported conversation from 4 November. Asking how thick the plywood is: it gives the note, 12 mm not 9, and the conversation about the floor"></td>
<td width="50%"><img src="docs/images/search.webp" alt="Searching for the word battens finds one imported conversation about the van's floor"></td>
</tr>
<tr>
<td><b>Quotes, with where and when.</b> From your notes, and from conversations you imported.</td>
<td><b>Search.</b> It reaches every project, not only the open one.</td>
</tr>
</table>

With no key, every word of an answer is something you wrote down, or a date. Nothing is reworded, so it can't be wrong about a project in any way your own record isn't.

| Ask | It reads back |
|---|---|
| Where did I get to? | The status, the last thing that happened and how long ago, the next step and the aim |
| What's next? | The next step, and how long it has been waiting |
| What have I done so far? | Every step ticked off, newest first, each with its day |
| When did I last touch this? | The day, and what happened on it |
| What did we work out about the heater? | The notes and earlier conversations that mention it, with where and when |
| What should I pick up? | The list above, as a sentence |

A question about a subject gets the note that says most about it, not every note sharing a word. An earlier conversation is quoted once, from the line that says most, and a line that is only a question is never quoted. These answers are kept in the conversation but left out of search, so your notes don't turn up a second time as something somebody said.

With a key, the model is sent the same things: the project, its notes, what happened and how many days ago each was. It is given the dates, never asked to work them out. Other projects are sent only with a question about which one to pick up.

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

## Moving from an earlier version

Start the new one and it adds what it needs. Projects, notes and conversations are left as they were, and each project gets one line of history: the day it was started.

Checked on a database made by the version before: 4 projects, 8 notes and 4 messages before, and the same after.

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

There are 59. In them the AI service is replaced by a stand-in, so what is sent to it and what is done with its answer are checked with no key and no network. Two things are not tested: what a real model says, and a voice call past its setup.

The typefaces are Figtree, Barlow Condensed and Geist Mono, each under the SIL Open Font License: [FONTS.txt](FONTS.txt).

---

<sub>More of my projects, all built to the same look: [FrontierForge](https://github.com/adamkushn8ir-cmyk/frontierforge) · [Nightshift](https://github.com/adamkushn8ir-cmyk/nightshift) · [Lodestone](https://github.com/adamkushn8ir-cmyk/lodestone) · [Yardstick](https://github.com/adamkushn8ir-cmyk/yardstick) · [Offline Chatbot](https://github.com/adamkushn8ir-cmyk/offline-chatbot) · [Baseline Studio](https://github.com/adamkushn8ir-cmyk/baseline-studio)</sub>
