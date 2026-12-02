using Autofac;

namespace Nordstein.Core.Common.Modules.Internal;

/// <summary>
/// The declaration handed to one call of <see cref="BusinessModule.Declare"/>.
/// </summary>
internal sealed class BusinessModuleBuilder : IBusinessModuleBuilder
{
    /// <summary>
    /// Creates the declaration of <paramref name="descriptor"/> on <paramref name="containerBuilder"/>.
    /// </summary>
    /// <param name="descriptor">The module that is being declared.</param>
    /// <param name="containerBuilder">The builder of the container the module is registered in.</param>
    public BusinessModuleBuilder(BusinessModuleDescriptor descriptor, ContainerBuilder containerBuilder)
    {
        Descriptor = descriptor;
        ContainerBuilder = containerBuilder;
    }

    /// <inheritdoc />
    public BusinessModuleDescriptor Descriptor { get; }

    /// <inheritdoc />
    public ContainerBuilder ContainerBuilder { get; }
}
