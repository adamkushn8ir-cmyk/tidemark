using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Data;

public static class DatabaseBootstrapper
{
    /// <summary>Creates the tables on first run, with one example project so the screen is not empty.</summary>
    public static async Task InitialiseAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TidemarkDbContext>();

        if (!await db.Database.EnsureCreatedAsync()) return;

        db.Projects.Add(new ProjectEntity
        {
            Name = "Example: kitchen garden",
            Slug = "example-kitchen-garden",
            Status = "Planning",
            Summary = "A small raised bed for herbs and salad.",
            CurrentObjective = "Settle what to grow before the first planting weekend.",
            NextAction = "Measure the sunny side of the yard.",
            Notes =
            [
                new NoteEntity { Content = "Decided against tomatoes: not enough sun after 3pm." },
                new NoteEntity { Content = "Timber for the bed is already in the shed." }
            ]
        });
        await db.SaveChangesAsync();
    }
}
