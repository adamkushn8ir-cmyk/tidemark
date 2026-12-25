using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Data;

public static class DatabaseBootstrapper
{
    /// <summary>
    /// What an install from before a table existed needs to catch up. Every statement can be run
    /// again without harm, so this runs on every start rather than keeping count of what has run.
    /// </summary>
    /// <remarks>
    /// A new install gets its tables from the model, and a test holds the two to the same columns.
    /// Projects that predate history are given the one line that is certain: the day they were started.
    /// </remarks>
    private static readonly string[] Upgrades =
    [
        """
        CREATE TABLE IF NOT EXISTS "Events" (
            "Id" uuid NOT NULL,
            "ProjectId" uuid NOT NULL,
            "Kind" character varying(20) NOT NULL,
            "Text" text NOT NULL,
            "Before" text NULL,
            "At" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_Events" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_Events_Projects_ProjectId" FOREIGN KEY ("ProjectId") REFERENCES "Projects" ("Id") ON DELETE CASCADE
        )
        """,
        """CREATE INDEX IF NOT EXISTS "IX_Events_ProjectId_At" ON "Events" ("ProjectId", "At")""",
        """
        INSERT INTO "Events" ("Id", "ProjectId", "Kind", "Text", "At")
        SELECT gen_random_uuid(), project."Id", 'started', '', project."CreatedAt"
        FROM "Projects" project
        WHERE NOT EXISTS (SELECT 1 FROM "Events" event WHERE event."ProjectId" = project."Id")
        """,
        """ALTER TABLE "Messages" ADD COLUMN IF NOT EXISTS "ReadBack" boolean NOT NULL DEFAULT FALSE""",

        // Answers given without a key used to end with the same line every time, which is how the
        // ones already saved are told apart from anything a model wrote.
        """
        UPDATE "Messages" SET "ReadBack" = TRUE
        WHERE "Role" = 'assistant' AND NOT "ReadBack"
          AND ("Content" LIKE '%(Read from what you''ve stored. Add an OpenAI API key for real answers.)'
               OR "Content" = 'No API key is set, so I can only read back stored projects. Choose one and ask where it stands.')
        """,
    ];

    /// <summary>Creates the tables on first run, with one example project so the screen is not empty.</summary>
    public static async Task InitialiseAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TidemarkDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        if (!await db.Database.EnsureCreatedAsync())
        {
            await UpgradeAsync(db);
            return;
        }

        const string next = "Measure the sunny side of the yard.";

        db.Projects.Add(new ProjectEntity
        {
            Name = "Example: kitchen garden",
            Slug = "example-kitchen-garden",
            Status = "Planning",
            Summary = "A small raised bed for herbs and salad.",
            CurrentObjective = "Settle what to grow before the first planting weekend.",
            NextAction = next,
            CreatedAt = now,
            LastActivityAt = now,
            Notes =
            [
                new NoteEntity { Content = "Decided against tomatoes: not enough sun after 3pm.", CreatedAt = now },
                new NoteEntity { Content = "Timber for the bed is already in the shed.", CreatedAt = now }
            ],
            Events =
            [
                new EventEntity { Kind = EventKinds.Started, At = now },
                new EventEntity { Kind = EventKinds.Next, Text = next, At = now }
            ]
        });
        await db.SaveChangesAsync();
    }

    public static async Task UpgradeAsync(TidemarkDbContext db)
    {
        foreach (var statement in Upgrades)
        {
            await db.Database.ExecuteSqlRawAsync(statement);
        }
    }
}
