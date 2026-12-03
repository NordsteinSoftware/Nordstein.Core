using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Nordstein.Core.Storage.Postgres.Tests.Internal;

// A context with one table and one hand-written migration: enough to see which database a
// context of the package under test reads and writes.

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
            row.ToTable("Notes");
            row.HasKey(note => note.Id);
            row.Property(note => note.Id).ValueGeneratedNever();
            row.Property(note => note.Text).IsRequired();
            row.HasIndex(note => note.Text).IsUnique();
        });
}

internal sealed class NotesDbContext : NordsteinDbContext
{
    public NotesDbContext(IEnumerable<IModelConfiguration> configurations, DbContextOptions<NotesDbContext> options)
        : base(configurations, options)
    {
    }
}

/// <summary>The one migration of <see cref="NotesDbContext"/>: the table of the notes.</summary>
[DbContext(typeof(NotesDbContext))]
[Migration("20260101000000_CreateNotes")]
internal sealed class CreateNotes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Notes",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                Text = table.Column<string>(type: "text", nullable: false),
            },
            constraints: table => table.PrimaryKey("PK_Notes", note => note.Id));
        migrationBuilder.CreateIndex(
            name: "IX_Notes_Text",
            table: "Notes",
            column: "Text",
            unique: true);
    }
}
