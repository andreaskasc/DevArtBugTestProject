using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Logging;

namespace DevartOracleRepro;

public class TestDbContext : DbContext
{
  private readonly string _connStr;
  public TestDbContext(string connStr)
  {
    _connStr = connStr;
  }

  public DbSet<TestEntity> TestEntities { get; set; } = default!;

  public DbSet<TestSubscriptionEntity> Subscriptions { get; set; }


  protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
  {
    // Enable detailed EF Core logging (including sensitive data) so the generated SQL
    // and parameter values are written to the console for debugging.
    var loggerFactory = LoggerFactory.Create(builder =>
    {
      builder
        .AddConsole()
        .SetMinimumLevel(LogLevel.Debug);
    });

    optionsBuilder
      .UseLoggerFactory(loggerFactory)
      .EnableSensitiveDataLogging()
      .AddInterceptors(new CommandLoggingInterceptor())
      .UseOracle(_connStr);
  }

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    base.OnModelCreating(modelBuilder);

    modelBuilder.ApplyConfiguration(new TestEntityConfiguration());
    modelBuilder.ApplyConfiguration(new SubscriptionEntityConfiguration());
  }
}

public class TestEntity
{
  public string Id { get; set; } = default!;
  public string Content { get; set; } = default!;
  public DateTimeOffset CreationTime { get; set; }
  public string Reference { get; set; } = default!;
  public decimal Revision { get; set; }
  public TestSubscriptionEntity Subscription { get; set; }
}


public sealed class TestSubscriptionEntity
{
  [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
  public string Id { get; set; }

  public DateTimeOffset LastChange { get; set; }
  public string SomeProperty { get; set; }

  public TestEntity TestEntity { get; set; }
}

public sealed class SubscriptionEntityConfiguration : IEntityTypeConfiguration<TestSubscriptionEntity>
{
  public void Configure(EntityTypeBuilder<TestSubscriptionEntity> builder)
  {
    builder.ToTable("Subscriptions").HasKey(nameof(TestSubscriptionEntity.Id));
    builder.Property(p => p.Id).HasMaxLength(255);
    builder.Property(p => p.SomeProperty).HasMaxLength(6);

    builder.HasIndex(p => p.SomeProperty);

    builder
      .HasOne(subscription => subscription.TestEntity)
      .WithOne(entity => entity.Subscription)
      .HasForeignKey<TestEntity>(entity => entity.Id)
      .IsRequired();
  }
}

public sealed class TestEntityConfiguration : IEntityTypeConfiguration<TestEntity>
{
  public void Configure(EntityTypeBuilder<TestEntity> builder)
  {
    builder.ToTable("TestEntities").HasKey(nameof(TestEntity.Id));
    builder.Property(p => p.Id).HasMaxLength(255);
    builder.Property(p => p.Revision).IsRequired();
    builder.Property(p => p.Reference).HasMaxLength(255).IsRequired();
    builder.Property(p => p.Content).IsRequired();
    builder.Property(p => p.CreationTime).IsRequired();
  }
}
