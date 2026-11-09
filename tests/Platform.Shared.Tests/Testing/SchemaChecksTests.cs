using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Platform.Shared.Testing;

namespace Platform.Shared.Tests.Testing;

[TestFixture]
public sealed class SchemaChecksTests
{
    [Test]
    public void AColumnNoCodeSets_ShouldBeNamed_AndTheConcurrencyTokenLeftOut()
    {
        using var context = new SampleContext();

        SchemaChecks.ShadowProperties(context.Model, typeof(Sample).Assembly)
            .Should().ContainSingle().Which.Should().EndWith("Sample.Ghost");
    }

    [Test]
    public void TheEntitiesOfAnotherAssembly_ShouldBeLeftOut()
    {
        using var context = new SampleContext();

        SchemaChecks.ShadowProperties(context.Model, typeof(string).Assembly).Should().BeEmpty();
    }

    public sealed class Sample
    {
        public int Id { get; set; }
    }

    private sealed class SampleContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=unused");

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Sample>(entity =>
            {
                entity.Property<int>("Ghost");
                entity.Property<uint>("xmin");
            });
    }
}
