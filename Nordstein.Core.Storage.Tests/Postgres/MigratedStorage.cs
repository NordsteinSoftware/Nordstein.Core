using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Nordstein.Core.Storage.Tests.Postgres;

// A context with one hand-written migration, for the tests of IStorageDatabase on a real
// PostgreSQL. The row is no stored entity of the foundation's discovery: its context is composed
// by the test, apart from TestDbContext.

/// <summary>A row with a unique text.</summary>
internal sealed class NoteRow
{
    public int Id { get; init; }

    public required string Text { get; init; }
}

internal sealed class NoteRowModel : IModelConfiguration
{
    public void CreateModel(ModelBuilder builder)
        => builder.Entity<NoteRow>(row =>
        {
            row.ToTable("Notes", "notes");
            row.HasKey(note => note.Id);
            row.Property(note => note.Id).ValueGeneratedNever();
            row.Property(note => note.Text).IsRequired();
            row.HasIndex(note => note.Text).IsUnique();
        });
}

internal sealed class MigratedDbContext : NordsteinDbContext
{
    public MigratedDbContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<MigratedDbContext> options)
        : base(configurations, options)
    {
    }
}

/// <summary>The one migration of <see cref="MigratedDbContext"/>: the schema and the table of the notes.</summary>
[DbContext(typeof(MigratedDbContext))]
[Migration("20260101000000_CreateNotes")]
internal sealed class CreateNotes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema("notes");
        migrationBuilder.CreateTable(
            name: "Notes",
            schema: "notes",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Text = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_Notes", note => note.Id));
        migrationBuilder.CreateIndex(
            name: "IX_Notes_Text",
            schema: "notes",
            table: "Notes",
            column: "Text",
            unique: true);
    }
}
