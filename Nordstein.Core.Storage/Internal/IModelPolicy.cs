namespace Nordstein.Core.Storage.Internal;

/// <summary>
/// A rule over the whole model. <see cref="NordsteinDbContext"/> applies every policy after every
/// other <see cref="IModelConfiguration"/>, whatever the order of registration, so that a policy
/// sees what the product's configurations built.
/// </summary>
internal interface IModelPolicy : IModelConfiguration;
