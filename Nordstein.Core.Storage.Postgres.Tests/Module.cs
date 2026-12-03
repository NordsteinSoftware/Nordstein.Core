using Autofac;
using Nordstein.Core.Storage.Postgres.Tests.Internal;

namespace Nordstein.Core.Storage.Postgres.Tests;

/// <summary>
/// Wires the package under test beside the storage foundation, with a model of one table. A test
/// adds the <see cref="PostgresStorageOptions"/> of its database, on the container or in a tenant
/// scope.
/// </summary>
public sealed class Module : Autofac.Module
{
    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);
        builder.RegisterModule(new StorageFoundationModule<NotesDbContext>());
        builder.RegisterType<NoteRowModel>().As<IModelConfiguration>();
        builder.RegisterModule(new PostgresStorageModule<NotesDbContext>());
    }
}
