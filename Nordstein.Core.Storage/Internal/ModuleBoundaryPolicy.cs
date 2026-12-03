using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Nordstein.Core.Storage.Internal;

/// <summary>
/// Holds the model of a product with business modules to the two rules of ADR 0011: the tables and
/// views of a module live in the schema named by the module's key, and no foreign key crosses the
/// boundary of a module.
/// </summary>
/// <remarks>
/// <para>
/// The module of a mapped type is: for an owned type, the module of its owner, wherever the owned
/// type is declared, because it is stored with its owner. Otherwise, in this order: the module
/// that lists its CLR type; the module whose storage assembly declares its CLR type; the module
/// of its base type; and for a type without a CLR type of its own (the join table of a
/// many-to-many relation) the module of the types it joins, when they all belong to one. Every
/// other type belongs to no module.
/// </para>
/// <para>
/// Does nothing in a product that declares no business module. Holds no state beyond the
/// declarations it was given, so one instance may configure any number of models.
/// </para>
/// </remarks>
internal sealed class ModuleBoundaryPolicy : IModelPolicy
{
    private readonly Dictionary<Type, string> moduleByType = [];
    private readonly Dictionary<Assembly, string> moduleByAssembly = [];

    /// <summary>
    /// Creates the policy for the storage the business modules declared.
    /// </summary>
    /// <param name="modules">One entry per storage declaration of a business module.</param>
    /// <exception cref="ArgumentNullException"><paramref name="modules"/> is null.</exception>
    public ModuleBoundaryPolicy(IEnumerable<ModuleStorage> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        foreach (ModuleStorage module in modules)
        {
            if (module.Assembly is not null)
            {
                moduleByAssembly[module.Assembly] = module.ModuleKey;
            }

            foreach (Type storedEntityType in module.StoredEntityTypes)
            {
                moduleByType[storedEntityType] = module.ModuleKey;
            }
        }
    }

    /// <summary>
    /// Sets the schema of every table and view of a module and refuses a model that breaks one of
    /// the two rules.
    /// </summary>
    /// <param name="builder">The builder of the model, after the product's configurations ran.</param>
    /// <exception cref="InvalidOperationException">
    /// A table or view of a module is mapped to another schema than the module's key, a foreign
    /// key joins types that do not belong to the same module, or a type derives from a type of
    /// another module.
    /// </exception>
    public void CreateModel(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (moduleByType.Count == 0 && moduleByAssembly.Count == 0)
        {
            return;
        }

        IMutableEntityType[] entityTypes = [.. builder.Model.GetEntityTypes()];
        foreach (IMutableEntityType entityType in entityTypes)
        {
            RequireTheModuleOfTheBaseType(entityType);
            foreach (IMutableForeignKey foreignKey in entityType.GetDeclaredForeignKeys())
            {
                RequireOneModule(foreignKey);
            }
        }

        foreach (IMutableEntityType entityType in entityTypes)
        {
            if (ModuleOf(entityType) is { } module)
            {
                PlaceInSchema(entityType, module);
            }
        }
    }

    private void RequireTheModuleOfTheBaseType(IMutableEntityType entityType)
    {
        if (entityType.BaseType is not { } baseType)
        {
            return;
        }

        string? derived = ModuleOf(entityType);
        string? inherited = ModuleOf(baseType);
        if (!string.Equals(derived, inherited, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"A type hierarchy crosses a module boundary: {entityType.DisplayName()} ({Describe(derived)}) " +
                $"derives from {baseType.DisplayName()} ({Describe(inherited)}). A stored type and the types " +
                "derived from it belong to one module.");
        }
    }

    private void RequireOneModule(IMutableForeignKey foreignKey)
    {
        string? dependent = ModuleOf(foreignKey.DeclaringEntityType);
        string? principal = ModuleOf(foreignKey.PrincipalEntityType);
        if (!string.Equals(dependent, principal, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"A foreign key crosses a module boundary: {foreignKey.DeclaringEntityType.DisplayName()} " +
                $"({Describe(dependent)}) references {foreignKey.PrincipalEntityType.DisplayName()} " +
                $"({Describe(principal)}). A record outside the module is referred to by its id, without a " +
                "foreign key and without a navigation.");
        }
    }

    private static void PlaceInSchema(IMutableEntityType entityType, string module)
    {
        // A derived type of a hierarchy in one table has no table of its own; so has a type that
        // is stored inside a JSON column of its owner.
        bool sharesTheTableOfItsBase = entityType.BaseType is not null
            && entityType.GetMappingStrategy() is null or RelationalAnnotationNames.TphMappingStrategy;
        if (sharesTheTableOfItsBase || entityType.IsMappedToJson())
        {
            return;
        }

        if (entityType.GetTableName() is not null)
        {
            RequireSchema(entityType, module, entityType[RelationalAnnotationNames.Schema]);
            entityType.SetSchema(module);
        }

        if (entityType.GetViewName() is not null)
        {
            RequireSchema(entityType, module, entityType[RelationalAnnotationNames.ViewSchema]);
            entityType.SetViewSchema(module);
        }
    }

    private static void RequireSchema(IMutableEntityType entityType, string module, object? configured)
    {
        if (configured is string schema && !string.Equals(schema, module, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{entityType.DisplayName()} belongs to the business module '{module}' and is mapped to the " +
                $"schema '{schema}'. The tables and views of a module live in the schema named by its key: " +
                "leave the schema out of the mapping.");
        }
    }

    private string? ModuleOf(IReadOnlyEntityType entityType)
    {
        // An owned type is stored with its owner, wherever its CLR type is declared.
        if (entityType.FindOwnership() is { } ownership)
        {
            return ModuleOf(ownership.PrincipalEntityType);
        }

        if (DeclaredModuleOf(entityType) is { } declared)
        {
            return declared;
        }

        if (entityType.BaseType is { } baseType)
        {
            return ModuleOf(baseType);
        }

        if (!entityType.HasSharedClrType)
        {
            return null;
        }

        // A join table has no CLR type of its own: it belongs to the module of what it joins, when
        // that is one module. Another type without a CLR type counts as outside every module, so
        // that a type of this kind that refers to itself or to its like ends the search.
        string?[] joined = [.. entityType.GetForeignKeys()
            .Select(foreignKey => foreignKey.PrincipalEntityType.HasSharedClrType
                ? null
                : ModuleOf(foreignKey.PrincipalEntityType))
            .Distinct(StringComparer.Ordinal)];
        return joined.Length == 1 ? joined[0] : null;
    }

    private string? DeclaredModuleOf(IReadOnlyEntityType entityType)
    {
        if (entityType.HasSharedClrType)
        {
            return null;
        }

        if (moduleByType.TryGetValue(entityType.ClrType, out string? listed))
        {
            return listed;
        }

        return moduleByAssembly.GetValueOrDefault(entityType.ClrType.Assembly);
    }

    private static string Describe(string? module)
        => module is null ? "no business module" : $"business module '{module}'";
}
