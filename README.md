# Tidemark

[![Tests](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml/badge.svg)](https://github.com/adamkushn8ir-cmyk/tidemark/actions/workflows/tests.yml)

A private assistant that remembers where each of your projects got to. Keep the status, aim, next step and notes for every project in one place, then ask about them by typing or talking.

![A project open in Tidemark, with the conversation in the middle and the next step and notes on the right](docs/images/project.png)

## What it does

- Keeps a status, aim, next step and notes for each project.
- Answers questions using that project's details and notes.
- Holds spoken conversations over WebRTC, with interruption and automatic reconnection.
- Imports your ChatGPT export and files each conversation under the project it mentions.
- Searches everything you've said or imported.

Typed answers and voice use the OpenAI API. Without a key it still works: it reads back what you've stored, and voice is hidden.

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

How the pieces fit together is in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
