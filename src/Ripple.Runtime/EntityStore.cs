using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// Tracks which entities exist. Spawns and destroys are buffered: spawned entities become live, and
/// destroyed entities disappear, when <see cref="ApplyStructuralChanges"/> runs at the end of the frame.
/// </summary>
public sealed class EntityStore : IEntityStatus
{
    private readonly SortedSet<int> _live = new();
    private readonly SortedSet<int> _pendingSpawn = new();
    private readonly SortedSet<int> _pendingDestroy = new();

    public int NextId { get; private set; } = 1;

    /// <summary>Incremented on every spawn or destroy request; used for change detection of the built-in <c>Entities</c>.</summary>
    public long Version { get; private set; }

    public IReadOnlyCollection<int> Live => _live;

    /// <summary>Entities marked for destruction at the end of this frame.</summary>
    public IReadOnlyCollection<int> PendingDestroy => _pendingDestroy;

    public bool IsLive(int id) => _live.Contains(id);

    public bool IsPendingSpawn(int id) => _pendingSpawn.Contains(id);

    public bool Exists(int id) => _live.Contains(id) || _pendingSpawn.Contains(id);

    public Entity Spawn()
    {
        int id = NextId++;
        _pendingSpawn.Add(id);
        Version++;
        return new Entity(id);
    }

    public void Destroy(Entity e)
    {
        if (!Exists(e.Id)) return;
        if (_pendingDestroy.Add(e.Id)) Version++;
    }

    public readonly record struct StructuralChanges(IReadOnlyList<int> Spawned, IReadOnlyList<int> Destroyed)
    {
        public bool Any => Spawned.Count > 0 || Destroyed.Count > 0;
    }

    public StructuralChanges ApplyStructuralChanges()
    {
        List<int> destroyed = _pendingDestroy.ToList();
        foreach (int id in destroyed)
        {
            _live.Remove(id);
            _pendingSpawn.Remove(id); // spawned and destroyed in the same frame: never becomes live
        }
        List<int> spawned = _pendingSpawn.ToList();
        foreach (int id in spawned) _live.Add(id);
        _pendingSpawn.Clear();
        _pendingDestroy.Clear();
        return new StructuralChanges(spawned, destroyed);
    }

    // ---- Host-side (debug/test) operations that bypass buffering ----

    public Entity SpawnLiveNow()
    {
        int id = NextId++;
        _live.Add(id);
        Version++;
        return new Entity(id);
    }

    public void DestroyNow(int id)
    {
        if (_live.Remove(id) | _pendingSpawn.Remove(id)) Version++;
        _pendingDestroy.Remove(id);
    }

    // ---- History ----

    /// <summary>The live set, next id and version. Spawns and destroys are applied at the end of every frame, so nothing is pending.</summary>
    public EntitySnapshot Capture()
    {
        if (_pendingSpawn.Count > 0 || _pendingDestroy.Count > 0)
            throw new InvalidOperationException("Entity spawns or destroys are pending outside a frame; snapshots are taken at frame boundaries.");
        return new EntitySnapshot([.. _live], NextId, Version);
    }

    public void Restore(EntitySnapshot snapshot)
    {
        _live.Clear();
        _live.UnionWith(snapshot.Live);
        _pendingSpawn.Clear();
        _pendingDestroy.Clear();
        NextId = snapshot.NextId;
        Version = snapshot.Version;
    }
}

/// <summary>The entity store at a frame boundary, for history snapshots.</summary>
public sealed record EntitySnapshot(int[] Live, int NextId, long Version);
