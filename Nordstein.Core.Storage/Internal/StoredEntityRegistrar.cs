using System.Reflection;
using Autofac;
using Nordstein.Core.Common.Tenancy;

namespace Nordstein.Core.Storage.Internal;

/// <summary>
/// Discovers the stored entities among the types of one storage assembly and registers each
/// with its configuration, its repository and, where it is cacheable, its cache.
/// </summary>
/// <remarks>
/// A stored entity is registered once per container. Asked again by the same owner (the product,
/// or the same business module) it is skipped; asked by another owner it is refused, because a
/// stored entity belongs to exactly one of them. Used while a container is configured, on one
/// thread.
/// </remarks>
internal sealed class StoredEntityRegistrar
{
    private const string OwnersKey = "Nordstein.Core.Storage.StoredEntityOwners";

    private readonly IReadOnlyCollection<Type> assemblyTypes;
    private readonly IReadOnlyCollection<Type> additionalEntities;
    private readonly string? moduleKey;

    /// <summary>
    /// Creates the registrar of the types of one storage assembly.
    /// </summary>
    /// <param name="assemblyTypes">
    /// Every type of the assembly that holds the stored entities, their configurations and their
    /// repositories.
    /// </param>
    /// <param name="additionalEntities">
    /// Storage-only entities that carry no id and are therefore not discovered.
    /// </param>
    /// <param name="moduleKey">
    /// The key of the business module that owns the assembly's entities, or null when the product
    /// owns them outside every business module.
    /// </param>
    public StoredEntityRegistrar(
        IReadOnlyCollection<Type> assemblyTypes,
        IReadOnlyCollection<Type> additionalEntities,
        string? moduleKey)
    {
        this.assemblyTypes = assemblyTypes;
        this.additionalEntities = additionalEntities;
        this.moduleKey = moduleKey;
    }

    /// <summary>
    /// Registers the stored entities that are not registered yet.
    /// </summary>
    /// <param name="builder">The builder of the container.</param>
    /// <returns>Every stored entity of the assembly, registered now or earlier by the same owner.</returns>
    /// <exception cref="InvalidOperationException">
    /// A stored entity is registered by another owner already, or it lacks its configuration or
    /// its repository.
    /// </exception>
    public IReadOnlyCollection<Type> Register(ContainerBuilder builder)
    {
        Dictionary<Type, string?> owners = OwnersOf(builder);
        Type[] storedEntityTypes = [.. assemblyTypes
            .Where(type => typeof(IEntity).IsAssignableFrom(type) && type is { IsInterface: false, IsAbstract: false })
            .Concat(additionalEntities)
            .Distinct()];
        foreach (Type storedEntityType in storedEntityTypes)
        {
            if (!owners.TryGetValue(storedEntityType, out string? owner))
            {
                owners[storedEntityType] = moduleKey;
                ConfigureEntity(storedEntityType, builder);
            }
            else if (!string.Equals(owner, moduleKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The stored entity {storedEntityType.Name} is declared by {Describe(owner)} and by " +
                    $"{Describe(moduleKey)}. A stored entity belongs to exactly one of them.");
            }
        }

        return storedEntityTypes;
    }

    private static Dictionary<Type, string?> OwnersOf(ContainerBuilder builder)
    {
        Dictionary<Type, string?> owners = [];
        if (builder.Properties.TryGetValue(OwnersKey, out object? stored) && stored is Owners known)
        {
            if (ReferenceEquals(known.Properties, builder.Properties))
            {
                return known.ByType;
            }

            // The builder of a child scope reads the properties of the container it is begun in.
            // What the container registered counts in the scope too, but what the scope adds must
            // not count for its siblings: continue on a copy.
            owners = new Dictionary<Type, string?>(known.ByType);
        }

        builder.Properties[OwnersKey] = new Owners(builder.Properties, owners);
        return owners;
    }

    // Who owns which stored entity, together with the properties it was recorded in: that tells
    // a builder's own record from one it inherited.
    private sealed record Owners(IDictionary<string, object?> Properties, Dictionary<Type, string?> ByType);

    private static string Describe(string? owner)
        => owner is null ? "the product, outside every business module" : $"the business module '{owner}'";

    private void ConfigureEntity(Type storedEntityType, ContainerBuilder builder)
    {
        builder.RegisterType(storedEntityType)
            .AsSelf();

        var configurationBaseType = typeof(AbstractEntityConfiguration<>).MakeGenericType(storedEntityType);

        // find the type that derives from configurationBaseType
        Type configurationType = assemblyTypes
                                     .SingleOrDefault(t => t.IsSubclassOf(configurationBaseType))
                                 ?? throw new InvalidOperationException(
                                     $"No configuration type found for entity type {storedEntityType.Name}");

        builder
            .RegisterType(configurationType)
            .AsImplementedInterfaces()
            .InstancePerLifetimeScope();

        // get the StoredDomainEntity attribute to locate the associated Domain Entity Type
        var domainEntityType = storedEntityType.GetDomainEntityType();
        if (domainEntityType != null)
        {
            var repositoryBaseType = typeof(AbstractRepository<,>).MakeGenericType(domainEntityType, storedEntityType);
            // find the type that derives from repositoryBaseType
            Type repositoryType = assemblyTypes
                                      .SingleOrDefault(t => t.IsSubclassOf(repositoryBaseType))
                                  ?? throw new InvalidOperationException(
                                      $"No repository type found for entity type {storedEntityType.Name}");

            // register repository type as all registered interfaces
            foreach (Type interfaceType in repositoryType.GetInterfaces())
            {
                builder.RegisterType(repositoryType).As(interfaceType);
            }

            // opt-in in-memory cache for slow-changing reference data
            if (storedEntityType.GetCustomAttribute<CacheableAttribute>() != null)
            {
                // The invalidation registry is shared by every scope of one tenant; the cache that
                // consults it is NOT shared. Cached domain entities hold the repository they were
                // materialized from, which closes over its resolving lifetime scope — caching them
                // in the root container would hand out entities bound to a disposed request scope.
                // Keeping the entries scope-local and the *versions* tenant-wide gives cross-scope
                // write-through invalidation without reintroducing that. One registry per tenant,
                // not per process: a tenant has a database of its own, so a write of one tenant
                // says nothing about the rows of another (ADR 0010). See EntityCacheVersions.
                Type versionsType = typeof(EntityCacheVersions<>).MakeGenericType(domainEntityType);
                builder.RegisterType(versionsType).AsSelf().InstancePerTenant();

                Type cacheImpl = typeof(EntityCache<>).MakeGenericType(domainEntityType);
                Type cacheInterface = typeof(IEntityCache<>).MakeGenericType(domainEntityType);
                builder.RegisterType(cacheImpl).As(cacheInterface).InstancePerLifetimeScope();
            }
        }
    }
}
