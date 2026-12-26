namespace MASS4.Timeline.Tests;

/// <summary>Checks the parts of evaluation that a host calls on every frame.</summary>
public sealed class PlaybackTests
{
    static TimelineTime T(long n, long d = 1) => new(n, d);

    /// <summary>A binding receives the total clip weight, so one fading clip can mix with the scene value.</summary>
    [Fact]
    public void BindingReceivesTheTotalWeight()
    {
        var binding = new MixingBinding { Scene = 100 };
        var program = new TimelineProgram();
        program.AddChannel(Channel("value", binding, 10));
        var clip = Clip("value") with { FadeIn = T(4) };
        var document = Document(clip);

        program.Evaluate(document, T(1));
        Assert.Equal(0.25, binding.Weight, 8);
        Assert.Equal(77.5, binding.Value, 8);

        program.Evaluate(document, T(5));
        Assert.Equal(1, binding.Weight, 8);
        Assert.Equal(10, binding.Value, 8);

        program.Evaluate(Document(clip with { Weight = 3 }, clip with { Id = Guid.NewGuid() }), T(5));
        Assert.Equal(1, binding.Weight, 8);
    }

    /// <summary>Playback of a warm program does not allocate.</summary>
    [Fact]
    public void PlaybackDoesNotAllocate()
    {
        var program = new TimelineProgram();
        program.AddChannel(Channel("value", new MixingBinding(), 10));
        var transforms = new TimelineChannel<TimelineTransform>("place", new Discard(), TimelineBlend.Transform);
        transforms.SetSource("curve", new TimelineCurve<TimelineTransform>(
            [new(T(0), new(Vector3.One, Quaternion.Identity, Vector3.One), default, default)],
            TimelineSemantics.Discrete<TimelineTransform>()));
        program.AddChannel(transforms);
        var nested = Document(Clip("value") with { PayloadKey = "curve" });
        var document = Document(Clip("value"), Clip("place"), Clip("place") with { FadeIn = T(3) },
            Clip("other") with { PayloadKey = "nested" }) with
        {
            Markers = [.. Enumerable.Range(0, 10).Select(static i => new TimelineMarker { Time = T(i) })]
        };
        var resolver = new Resolver(nested);
        List<TimelineSample> samples = [];
        List<TimelineMarker> markers = [];
        Play();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Play();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.NotEmpty(samples);

        void Play()
        {
            var last = TimelineTime.Zero;
            for (var frame = 1; frame < 200; frame++)
            {
                var time = TimelineTime.FromSeconds(frame / 60d);
                program.Evaluate(document, time);
                TimelineSequence.Sample(document, time, resolver, samples);
                TimelineEvaluator.TraverseMarkers(document, last, time, markers);
                last = time;
            }
        }
    }

    /// <summary>Unsorted markers are returned in traversal order, and markers at one time keep document order.</summary>
    [Fact]
    public void MarkersAreOrderedByTraversal()
    {
        TimelineMarker[] markers =
            [new() { Time = T(3) }, new() { Time = T(1) }, new() { Time = T(3) }, new() { Time = T(2) }];
        var document = new TimelineDocument { Markers = [.. markers] };
        List<TimelineMarker> results = [new()];
        TimelineEvaluator.TraverseMarkers(document, T(0), T(4), results);
        Assert.Equal([markers[1], markers[3], markers[0], markers[2]], results);
        TimelineEvaluator.TraverseMarkers(document, T(4), T(0), results);
        Assert.Equal([markers[0], markers[2], markers[3], markers[1]], results);
        TimelineEvaluator.TraverseMarkers(document, T(2), T(2), results);
        Assert.Empty(results);
    }

    /// <summary>Many clips blend as transforms, and unusual weights keep their checks.</summary>
    [Fact]
    public void ManyTransformsBlend()
    {
        var value = new TimelineTransform(Vector3.One, Quaternion.Identity, new Vector3(2));
        var blend = TimelineBlend.Transform([.. Enumerable.Repeat((value, 0.5), 40)]);
        Assert.Equal(1f, blend.Position.X, 5);
        Assert.Equal(2f, blend.Scale.X, 5);
        Assert.Equal(1f, blend.Rotation.W, 5);
    }

    /// <summary>Exact arithmetic holds at the limits of 64-bit components.</summary>
    [Fact]
    public void ExactTimeHoldsAtItsLimits()
    {
        var small = T(1, long.MaxValue);
        Assert.Equal(T(2, long.MaxValue), small + small);
        Assert.Equal(TimelineTime.Zero, small - small);
        Assert.Equal(T(1), small.Scale(long.MaxValue, 1));
        Assert.Equal(T(1), T(long.MinValue, long.MinValue));
        Assert.Equal(T(1), T(long.MinValue).Scale(1, long.MinValue));
        Assert.Equal(T(1, 2), T(-long.MaxValue, 2).Scale(-1, long.MaxValue));
        Assert.Throws<OverflowException>(static () => T(1, long.MinValue));
        Assert.Throws<OverflowException>(static () => T(long.MaxValue) + T(1));
        Assert.Throws<OverflowException>(static () => T(1, long.MaxValue) + T(1, long.MaxValue - 1));
        Assert.Throws<DivideByZeroException>(static () => T(0, 0));
    }

    static TimelineDocument Document(params TimelineClip[] clips) =>
        new() { Tracks = [new TimelineTrack { Clips = [.. clips] }] };

    static TimelineClip Clip(string binding) =>
        new() { BindingKey = binding, PayloadKey = "curve", Duration = T(10) };

    static TimelineChannel<double> Channel(string key, ITimelineBinding<double> binding, double value)
    {
        var channel = new TimelineChannel<double>(key, binding, TimelineBlend.Scalar);
        channel.SetSource("curve", new TimelineCurve<double>([new(T(0), value, 0, 0), new(T(20), value, 0, 0)],
            TimelineSemantics.Scalar));
        return channel;
    }

    sealed class MixingBinding : ITimelineBinding<double>
    {
        /// <summary>Gets the value of the scene without the timeline.</summary>
        public double Scene { get; init; }
        /// <summary>Gets the mixed value.</summary>
        public double Value { get; private set; }
        /// <summary>Gets the last weight.</summary>
        public double Weight { get; private set; }
        /// <summary>Replaces the scene value.</summary>
        public void Apply(double value) => Apply(value, 1);
        /// <summary>Mixes with the scene value.</summary>
        public void Apply(double value, double weight)
        {
            Weight = weight;
            Value = double.Lerp(Scene, value, weight);
        }
    }

    sealed class Discard : ITimelineBinding<TimelineTransform>
    {
        /// <summary>Ignores the value.</summary>
        public void Apply(TimelineTransform value) { }
    }

    sealed class Resolver(TimelineDocument nested) : ITimelineSequenceResolver
    {
        /// <summary>Returns the nested document for its key.</summary>
        public TimelineDocument? Resolve(string payloadKey) => payloadKey == "nested" ? nested : null;
    }
}
