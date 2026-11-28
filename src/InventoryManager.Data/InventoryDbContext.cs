using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data;

/// <summary>
/// The single data-access layer. One context is created per unit of work via
/// <see cref="IDbContextFactory{TContext}"/>; no context is shared or cached.
/// </summary>
public sealed class InventoryDbContext : DbContext
{
    public InventoryDbContext(DbContextOptions<InventoryDbContext> options)
        : base(options)
    {
    }

    public DbSet<Container> Containers => Set<Container>();

    public DbSet<Item> Items => Set<Item>();

    public DbSet<ContainerType> ContainerTypes => Set<ContainerType>();

    public DbSet<ItemType> ItemTypes => Set<ItemType>();

    public DbSet<ContainerFieldDefinition> ContainerFieldDefinitions => Set<ContainerFieldDefinition>();

    public DbSet<ItemFieldDefinition> ItemFieldDefinitions => Set<ItemFieldDefinition>();

    public DbSet<ContainerFieldValue> ContainerFieldValues => Set<ContainerFieldValue>();

    public DbSet<ItemFieldValue> ItemFieldValues => Set<ItemFieldValue>();

    public DbSet<ItemNote> ItemNotes => Set<ItemNote>();

    public DbSet<ItemListEntry> ItemListEntries => Set<ItemListEntry>();

    public DbSet<ItemAttachment> ItemAttachments => Set<ItemAttachment>();

    public DbSet<MovementLogEntry> MovementLogEntries => Set<MovementLogEntry>();

    public DbSet<ConsumptionLogEntry> ConsumptionLogEntries => Set<ConsumptionLogEntry>();

    public DbSet<AppUser> AppUsers => Set<AppUser>();

    public DbSet<DatabaseSettings> DatabaseSettings => Set<DatabaseSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(InventoryDbContext).Assembly);
    }
}
