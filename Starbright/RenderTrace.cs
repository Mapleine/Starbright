using System;
using System.Diagnostics;

namespace Starbright;

internal sealed record RenderMetrics(
    bool Cold,
    double SetupSeconds,
    double? FirstStepSeconds,
    double? DraftSeconds,
    double? PaintSeconds,
    double? FinishSeconds,
    int? UsedMiB,
    string Cached);

internal sealed class RenderTrace(bool cold, double setupSeconds)
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly object _gate = new();
    private double? _firstStep, _draftStart, _paintStart, _finishStart;

    public void Observe(Update u)
    {
        lock (_gate)
        {
            double t = _watch.Elapsed.TotalSeconds;
            if (u.Step > 0 && _firstStep is null) _firstStep = t;
            if (u.Stage == "Guiding draft") _draftStart ??= t;
            else if (u.Stage == "Painting" && u.Step > 0) _paintStart ??= t;
            else if (u.Stage == "Finishing image") _finishStart ??= t;
        }
    }

    public RenderMetrics Finish(string[] cached, int? usedMiB)
    {
        double? firstStep, draft, paint, finish;
        lock (_gate)
        {
            double end = _watch.Elapsed.TotalSeconds;
            _watch.Stop();
            firstStep = _firstStep;
            draft = _draftStart is { } d && _paintStart is { } p ? p - d : null;
            paint = _paintStart is { } ps ? (_finishStart ?? end) - ps : null;
            finish = _finishStart is { } f ? end - f : null;
            return new RenderMetrics(cold, setupSeconds, firstStep, draft, paint, finish,
                usedMiB, string.Join(',',cached));
        }
    }
}
