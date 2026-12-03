using Autofac;

namespace Nordstein.Core.Common.Modules.Internal;

/// <summary>
/// Registers the catalogue of business modules.
/// </summary>
internal static class BusinessModuleRegistration
{
    /// <summary>
    /// Registers <see cref="IBusinessModuleCatalog"/>, one for the process, unless it is
    /// registered already. Called by <see cref="Nordstein.Core.Common.Module"/> and by every
    /// <see cref="BusinessModule"/>, so that the catalogue exists with or without the Common
    /// module and exactly once with both.
    /// </summary>
    /// <param name="builder">The builder of the container.</param>
    public static void RegisterBusinessModuleCatalog(this ContainerBuilder builder)
        => builder.RegisterType<BusinessModuleCatalog>()
            .As<IBusinessModuleCatalog>()
            .SingleInstance()
            .IfNotRegistered(typeof(IBusinessModuleCatalog));
}
