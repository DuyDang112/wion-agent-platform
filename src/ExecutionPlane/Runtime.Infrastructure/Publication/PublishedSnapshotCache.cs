using System.Collections.Concurrent;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public sealed class PublishedSnapshotCache
{
    private readonly ConcurrentDictionary<(ProjectScope, Guid, string), PublishedExecutionSnapshot> _cache = new();
    private readonly object _gate = new();
    public bool TryGet(ProjectScope s, Guid id, string digest, out PublishedExecutionSnapshot? value) => _cache.TryGetValue((s, id, digest), out value);
    public void Put(ProjectScope s, PublishedExecutionSnapshot value)
    {
        lock (_gate)
        {
            if (_cache.Count >= 128) _cache.Clear();
            _cache.TryAdd((s, value.Manifest.DeploymentId, value.Digest), value);
        }
    }
}

