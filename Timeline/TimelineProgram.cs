using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace MASS4.Timeline;

/// <summary>Connects typed payload curves to a host-owned destination without reflection.</summary>
public sealed class TimelineChannel<T> : ITimelineProgramChannel
{
    readonly Dictionary<string, ITimelineCurve<T>> _sources = [];
    readonly ITimelineBinding<T> _binding;
    readonly Func<ReadOnlySpan<(T Value, double Weight)>, T> _blend;
    readonly List<(T Value, double Weight)> _values = [];
    T _result = default!;
    double _weight;

    /// <summary>Creates a channel with an explicit binding and a value-specific blending policy.</summary>
    public TimelineChannel(string bindingKey, ITimelineBinding<T> binding,
        Func<ReadOnlySpan<(T Value, double Weight)>, T> blend)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bindingKey);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(blend);
        BindingKey = bindingKey;
        _binding = binding;
        _blend = blend;
    }

    /// <summary>Gets the destination identifier used by timeline clips.</summary>
    public string BindingKey { get; }

    /// <summary>Registers or replaces a payload curve evaluated in clip source time.</summary>
    public void SetSource(string payloadKey, ITimelineCurve<T> curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadKey);
        ArgumentNullException.ThrowIfNull(curve);
        _sources[payloadKey] = curve;
    }

    /// <summary>Removes a source that the host no longer provides.</summary>
    public bool RemoveSource(string payloadKey) => _sources.Remove(payloadKey);

    void ITimelineProgramChannel.Prepare(ReadOnlySpan<TimelineSample> samples)
    {
        _values.Clear();
        _weight = 0;
        var total = 0d;
        foreach (ref readonly var sample in samples)
        {
            if (!string.Equals(sample.Clip.BindingKey, BindingKey, StringComparison.Ordinal) || sample.Weight <= 0)
            {
                continue;
            }
            if (sample.Clip.PayloadKey is not { } key || !_sources.TryGetValue(key, out var curve))
            {
                throw new KeyNotFoundException($"No payload curve for binding '{BindingKey}'.");
            }
            _values.Add((curve.Evaluate(sample.SourceTime), sample.Weight));
            total += sample.Weight;
        }
        if (_values.Count > 0)
        {
            _result = _blend(CollectionsMarshal.AsSpan(_values));
            _weight = Math.Min(total, 1);
        }
    }

    void ITimelineProgramChannel.Apply()
    {
        if (_weight > 0)
        {
            _binding.Apply(_result, _weight);
        }
    }
}

/// <summary>Samples registered channels and applies their values on the calling thread. A program reuses its buffers,
/// so a binding must not evaluate the program that calls it.</summary>
public sealed class TimelineProgram
{
    readonly List<ITimelineProgramChannel> _channels = [];
    readonly HashSet<string> _bindings = [];
    readonly List<TimelineSample> _samples = [];

    /// <summary>Registers a single typed channel for a destination identifier.</summary>
    public void AddChannel<T>(TimelineChannel<T> channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        if (!_bindings.Add(channel.BindingKey))
        {
            throw new ArgumentException("A destination already has a registered channel.", nameof(channel));
        }
        _channels.Add(channel);
    }

    /// <summary>Evaluates an immutable document without dispatching markers or changing playback state.</summary>
    public void Evaluate(TimelineDocument document, TimelineTime time)
    {
        TimelineEvaluator.Sample(document, time, _samples);
        Apply(CollectionsMarshal.AsSpan(_samples));
    }

    /// <summary>Applies samples from a flat document or a nested sequence resolver.</summary>
    public void Apply(ImmutableArray<TimelineSample> samples)
    {
        if (samples.IsDefault)
        {
            throw new ArgumentException("Samples must be initialized.", nameof(samples));
        }
        Apply(samples.AsSpan());
    }

    /// <summary>Applies samples from a reusable buffer.</summary>
    public void Apply(ReadOnlySpan<TimelineSample> samples)
    {
        // Resolve every curve before calling host code, so an invalid payload cannot partially apply a preview.
        foreach (var channel in _channels)
        {
            channel.Prepare(samples);
        }
        foreach (var channel in _channels)
        {
            channel.Apply();
        }
    }
}

interface ITimelineProgramChannel
{
    void Prepare(ReadOnlySpan<TimelineSample> samples);
    void Apply();
}
