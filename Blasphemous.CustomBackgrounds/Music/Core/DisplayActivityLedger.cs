using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// Pure normalized activity at one real display boundary. Additions are always ordered before
// removals so a replacement installs its new owner before the old interval leaves.
internal sealed class DisplayActivityDelta
{
    internal string Group { get; private set; }
    internal string Position { get; private set; }
    internal string[] BecameActive { get; private set; }
    internal string[] NoLongerActive { get; private set; }

    internal bool IsEmpty => BecameActive.Length == 0 && NoLongerActive.Length == 0;

    internal static DisplayActivityDelta Create(string group, string position, List<string> added, List<string> removed)
    {
        return new DisplayActivityDelta
        {
            Group = group,
            Position = position,
            BecameActive = added.ToArray(),
            NoLongerActive = removed.ToArray(),
        };
    }
}

// The single ordering rule for normalized display activity. Callers supply coordinator/runtime
// effects; this type is deterministic and contains no position-specific branches.
internal static class DisplayActivityDispatch
{
    internal static void Apply(DisplayActivityDelta delta, Action beforeAdditions, Action<string> becameActive, Action<string> noLongerActive)
    {
        if (delta == null || delta.IsEmpty)
        {
            return;
        }

        if (delta.BecameActive.Length > 0 && beforeAdditions != null)
        {
            beforeAdditions();
        }

        foreach (string id in delta.BecameActive)
        {
            becameActive(id);
        }

        foreach (string id in delta.NoLongerActive)
        {
            noLongerActive(id);
        }
    }
}

// Production-side bookkeeping only: observed game lifecycle methods report which registered
// identities are actually displayed in a real group/interval. No game visuals and no ownership
// policy live here. Multiple groups (and overlapping intervals at one position) may contribute
// identities; an identity is active while any real group still contains it.
internal sealed class DisplayActivityLedger
{
    private sealed class DisplayGroup
    {
        internal string Name;
        internal string Position;
        internal string[] Identities;
    }

    private readonly Dictionary<string, DisplayGroup> _groups = new Dictionary<string, DisplayGroup>(StringComparer.Ordinal);
    private readonly List<string> _activeOrder = new List<string>();

    internal int ActiveGroupCount => _groups.Count;
    internal int ActiveIdentityCount => _activeOrder.Count;
    internal string[] ActiveOrder => _activeOrder.ToArray();

    internal DisplayActivityDelta ApplyGroup(string groupName, string position, IEnumerable<string> displayedIds)
    {
        RequireName(groupName, nameof(groupName));
        RequireName(position, nameof(position));
        string[] normalized = Normalize(displayedIds);
        List<DisplayGroup> retained = new List<DisplayGroup>();
        foreach (KeyValuePair<string, DisplayGroup> pair in _groups)
        {
            if (!string.Equals(pair.Key, groupName, StringComparison.Ordinal))
            {
                retained.Add(pair.Value);
            }
        }

        return Rebuild(groupName, position, retained, normalized);
    }

    // Used by coroutine-driven displays. Each invocation receives a unique group name; a new
    // visible message/death supersedes older intervals at that position, while stale End(token)
    // calls are harmless because their old group is already gone.
    internal DisplayActivityDelta OpenExclusive(string groupName, string position, IEnumerable<string> displayedIds)
    {
        RequireName(groupName, nameof(groupName));
        RequireName(position, nameof(position));
        string[] normalized = Normalize(displayedIds);
        List<DisplayGroup> retained = new List<DisplayGroup>();
        foreach (KeyValuePair<string, DisplayGroup> pair in _groups)
        {
            if (!string.Equals(pair.Value.Position, position, StringComparison.Ordinal))
            {
                retained.Add(pair.Value);
            }
        }

        return Rebuild(groupName, position, retained, normalized);
    }

    internal DisplayActivityDelta CloseGroup(string groupName)
    {
        RequireName(groupName, nameof(groupName));
        DisplayGroup removed;
        if (!_groups.TryGetValue(groupName, out removed))
        {
            return DisplayActivityDelta.Create(groupName, null, new List<string>(), new List<string>());
        }

        List<DisplayGroup> retained = new List<DisplayGroup>();
        foreach (KeyValuePair<string, DisplayGroup> pair in _groups)
        {
            if (!string.Equals(pair.Key, groupName, StringComparison.Ordinal))
            {
                retained.Add(pair.Value);
            }
        }

        return Rebuild(groupName, removed.Position, retained, new string[0]);
    }

    internal DisplayActivityDelta RemovePosition(string position)
    {
        RequireName(position, nameof(position));
        List<DisplayGroup> retained = new List<DisplayGroup>();
        foreach (KeyValuePair<string, DisplayGroup> pair in _groups)
        {
            if (!string.Equals(pair.Value.Position, position, StringComparison.Ordinal))
            {
                retained.Add(pair.Value);
            }
        }

        return Rebuild(null, position, retained, new string[0]);
    }

    internal DisplayActivityDelta Reset()
    {
        List<string> removed = new List<string>();
        foreach (string id in _activeOrder)
        {
            removed.Add(id);
        }

        _groups.Clear();
        _activeOrder.Clear();
        return DisplayActivityDelta.Create(null, null, new List<string>(), removed);
    }

    private DisplayActivityDelta Rebuild(string changedGroup, string position, List<DisplayGroup> retained, string[] addedIdentities)
    {
        Dictionary<string, int> oldCounts = Count(_groups.Values);
        _groups.Clear();
        foreach (DisplayGroup group in retained)
        {
            _groups.Add(group.Name, group);
        }

        bool changedGroupEmpty = addedIdentities.Length == 0;
        if (!changedGroupEmpty)
        {
            _groups.Add(changedGroup, new DisplayGroup
            {
                Name = changedGroup,
                Position = position,
                Identities = addedIdentities,
            });
        }

        Dictionary<string, int> newCounts = Count(_groups.Values);
        List<string> becameActive = new List<string>();
        if (!changedGroupEmpty)
        {
            foreach (string id in addedIdentities)
            {
                if (!oldCounts.ContainsKey(id) && !becameActive.Contains(id))
                {
                    becameActive.Add(id);
                }
            }
        }

        List<string> noLongerActive = new List<string>();
        List<string> nextOrder = new List<string>();
        foreach (string id in _activeOrder)
        {
            if (newCounts.ContainsKey(id))
            {
                nextOrder.Add(id);
            }
            else
            {
                noLongerActive.Add(id);
            }
        }

        foreach (string id in becameActive)
        {
            nextOrder.Add(id);
        }

        _activeOrder.Clear();
        _activeOrder.AddRange(nextOrder);
        return DisplayActivityDelta.Create(changedGroup, position, becameActive, noLongerActive);
    }

    private static Dictionary<string, int> Count(IEnumerable<DisplayGroup> groups)
    {
        Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (DisplayGroup group in groups)
        {
            foreach (string id in group.Identities)
            {
                int count;
                counts.TryGetValue(id, out count);
                counts[id] = count + 1;
            }
        }

        return counts;
    }

    private static string[] Normalize(IEnumerable<string> displayedIds)
    {
        if (displayedIds == null)
        {
            return new string[0];
        }

        List<string> normalized = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in displayedIds)
        {
            if (!string.IsNullOrEmpty(id) && seen.Add(id))
            {
                normalized.Add(id);
            }
        }

        return normalized.ToArray();
    }

    private static void RequireName(string value, string parameterName)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new ArgumentException("A non-empty display group/position name is required.", parameterName);
        }
    }
}
