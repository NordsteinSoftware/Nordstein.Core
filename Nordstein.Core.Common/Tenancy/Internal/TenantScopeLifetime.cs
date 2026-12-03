using Autofac.Core;
using Autofac.Core.Lifetime;

namespace Nordstein.Core.Common.Tenancy.Internal;

/// <summary>
/// The lifetime behind <see cref="TenantScopeExtensions.InstancePerTenant"/>: a shared instance
/// lives in the nearest tenant scope, and in the container where no tenant scope encloses the
/// resolving scope.
/// </summary>
/// <remarks>
/// Stateless and thread-safe.
/// </remarks>
// WHY a RootScopeLifetime and not a matching-scope lifetime on the two tags: to the container this
// lifetime is a root lifetime, with the tenant scope as the root of its tenant. Autofac therefore
// treats a registration made in the configuration callback of a child scope exactly as it treats
// SingleInstance there: one instance for that scope. A lifetime that named the container's tag
// would be refused in every such callback, the tenant scope's own included, because its instances
// would be kept by an ancestor of the scope that holds the registration. TenantScopeTests pins
// both behaviours.
internal sealed class TenantScopeLifetime : RootScopeLifetime, IComponentLifetime
{
    /// <summary>
    /// The tag of a tenant's lifetime scope. A value of Core's own, so that no scope a product or
    /// a framework tags is taken for a tenant by accident.
    /// </summary>
    internal const string Tag = "Nordstein.Core.Common.Tenancy.TenantScope";

    /// <summary>
    /// Finds the scope that keeps the shared instance for a resolve in
    /// <paramref name="mostNestedVisibleScope"/>.
    /// </summary>
    /// <param name="mostNestedVisibleScope">The scope the component is resolved in.</param>
    /// <returns>
    /// The nearest tenant scope at or above <paramref name="mostNestedVisibleScope"/>, or the
    /// container when there is none.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="mostNestedVisibleScope"/> is null.
    /// </exception>
    public new ISharingLifetimeScope FindScope(ISharingLifetimeScope mostNestedVisibleScope)
    {
        ArgumentNullException.ThrowIfNull(mostNestedVisibleScope);
        for (ISharingLifetimeScope? scope = mostNestedVisibleScope; scope is not null; scope = scope.ParentLifetimeScope)
        {
            if (Tag.Equals(scope.Tag))
            {
                return scope;
            }
        }

        return mostNestedVisibleScope.RootLifetimeScope;
    }
}
