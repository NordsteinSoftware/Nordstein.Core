using System.Reflection;
using Autofac;
using Nordstein.Core.Common.Modules;
using Nordstein.Core.Storage.Internal;

namespace Nordstein.Core.Storage;

/// <summary>
/// The storage part of a business module's declaration.
/// </summary>
public static class BusinessModuleStorageExtensions
{
    /// <summary>
    /// Declares the assembly that holds the module's stored entities: each is discovered there
    /// with its configuration, its repository and, where it is cacheable, its cache, as
    /// <see cref="StorageFoundationModule{TContext}"/> does for a product that declares no
    /// business module.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The product registers the storage foundation itself, once, with
    /// <see cref="StorageFoundationModule{TContext}"/>: one context holds the model of every
    /// module, so one transaction can span modules. Without the foundation the module's
    /// repositories cannot be resolved.
    /// </para>
    /// <para>
    /// What is declared here is held to two rules when the model is built. The module's tables and
    /// views live in the database schema named by the module's key: a mapping leaves the schema
    /// out, and one that names another schema is refused. And no foreign key joins a type of the
    /// module with a type outside it, and no type derives from a type outside it: a record of
    /// another module is referred to by its id. A mapped type belongs to the module when a type
    /// of the module owns it (wherever the owned type is declared), when it is a stored entity
    /// found here, when it is declared in <paramref name="storageAssembly"/>, when it derives
    /// from a type of the module, or when it is the join table of a relation between two types of
    /// the module.
    /// </para>
    /// <para>
    /// A module with several storage assemblies calls this once for each.
    /// </para>
    /// </remarks>
    /// <param name="module">The declaration of the module.</param>
    /// <param name="storageAssembly">The assembly of the module's stored entities.</param>
    /// <param name="additionalEntities">
    /// Storage-only entities that carry no id (and so do not implement <see cref="IEntity"/>).
    /// Null is taken as none.
    /// </param>
    /// <returns><paramref name="module"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="module"/> or <paramref name="storageAssembly"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A stored entity of the assembly is declared by another business module or by the product
    /// already, or it lacks its configuration or its repository.
    /// </exception>
    public static IBusinessModuleBuilder UseStorage(
        this IBusinessModuleBuilder module,
        Assembly storageAssembly,
        params Type[] additionalEntities)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(storageAssembly);
        var registrar = new StoredEntityRegistrar(storageAssembly.GetTypes(), additionalEntities ?? [], module.Descriptor.Key);
        IReadOnlyCollection<Type> storedEntityTypes = registrar.Register(module.ContainerBuilder);
        module.ContainerBuilder.RegisterInstance(new ModuleStorage(module.Descriptor.Key, storageAssembly, storedEntityTypes));
        return module;
    }
}
