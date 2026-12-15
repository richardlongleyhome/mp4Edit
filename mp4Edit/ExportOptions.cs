namespace mp4Edit;

/// <summary>How the end of the clip joins back to the start.</summary>
public enum LoopSmoothing
{
    /// <summary>The last part of the clip blends into the first part: no visible seam.</summary>
    Crossfade,
    /// <summary>Fade out to black at the end and back in at the start.</summary>
    FadeToBlack,
    /// <summary>Hard cut.</summary>
    None,
}

/// <summary>Optional centre crop to a fixed shape.</summary>
public enum FrameShape
{
    Keep,
    Portrait,   // 9:16
    Landscape,  // 16:9
}

/// <summary>Everything needed to turn a source clip into a web-ready loop.</summary>
public sealed record ExportOptions(
    string SourcePath,
    string OutputPath,
    double Start,
    double End,
    LoopSmoothing Smoothing,
    double TransitionSeconds,
    FrameShape Shape,
    int ShortSide,      // 0 = keep the source size
    int FrameRate,
    int Crf,
    bool IncludeAudio = false, // only set when the source actually has a sound track
    string Preset = "slow",    // x264 speed: slow for the real export, faster for previews
    int Repeats = 1,           // previews play the loop several times in one file, so the joins can be watched
    bool AudioOnly = false)    // write only the sound track, as MP3; the picture settings are ignored
{
    public const double MinimumClipSeconds = 1.0;

    public double ClipSeconds => End - Start;

    /// <summary>A crossfade folds the transition into the loop, so the result is shorter than the selection.</summary>
    public double OutputSeconds =>
        Smoothing == LoopSmoothing.Crossfade ? ClipSeconds - TransitionSeconds : ClipSeconds;

    /// <summary>Length of the whole file written, including any repeats.</summary>
    public double TotalSeconds => OutputSeconds * Math.Max(1, Repeats);

    /// <summary>The shortest selection the chosen smoothing can work with.</summary>
    public static double MinimumSelection(LoopSmoothing smoothing, double transitionSeconds) => smoothing switch
    {
        LoopSmoothing.Crossfade => Math.Max(MinimumClipSeconds, 2 * transitionSeconds + 0.5),
        LoopSmoothing.FadeToBlack => Math.Max(MinimumClipSeconds, transitionSeconds + 0.5),
        _ => MinimumClipSeconds,
    };

    /// <summary>Returns a message describing the problem, or null if the options can be exported.</summary>
    public string? Validate()
    {
        if (!File.Exists(SourcePath))
            return "The source video can't be found.";
        if (string.IsNullOrWhiteSpace(OutputPath))
            return "Choose where to save the loop.";
        if (string.Equals(Path.GetFullPath(SourcePath), Path.GetFullPath(OutputPath), StringComparison.OrdinalIgnoreCase))
            return "The loop can't be saved over the source video.";
        if (Start < 0 || End <= Start)
            return "The end point must be after the start point.";

        double min = MinimumSelection(Smoothing, TransitionSeconds);
        if (ClipSeconds < min)
            return $"The selection must be at least {min:0.0} s long for this loop smoothing.";
        if (AudioOnly)
            return null;
        if (FrameRate is < 1 or > 120)
            return "The frame rate is out of range.";
        if (Crf is < 0 or > 51)
            return "The compression setting is out of range.";
        return null;
    }
}
