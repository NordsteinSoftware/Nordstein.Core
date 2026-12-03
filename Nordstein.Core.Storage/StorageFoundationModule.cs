using System.Reflection;
using Autofac;
using Microsoft.EntityFrameworkCore;
using Nordstein.Core.Domain;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage;

/// <summary>
/// Registers the product-agnostic storage foundation and discovers a product's stored entities, EF
/// configurations, repositories and caches from an explicitly supplied assembly. Mirrors
/// <c>Nordstein.Core.Domain.Module</c>, which takes the consuming assembly the same way.
/// </summary>
/// <remarks>
/// <para>Registers, for the whole graph:</para>
/// <list type="bullet">
/// <item><typeparamref name="TContext"/> itself (a fresh instance per dependency);</item>
/// <item>the ambient-transaction seam — <see cref="AmbientDbContext"/>, <see cref="ITransaction"/>,
/// and an ambient-aware <c>Func&lt;DbContext&gt;</c> that hands out the active transactional context
/// when one exists and a fresh context otherwise;</item>
/// <item>each discovered stored entity with its <see cref="AbstractEntityConfiguration{TEntity}"/>
/// (as <see cref="IModelConfiguration"/>), its <see cref="AbstractRepository{TDomainEntity,TStoredEntity}"/>
/// (as every interface it implements), and — for entities marked <see cref="CacheableAttribute"/> —
/// its <see cref="IEntityCache{TDomainEntity}"/> and per-tenant <see cref="EntityCacheVersions{TDomainEntity}"/>.</item>
/// </list>
/// <para>
/// One container has one foundation, for one context type. Registered again for the same
/// <typeparamref name="TContext"/> it adds only the stored entities that are not registered yet;
/// registered for another context type it throws. A product that is composed of business modules
/// registers it once without an assembly, and each module brings its storage assembly with
/// <see cref="BusinessModuleStorageExtensions.UseStorage"/>.
/// </para>
/// <para>
/// The product still owns everything provider-specific: the concrete <typeparamref name="TContext"/>,
/// its <c>DbContextOptions&lt;TContext&gt;</c> registration (the provider/connection choice), its
/// migrations assembly, and any product-specific stores/services. This module never references a
/// provider package.
/// </para>
/// </remarks>
/// <typeparam name="TContext">The product's concrete <see cref="NordsteinDbContext"/>.</typeparam>
public sealed class StorageFoundationModule<TContext> : Autofac.Module
    where TContext : NordsteinDbContext
{
    private const string ContextKey = "Nordstein.Core.Storage.FoundationContext";

    private readonly Assembly? productAssembly;
    private readonly IReadOnlyCollection<Type> additionalEntities;

    /// <summary>
    /// Creates the foundation alone: the context, the transaction seam and the rules over the
    /// model, with no stored entity. For a product whose stored entities all come from business
    /// modules, each declared with <c>UseStorage</c>
    /// (<see cref="BusinessModuleStorageExtensions.UseStorage"/>).
    /// </summary>
    public StorageFoundationModule()
    {
        additionalEntities = [];
    }

    /// <summary>
    /// Creates the foundation and discovers the stored entities of <paramref name="productAssembly"/>.
    /// </summary>
    /// <param name="productAssembly">
    /// The assembly that holds the product's stored entities, configurations and repositories.
    /// </param>
    /// <param name="additionalEntities">
    /// Storage-only entities that carry no id (and so do not implement <see cref="IEntity"/>).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="productAssembly"/> is null.</exception>
    public StorageFoundationModule(Assembly productAssembly, params Type[] additionalEntities)
    {
        ArgumentNullException.ThrowIfNull(productAssembly);
        this.productAssembly = productAssembly;
        this.additionalEntities = additionalEntities ?? [];
    }

    /// <summary>
    /// Registers the foundation, once for the container, and the stored entities of the assembly.
    /// </summary>
    /// <param name="builder">The builder of the container.</param>
    /// <exception cref="InvalidOperationException">
    /// The foundation is registered for another context type already, or a stored entity of the
    /// assembly is declared by a business module already, or it lacks its configuration or its
    /// repository.
    /// </exception>
    protected override void Load(ContainerBuilder builder)
    {
        base.Load(builder);

        if (!builder.Properties.TryGetValue(ContextKey, out object? registeredContext))
        {
            builder.Properties[ContextKey] = typeof(TContext);
            RegisterFoundation(builder);
        }
        else if (!Equals(registeredContext, typeof(TContext)))
        {
            throw new InvalidOperationException(
                $"The storage foundation is registered for {registeredContext} already and cannot be registered " +
                $"for {typeof(TContext)} too. A product has one context: it holds the model " +
                "of every business module, so that one transaction can span them.");
        }

        if (productAssembly is not null)
        {
            _ = new StoredEntityRegistrar(productAssembly.GetTypes(), additionalEntities, moduleKey: null).Register(builder);
        }
    }

    private static void RegisterFoundation(ContainerBuilder builder)
    {
        builder.RegisterType<TContext>()
            .AsSelf()
            .InstancePerDependency();

        // Ambient-aware context factory: while a logical transaction is active, every repository,
        // mapper and query resolves the single shared transactional context (read-your-writes on
        // one connection). Outside a transaction it hands out a fresh context per call. Repositories
        // depend on this Func<DbContext>; a product service that needs the concrete type registers
        // its own Func<TContext> the same way.
        //
        // Note the fresh-resolve branch tracks the context on the *resolving* scope until that scope
        // disposes — fine on a short-lived request scope, but a singleton resolved from the root
        // container would accumulate one per call until process shutdown. A non-transactional
        // batch/read loop in a singleton hosted service must therefore take a disposable context via
        // Autofac's auto-provided Func<Owned<TContext>> and dispose it per batch instead.
        builder.Register<Func<DbContext>>(ct =>
        {
            var scope = ct.Resolve<ILifetimeScope>();
            return () =>
            {
                var ambient = scope.Resolve<AmbientDbContext>();
                return ambient.Context ?? scope.Resolve<TContext>();
            };
        }).InstancePerLifetimeScope();

        builder.RegisterType<AmbientDbContext>()
            .AsSelf()
            .InstancePerLifetimeScope();

        builder.RegisterType<Transaction>()
            .As<ITransaction>();

        // The database as a whole, for the host. It takes a context of its own per call, from the
        // scope it is resolved in: a tenant scope's is that tenant's database.
        builder.RegisterType<StorageDatabase<TContext>>()
            .As<IStorageDatabase>();

        // The rules over the whole model of a product with business modules (ADR 0011). Without a
        // module that declares storage it does nothing.
        builder.RegisterType<ModuleBoundaryPolicy>()
            .As<IModelConfiguration>()
            .InstancePerLifetimeScope();
    }
}
