namespace Vaelmoor.Core;

/// <summary>
/// Untyped view over a <see cref="ComponentPool{T}"/>. <see cref="EntityManager"/> uses it to clean up
/// every pool when an entity is destroyed, without boxing the component payload.
/// </summary>
internal interface IComponentPool
{
    Type ComponentType { get; }

    int Count { get; }

    bool Remove(int entity);

    void Clear();
}
