using Autofac;

namespace Nordstein.Core.Common.Modules.Internal;

/// <summary>
/// The declaration handed to one call of <see cref="BusinessModule.Declare"/>.
/// </summary>
internal sealed class BusinessModuleBuilder : IBusinessModuleBuilder
{
    /// <summary>
    /// Creates the declaration of <paramref name="module"/> on <paramref name="container"/>.
    /// </summary>
    /// <param name="module">The module that is being declared.</param>
    /// <param name="container">The builder of the container the module is registered in.</param>
    public BusinessModuleBuilder(BusinessModuleDescriptor module, ContainerBuilder container)
    {
        Module = module;
        Container = container;
    }

    /// <inheritdoc />
    public BusinessModuleDescriptor Module { get; }

    /// <inheritdoc />
    public ContainerBuilder Container { get; }
}
