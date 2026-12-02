using System.Reflection;
using Autofac;
using Nordstein.Core.Common.Modules;

namespace Nordstein.Core.Domain;

/// <summary>
/// The domain part of a business module's declaration.
/// </summary>
public static class BusinessModuleDomainExtensions
{
    /// <summary>
    /// Declares the assemblies that hold the module's domain model: its entities and domain
    /// objects, their factory delegates and generators are discovered there, as
    /// <see cref="Module"/> does for a product that declares no business module.
    /// </summary>
    /// <remarks>
    /// Brings the domain foundation with it, once for the container however many modules call it.
    /// A domain interface implemented in the assemblies of two modules is refused when the
    /// container is configured, as it is inside one product assembly.
    /// </remarks>
    /// <param name="module">The declaration of the module.</param>
    /// <param name="domainAssemblies">The assemblies of the module's domain model; at least one.</param>
    /// <returns><paramref name="module"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="module"/> or <paramref name="domainAssemblies"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="domainAssemblies"/> is empty.</exception>
    public static IBusinessModuleBuilder UseDomain(this IBusinessModuleBuilder module, params Assembly[] domainAssemblies)
    {
        ArgumentNullException.ThrowIfNull(module);
        module.ContainerBuilder.RegisterModule(new Module(domainAssemblies));
        return module;
    }
}
