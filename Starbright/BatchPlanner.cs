using System;
using System.Collections.Generic;

namespace Starbright;

internal static class BatchPlanner
{
    public static List<Job> Group(IReadOnlyList<Job> waiting, bool? activeLarge)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        var original = new List<Job>(waiting);
        if (original.Count < 2) return original;

        var candidate = Reorder(original, activeLarge);
        return Switches(candidate, activeLarge) < Switches(original, activeLarge)
            ? candidate
            : original;
    }

    public static int Switches(IReadOnlyList<Job> waiting, bool? activeLarge)
    {
        ArgumentNullException.ThrowIfNull(waiting);
        if (waiting.Count == 0) return 0;

        var count = 0;
        var previousLarge = IsLarge(waiting[0]);
        if (activeLarge.HasValue && activeLarge.Value != previousLarge) count++;
        for (var i = 1; i < waiting.Count; i++)
        {
            var currentLarge = IsLarge(waiting[i]);
            if (currentLarge != previousLarge) count++;
            previousLarge = currentLarge;
        }
        return count;
    }

    private static List<Job> Reorder(List<Job> jobs, bool? activeLarge)
    {
        var locked = new bool[jobs.Count];
        LockMixedSpans(jobs, locked);

        var result = new List<Job>(jobs.Count);
        var index = 0;
        while (index < jobs.Count)
        {
            if (locked[index])
            {
                while (index < jobs.Count && locked[index]) result.Add(jobs[index++]);
                continue;
            }

            var start = index;
            while (index < jobs.Count && !locked[index]) index++;
            var previous = start == 0 ? (activeLarge ?? IsLarge(jobs[0])) : IsLarge(jobs[start - 1]);
            bool? next = index < jobs.Count ? IsLarge(jobs[index]) : null;
            AppendSegment(jobs, start, index, previous, next, result);
        }
        return result;
    }

    private static void AppendSegment(
        List<Job> jobs,
        int start,
        int end,
        bool previous,
        bool? next,
        List<Job> result)
    {
        var large = new List<Job>();
        var small = new List<Job>();
        for (var i = start; i < end; i++)
        {
            if (IsLarge(jobs[i])) large.Add(jobs[i]);
            else small.Add(jobs[i]);
        }

        if (large.Count == 0)
        {
            result.AddRange(small);
            return;
        }
        if (small.Count == 0)
        {
            result.AddRange(large);
            return;
        }

        var largeCost = SegmentCost(true, previous, next);
        var smallCost = SegmentCost(false, previous, next);
        var largeFirst = largeCost != smallCost ? largeCost < smallCost : previous;
        result.AddRange(largeFirst ? large : small);
        result.AddRange(largeFirst ? small : large);
    }

    private static int SegmentCost(bool largeFirst, bool previous, bool? next)
    {
        var startFamily = largeFirst;
        var endFamily = !largeFirst;
        var cost = startFamily == previous ? 0 : 1;
        cost += 1;
        if (next.HasValue && next.Value != endFamily) cost++;
        return cost;
    }

    private static void LockMixedSpans(List<Job> jobs, bool[] locked)
    {
        var sets = new Dictionary<string, Span>();
        for (var i = 0; i < jobs.Count; i++)
        {
            if (jobs[i].Sheet is { } sheet) Track(sets, "sheet:" + sheet, i, IsLarge(jobs[i]));
            if (jobs[i].Grid is { } grid) Track(sets, "grid:" + grid, i, IsLarge(jobs[i]));
        }

        foreach (var span in sets.Values)
        {
            if (!span.HasLarge || !span.HasSmall) continue;
            for (var i = span.First; i <= span.Last; i++) locked[i] = true;
        }
    }

    private static void Track(Dictionary<string, Span> sets, string key, int index, bool isLarge)
    {
        if (!sets.TryGetValue(key, out var span)) span = new Span { First = index, Last = index };
        span.Last = index;
        if (isLarge) span.HasLarge = true;
        else span.HasSmall = true;
        sets[key] = span;
    }

    private static bool IsLarge(Job job) => job.Recipe.Model == Edition.Large;

    private sealed class Span
    {
        public int First;
        public int Last;
        public bool HasLarge;
        public bool HasSmall;
    }
}
