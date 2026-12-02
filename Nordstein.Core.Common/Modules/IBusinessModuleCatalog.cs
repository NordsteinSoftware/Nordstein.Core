using System.Diagnostics.CodeAnalysis;

namespace Nordstein.Core.Common.Modules;

/// <summary>
/// The business modules the product is composed of, as declared with <see cref="BusinessModule"/>.
/// </summary>
/// <remarks>
/// One for the process and immutable: the modules are compiled into the product and declared when
/// the container is built. Empty for a product that declares none. Thread-safe.
/// </remarks>
public interface IBusinessModuleCatalog
{
    /// <summary>
    /// Every declared module, each after all the modules it depends on; modules that could come
    /// next at the same point follow in the ordinal order of their keys. Never null.
    /// </summary>
    IReadOnlyList<BusinessModuleDescriptor> Modules { get; }

    /// <summary>
    /// Finds a declared module by its key. Keys are compared ordinally.
    /// </summary>
    /// <param name="key">The key to look for.</param>
    /// <param name="module">The module, or null when none has that key.</param>
    /// <returns><see langword="true"/> when a module with that key is declared.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    bool TryGet(string key, [NotNullWhen(true)] out BusinessModuleDescriptor? module);
}
