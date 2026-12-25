using Microsoft.EntityFrameworkCore;

namespace Tidemark.Api.Data;

public sealed class TidemarkDbContext(DbContextOptions<TidemarkDbContext> options) : DbContext(options)
{
    public DbSet<ProjectEntity> Projects => Set<ProjectEntity>();
    public DbSet<ConversationEntity> Conversations => Set<ConversationEntity>();
    public DbSet<MessageEntity> Messages => Set<MessageEntity>();
    public DbSet<NoteEntity> Notes => Set<NoteEntity>();
    public DbSet<EventEntity> Events => Set<EventEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ProjectEntity>(entity =>
        {
            entity.HasIndex(x => x.Slug).IsUnique();
            entity.Property(x => x.Name).HasMaxLength(180);
            entity.Property(x => x.Slug).HasMaxLength(180);
            entity.Property(x => x.Status).HasMaxLength(80);
        });

        modelBuilder.Entity<ConversationEntity>(entity =>
        {
            entity.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique();
            entity.Property(x => x.Title).HasMaxLength(500);
            entity.Property(x => x.Source).HasMaxLength(60);
            entity.HasOne(x => x.Project)
                .WithMany(x => x.Conversations)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<MessageEntity>(entity =>
        {
            entity.Property(x => x.Role).HasMaxLength(30);
            entity.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            entity.HasOne(x => x.Conversation)
                .WithMany(x => x.Messages)
                .HasForeignKey(x => x.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EventEntity>(entity =>
        {
            entity.Property(x => x.Kind).HasMaxLength(20);
            entity.HasIndex(x => new { x.ProjectId, x.At });
            entity.HasOne(x => x.Project)
                .WithMany(x => x.Events)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<NoteEntity>(entity =>
        {
            entity.Property(x => x.Content).HasMaxLength(2000);
            entity.HasOne(x => x.Project)
                .WithMany(x => x.Notes)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
