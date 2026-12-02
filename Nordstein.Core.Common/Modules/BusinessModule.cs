using Autofac;
using Autofac.Core.Lifetime;
using Nordstein.Core.Common.Modules.Internal;

namespace Nordstein.Core.Common.Modules;

/// <summary>
/// The base of a business module's one declaration: an Autofac module that names the module and
/// declares, in <see cref="Declare"/>, everything it brings to the product.
/// </summary>
/// <remarks>
/// <para>
/// A business module is a self-contained part of a product (its entities, its storage model, its
/// services) that other modules use through its public contracts and through record ids only. A
/// product registers each of its modules once on the builder of its container; the modules then
/// appear in <see cref="IBusinessModuleCatalog"/>.
/// </para>
/// <para>
/// Building the container fails with <see cref="InvalidOperationException"/> when two modules
/// have the same key, when a module depends on a key nobody declares, or when modules depend on
/// each other in a cycle. Register a business module on the container's builder: declared in the
/// configuration callback of a child scope it is refused with
/// <see cref="InvalidOperationException"/> when that scope is begun, because the catalogue is one
/// for the process.
/// </para>
/// </remarks>
public abstract class BusinessModule : Autofac.Module
{
    /// <summary>
    /// Names the module.
    /// </summary>
    /// <param name="key">
    /// The module's permanent key; see <see cref="BusinessModuleDescriptor"/> for its form.
    /// </param>
    /// <param name="dependsOn">The keys of the modules this module uses.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="key"/> or <paramref name="dependsOn"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="key"/> or an entry of <paramref name="dependsOn"/> is not a valid key, or
    /// <paramref name="dependsOn"/> names <paramref name="key"/> itself.
    /// </exception>
    protected BusinessModule(string key, params string[] dependsOn)
    {
        Descriptor = new BusinessModuleDescriptor(key, dependsOn);
    }

    /// <summary>
    /// The module's key and dependencies. Never null.
    /// </summary>
    public BusinessModuleDescriptor Descriptor { get; }

    /// <summary>
    /// Registers the module in the catalogue and calls <see cref="Declare"/>.
    /// </summary>
    /// <param name="builder">The builder of the container the module is registered in.</param>
    protected sealed override void Load(ContainerBuilder builder)
    {
        base.Load(builder);
        builder.RegisterBusinessModuleCatalog();
        builder.RegisterInstance(Descriptor);

        // Refuse a wrong set of modules when the container is built, not when the catalogue is
        // first asked: a product must not start and fail later. One check per module is the simple
        // way to have at least one; they all read the same set.
        builder.RegisterBuildCallback(RequireAValidSetOfModules);
        Declare(new BusinessModuleBuilder(Descriptor, builder));
    }

    /// <summary>
    /// Declares what the module brings: its own services on
    /// <see cref="IBusinessModuleBuilder.ContainerBuilder"/>, and its domain and storage model through
    /// the extension methods of the Core packages.
    /// </summary>
    /// <remarks>
    /// Called once for each container the module is registered in, while that container is
    /// configured.
    /// </remarks>
    /// <param name="module">The declaration of this module.</param>
    protected abstract void Declare(IBusinessModuleBuilder module);

    private void RequireAValidSetOfModules(ILifetimeScope scope)
    {
        if (!LifetimeScope.RootTag.Equals(scope.Tag))
        {
            throw new InvalidOperationException(
                $"The business module '{Descriptor.Key}' is declared in the configuration of a child scope. " +
                "Register a business module on the builder of the container: the catalogue of modules is one " +
                "for the process.");
        }

        _ = scope.Resolve<IEnumerable<BusinessModuleDescriptor>>().InDependencyOrder();
    }
}
