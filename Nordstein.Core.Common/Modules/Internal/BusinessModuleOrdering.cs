namespace Nordstein.Core.Common.Modules.Internal;

/// <summary>
/// Checks a set of declared business modules and puts it in dependency order.
/// </summary>
internal static class BusinessModuleOrdering
{
    /// <summary>
    /// Returns the modules, each after all the modules it depends on; modules that could come next
    /// at the same point follow in the ordinal order of their keys.
    /// </summary>
    /// <param name="modules">Every module declared in the container.</param>
    /// <returns>The modules in dependency order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="modules"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Two modules have the same key, a module depends on a key nobody declares, or modules
    /// depend on each other in a cycle. The message names them, in ordinal order.
    /// </exception>
    public static IReadOnlyList<BusinessModuleDescriptor> InDependencyOrder(
        this IEnumerable<BusinessModuleDescriptor> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        BusinessModuleDescriptor[] declared = [.. modules.OrderBy(module => module.Key, StringComparer.Ordinal)];

        string[] repeated = [.. declared
            .GroupBy(module => module.Key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)];
        if (repeated.Length > 0)
        {
            throw new InvalidOperationException(
                $"A business module key is declared more than once: {string.Join(", ", repeated)}. " +
                "A key names exactly one module.");
        }

        HashSet<string> known = declared.Select(module => module.Key).ToHashSet(StringComparer.Ordinal);
        string[] unknown = [.. declared.SelectMany(module => module.DependsOn
            .Where(dependency => !known.Contains(dependency))
            .Select(dependency => $"{module.Key} depends on {dependency}"))];
        if (unknown.Length > 0)
        {
            throw new InvalidOperationException(
                $"A business module depends on a module that is not declared: {string.Join("; ", unknown)}. " +
                "Register the missing module, or remove the dependency.");
        }

        var ordered = new List<BusinessModuleDescriptor>(declared.Length);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        List<BusinessModuleDescriptor> waiting = [.. declared];
        while (waiting.Count > 0)
        {
            BusinessModuleDescriptor? next = waiting.Find(module => module.DependsOn.All(placed.Contains));
            if (next is null)
            {
                throw new InvalidOperationException(
                    "Business modules depend on each other in a cycle, or on a module in one: " +
                    $"{string.Join(", ", waiting.Select(module => module.Key))}. " +
                    "A module may use another only in one direction.");
            }

            waiting.Remove(next);
            placed.Add(next.Key);
            ordered.Add(next);
        }

        return ordered;
    }
}
