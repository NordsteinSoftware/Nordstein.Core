namespace Nordstein.Core.Common.Modules;

/// <summary>
/// What identifies a business module: its key and the keys of the modules it depends on.
/// </summary>
/// <remarks>
/// <para>
/// The key is permanent. It names the module's schema in the database and prefixes what the module
/// declares, so it is chosen once and never changed. A key is 1 to <see cref="MaxKeyLength"/>
/// characters: lower-case ASCII letters, digits and single underscores, starting with a letter
/// and not ending with an underscore. <c>public</c>, <c>information_schema</c> and every key that
/// starts with <c>pg_</c> are refused, because the database keeps those names for itself.
/// </para>
/// <para>
/// Immutable. Two descriptors are equal when their keys and their dependencies are equal.
/// </para>
/// </remarks>
public sealed record BusinessModuleDescriptor
{
    /// <summary>
    /// The longest key a module may have, in characters.
    /// </summary>
    public const int MaxKeyLength = 32;

    /// <summary>
    /// Creates the descriptor of the module <paramref name="key"/>.
    /// </summary>
    /// <param name="key">The module's key; see the remarks of the type for its form.</param>
    /// <param name="dependsOn">
    /// The keys of the modules this module uses. A key given more than once counts once. The
    /// collection is copied.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="key"/> or <paramref name="dependsOn"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="key"/> or an entry of <paramref name="dependsOn"/> is not a valid key, or
    /// <paramref name="dependsOn"/> names <paramref name="key"/> itself.
    /// </exception>
    public BusinessModuleDescriptor(string key, IEnumerable<string> dependsOn)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(dependsOn);
        RequireKey(key, nameof(key));
        string[] dependencies = [.. dependsOn];
        foreach (string dependency in dependencies)
        {
            RequireKey(dependency, nameof(dependsOn));
            if (string.Equals(dependency, key, StringComparison.Ordinal))
            {
                throw new ArgumentException($"The business module '{key}' cannot depend on itself.", nameof(dependsOn));
            }
        }

        Key = key;
        DependsOn = [.. dependencies.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The module's permanent key.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// The keys of the modules this module uses, each once, in ordinal order. Never null.
    /// </summary>
    public IReadOnlyList<string> DependsOn { get; }

    /// <summary>
    /// Compares the key and the dependencies.
    /// </summary>
    /// <param name="other">The descriptor to compare with, or null.</param>
    /// <returns>
    /// <see langword="true"/> when <paramref name="other"/> has the same key and the same
    /// dependencies.
    /// </returns>
    public bool Equals(BusinessModuleDescriptor? other)
        => other is not null
            && string.Equals(Key, other.Key, StringComparison.Ordinal)
            && DependsOn.SequenceEqual(other.DependsOn, StringComparer.Ordinal);

    /// <summary>
    /// A hash code consistent with <see cref="Equals(BusinessModuleDescriptor?)"/>.
    /// </summary>
    /// <returns>The hash code of the key and the dependencies.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Key, StringComparer.Ordinal);
        foreach (string dependency in DependsOn)
        {
            hash.Add(dependency, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }

    /// <summary>
    /// The key, followed by the dependencies when there are any.
    /// </summary>
    /// <returns>For example <c>sales (depends on parties, stock)</c>.</returns>
    public override string ToString()
        => DependsOn.Count == 0 ? Key : $"{Key} (depends on {string.Join(", ", DependsOn)})";

    private static void RequireKey(string? key, string parameterName)
    {
        if (!IsKey(key))
        {
            throw new ArgumentException(
                $"'{key}' is not a business module key. A key is 1 to {MaxKeyLength} characters: lower-case ASCII " +
                "letters, digits and single underscores, starting with a letter and not ending with an underscore; " +
                "'public', 'information_schema' and keys that start with 'pg_' are reserved.",
                parameterName);
        }
    }

    private static bool IsKey(string? key)
    {
        if (key is null || key.Length is 0 or > MaxKeyLength || key[0] is < 'a' or > 'z' || key[^1] == '_')
        {
            return false;
        }

        for (int index = 1; index < key.Length; index++)
        {
            char current = key[index];
            bool letterOrDigit = current is >= 'a' and <= 'z' or >= '0' and <= '9';
            bool singleUnderscore = current == '_' && key[index - 1] != '_';
            if (!letterOrDigit && !singleUnderscore)
            {
                return false;
            }
        }

        return key is not ("public" or "information_schema") && !key.StartsWith("pg_", StringComparison.Ordinal);
    }
}
