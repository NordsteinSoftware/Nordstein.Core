using System.Diagnostics.CodeAnalysis;

namespace Nordstein.Core.Common.Modules.Internal;

/// <summary>
/// The catalogue of the declared business modules. See <see cref="IBusinessModuleCatalog"/>.
/// </summary>
/// <remarks>
/// Immutable after construction, so safe for concurrent readers.
/// </remarks>
internal sealed class BusinessModuleCatalog : IBusinessModuleCatalog
{
    private readonly Dictionary<string, BusinessModuleDescriptor> byKey;

    /// <summary>
    /// Orders the declared modules.
    /// </summary>
    /// <param name="modules">Every module declared in the container.</param>
    /// <exception cref="InvalidOperationException">
    /// Two modules have the same key, a module depends on a key nobody declares, or modules
    /// depend on each other in a cycle.
    /// </exception>
    public BusinessModuleCatalog(IEnumerable<BusinessModuleDescriptor> modules)
    {
        Modules = modules.InDependencyOrder();
        byKey = Modules.ToDictionary(module => module.Key, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public IReadOnlyList<BusinessModuleDescriptor> Modules { get; }

    /// <inheritdoc />
    public bool TryGet(string key, [NotNullWhen(true)] out BusinessModuleDescriptor? module)
    {
        ArgumentNullException.ThrowIfNull(key);
        return byKey.TryGetValue(key, out module);
    }
}
