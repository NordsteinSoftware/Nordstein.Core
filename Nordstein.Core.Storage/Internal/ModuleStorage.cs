using System.Reflection;

namespace Nordstein.Core.Storage.Internal;

/// <summary>
/// The stored entities one business module brought with one declaration of its storage.
/// </summary>
/// <param name="ModuleKey">The key of the business module.</param>
/// <param name="Assembly">
/// The module's storage assembly: a mapped type declared in it belongs to the module, whether it is
/// listed in <paramref name="StoredEntityTypes"/> or not. Null when the declaration names types
/// only.
/// </param>
/// <param name="StoredEntityTypes">
/// The stored entity types of the module. A listed type belongs to the module wherever it is
/// declared.
/// </param>
internal sealed record ModuleStorage(string ModuleKey, Assembly? Assembly, IReadOnlyCollection<Type> StoredEntityTypes);
