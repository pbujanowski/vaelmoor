namespace Vaelmoor.Core;

/// <summary>
/// A gameplay system executed by <see cref="World"/> in deterministic registration order.
/// Implementations must not allocate on the heap inside <see cref="Update"/>.
/// </summary>
public interface ISystem
{
    void Update(float dt);
}
