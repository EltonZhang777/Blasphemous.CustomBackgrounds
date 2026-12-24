using System;
using System.Collections.Generic;

namespace Blasphemous.CustomBackgrounds.Components.Animations;

/// <summary>
/// Pure ownership tracker for resources acquired while constructing one animation. Until
/// <see cref="Commit"/> the resources are tentative; abandoning construction releases every
/// tracked resource in reverse acquisition order, suppressing cleanup failures so the original
/// construction failure is never replaced. Tests inject the release operation; production
/// supplies Unity's Destroy call.
/// </summary>
internal sealed class AnimationConstructionLease<T>
{
    private readonly List<T> resources = new List<T>();
    private readonly Action<T> release;
    private bool committed;

    internal AnimationConstructionLease(Action<T> release)
    {
        this.release = release ?? throw new ArgumentNullException(nameof(release));
    }

    internal int ResourceCount => resources.Count;
    internal bool IsCommitted => committed;

    internal void Track(T resource)
    {
        if (committed)
            throw new InvalidOperationException("A committed animation construction lease cannot acquire more resources.");
        resources.Add(resource);
    }

    /// <summary>Transfers all tracked resources to the completed animation; later release is a no-op.</summary>
    internal void Commit()
    {
        committed = true;
        resources.Clear();
    }

    /// <summary>Releases only an uncommitted construction, once, newest resource first.</summary>
    internal void ReleaseIfUncommitted()
    {
        if (committed)
            return;

        for (int index = resources.Count - 1; index >= 0; index--)
        {
            try
            {
                release(resources[index]);
            }
            catch (Exception)
            {
                // Destruction is best-effort and must not mask the concrete import failure.
            }
        }
        resources.Clear();
    }
}
