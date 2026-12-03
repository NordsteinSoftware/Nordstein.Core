using Autofac;
using Autofac.Builder;
using Autofac.Core;
using Autofac.Core.Lifetime;
using Nordstein.Core.Common.Tenancy.Internal;

namespace Nordstein.Core.Common.Tenancy;

/// <summary>
/// The tenant scope: the lifetime scope that holds everything belonging to one tenant, between the
/// container (the process) and a unit of work (a request, a job run).
/// </summary>
/// <remarks>
/// <para>
/// A tenant is one organisation that licenses a product and owns its data. What belongs to one
/// tenant (its database connection, its keys, its licence, its caches) is registered with
/// <see cref="InstancePerTenant"/> and so exists once per tenant scope. A container that never
/// begins a tenant scope serves one tenant, and the container itself is that tenant's scope:
/// <see cref="InstancePerTenant"/> then behaves as <c>SingleInstance</c>, and a product for one
/// tenant does nothing.
/// </para>
/// <para>
/// A deployment that serves several tenants begins one tenant scope per tenant with
/// <see cref="BeginTenantScope"/> and begins every unit of work inside the scope of its tenant.
/// What only a tenant has (the connection to its database, the place of its keys) is registered
/// in the tenant scopes alone, never in the container, so that a component of one tenant cannot
/// be built outside a tenant scope.
/// </para>
/// </remarks>
public static class TenantScopeExtensions
{
    /// <summary>
    /// Begins the scope of one tenant as a child of the container.
    /// </summary>
    /// <remarks>
    /// The caller owns the returned scope and disposes it when the tenant is no longer served;
    /// that disposes every instance registered with <see cref="InstancePerTenant"/> that the scope
    /// created. Disposing the container does not dispose the scope: dispose every tenant scope
    /// first, because a scope that outlives its container can resolve nothing new. Begin the units
    /// of work of the tenant with <c>BeginLifetimeScope</c> on the returned scope. Thread-safe.
    /// </remarks>
    /// <param name="container">The root lifetime scope of the process.</param>
    /// <param name="configure">
    /// Registers what only this tenant has, such as the options that name its database. A
    /// registration made here replaces the container's registration of the same service inside
    /// this tenant's scope. An exception it throws is passed on, and no scope is begun.
    /// </param>
    /// <returns>The tenant's scope.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="container"/> or <paramref name="configure"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="container"/> is not the root scope: a tenant scope lives beside the other
    /// tenants' scopes, never inside a unit of work or inside another tenant's scope.
    /// </exception>
    /// <exception cref="ObjectDisposedException"><paramref name="container"/> is disposed.</exception>
    public static ILifetimeScope BeginTenantScope(this ILifetimeScope container, Action<ContainerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(configure);
        if (!LifetimeScope.RootTag.Equals(container.Tag))
        {
            throw new InvalidOperationException(
                "A tenant scope is begun on the container, never inside a unit of work or another tenant's scope.");
        }

        return container.BeginLifetimeScope(TenantScopeLifetime.Tag, configure);
    }

    /// <summary>
    /// Shares one instance of the component per tenant: one per tenant scope, and one for the
    /// container where no tenant scope is begun.
    /// </summary>
    /// <remarks>
    /// Use it for a service that holds state or resources of one tenant; a service that holds none
    /// stays <c>SingleInstance</c>. The instance is created in the tenant scope, so its
    /// dependencies resolve there and see that tenant's registrations, and it is disposed with
    /// that scope. Resolved outside every tenant scope, the component is the container's own
    /// instance, which belongs to no tenant scope: in a deployment of several tenants, keep it
    /// from being built there by registering what it needs in the tenant scopes only. A
    /// <c>SingleInstance</c> component is built in the container, so one that depends on a
    /// per-tenant component gets that instance of no tenant: what uses a per-tenant component is
    /// itself per tenant or shorter-lived.
    /// <para>
    /// Made in the configuration callback of a scope instead of on the container's builder, the
    /// registration is kept by that scope, as a <c>SingleInstance</c> registration made there is:
    /// one instance for the scope and what it encloses, disposed with it. In the callback of
    /// <see cref="BeginTenantScope"/> that is one instance for that tenant.
    /// </para>
    /// </remarks>
    /// <typeparam name="TLimit">The registration's limit type.</typeparam>
    /// <typeparam name="TActivatorData">The registration's activator data.</typeparam>
    /// <typeparam name="TRegistrationStyle">The registration's style.</typeparam>
    /// <param name="registration">The registration to share per tenant.</param>
    /// <returns><paramref name="registration"/>, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="registration"/> is null.</exception>
    public static IRegistrationBuilder<TLimit, TActivatorData, TRegistrationStyle> InstancePerTenant<TLimit, TActivatorData, TRegistrationStyle>(
        this IRegistrationBuilder<TLimit, TActivatorData, TRegistrationStyle> registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        registration.RegistrationData.Sharing = InstanceSharing.Shared;
        registration.RegistrationData.Lifetime = new TenantScopeLifetime();
        return registration;
    }
}
