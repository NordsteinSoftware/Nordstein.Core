using Autofac;

namespace Nordstein.Core.Common.Modules;

/// <summary>
/// What a business module declares itself on: handed to <see cref="BusinessModule.Declare"/>, it
/// names the module and gives access to the container's registrations.
/// </summary>
/// <remarks>
/// Each Core package adds the part of a declaration it understands as an extension method on this
/// interface (the domain model, the storage model, and later permissions, jobs and number
/// ranges), so a package learns nothing of the parts of another. An instance lives for one call
/// of <see cref="BusinessModule.Declare"/> and is not thread-safe.
/// </remarks>
public interface IBusinessModuleBuilder
{
    /// <summary>
    /// The key and the dependencies of the module that is being declared. Never null.
    /// </summary>
    BusinessModuleDescriptor Descriptor { get; }

    /// <summary>
    /// The builder of the container the module is registered in, for the module's own services and
    /// for the extension methods of the Core packages. Never null.
    /// </summary>
    ContainerBuilder ContainerBuilder { get; }
}
