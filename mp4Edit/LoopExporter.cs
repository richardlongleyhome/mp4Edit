using System.Diagnostics;
using System.Globalization;

namespace mp4Edit;

public sealed class FfmpegException(string message) : Exception(message);

/// <summary>Builds the ffmpeg command for a loop and runs it.</summary>
public static class LoopExporter
{
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The filter graph: frame rate, crop, scale, then the loop smoothing. Output label is [v].</summary>
    public static string BuildFilter(ExportOptions o)
    {
        var chain = new List<string> { $"fps={o.FrameRate}" };

        // Centre crops, kept to even sizes because H.264 in yuv420p needs them.
        switch (o.Shape)
        {
            case FrameShape.Portrait:
                chain.Add("crop=w='trunc(min(iw,ih*9/16)/2)*2':h='trunc(ih/2)*2'");
                break;
            case FrameShape.Landscape:
                chain.Add("crop=w='trunc(iw/2)*2':h='trunc(min(ih,iw*9/16)/2)*2'");
                break;
        }

        if (o.ShortSide > 0)
        {
            // Limit the shorter side (1080 means 1920x1080 landscape or 1080x1920 portrait). Never upscale.
            int s = o.ShortSide;
            chain.Add($"scale=w='if(gte(iw,ih),-2,min({s},trunc(iw/2)*2))':h='if(gte(iw,ih),min({s},trunc(ih/2)*2),-2)':flags=lanczos");
        }
        else
        {
            chain.Add("scale=w='trunc(iw/2)*2':h='trunc(ih/2)*2'");
        }

        chain.Add("setsar=1");
        chain.Add("format=yuv420p");

        string video = "[0:v]" + string.Join(",", chain);
        double d = o.ClipSeconds;
        double t = o.TransitionSeconds;

        // Previews repeat the finished loop inside the filter. Joining copies afterwards would leave small gaps,
        // because the sound track runs slightly longer than the picture.
        bool repeat = o.Repeats > 1;
        string vEnd = repeat ? "[v0]" : "[v]";
        string aEnd = repeat ? "[a0]" : "[a]";

        string videoGraph = o.Smoothing switch
        {
            LoopSmoothing.FadeToBlack =>
                $"{video},fade=t=in:st=0:d={F(t / 2)},fade=t=out:st={F(d - t / 2)}:d={F(t / 2)}{vEnd}",

            // Play the clip from t onwards; over its last t seconds blend into the clip's first t seconds.
            // The result ends on the frame it starts with, so the loop has no seam.
            LoopSmoothing.Crossfade =>
                $"{video},split[a][b];" +
                $"[a]trim=start={F(t)},setpts=PTS-STARTPTS[main];" +
                $"[b]trim=end={F(t)},setpts=PTS-STARTPTS[head];" +
                $"[main][head]xfade=transition=fade:duration={F(t)}:offset={F(d - 2 * t)}{vEnd}",

            _ => video + vEnd,
        };
        if (repeat)
            videoGraph += $";[v0]loop=loop={o.Repeats - 1}:size=32767:start=0[v]";

        if (!o.IncludeAudio)
            return videoGraph;

        return videoGraph + ";" + BuildAudioFilter(o);
    }

    /// <summary>
    /// The sound's filter graph, with the same cut and smoothing as the picture, so the two stay in step and the
    /// loop length matches. Output label is [a]. Also used on its own for MP3 exports.
    /// </summary>
    public static string BuildAudioFilter(ExportOptions o)
    {
        double d = o.ClipSeconds;
        double t = o.TransitionSeconds;
        bool repeat = o.Repeats > 1;
        string aEnd = repeat ? "[a0]" : "[a]";

        // A fixed sample rate when repeating, so the size of the repeated stretch is known.
        string audio = repeat ? "[0:a]aresample=48000:async=1" : "[0:a]aresample=async=1";
        string audioGraph = o.Smoothing switch
        {
            LoopSmoothing.FadeToBlack =>
                $"{audio},afade=t=in:st=0:d={F(t / 2)},afade=t=out:st={F(d - t / 2)}:d={F(t / 2)}{aEnd}",

            LoopSmoothing.Crossfade =>
                $"{audio},asplit[aa][ab];" +
                $"[aa]atrim=start={F(t)},asetpts=PTS-STARTPTS[amain];" +
                $"[ab]atrim=end={F(t)},asetpts=PTS-STARTPTS[ahead];" +
                $"[amain][ahead]acrossfade=d={F(t)}{aEnd}",

            _ => audio + aEnd,
        };
        if (repeat)
        {
            // Room for the whole loop plus a second; aloop repeats what it actually received.
            long samples = (long)Math.Ceiling((o.OutputSeconds + 1) * 48000);
            audioGraph += $";[a0]aloop=loop={o.Repeats - 1}:size={samples}:start=0[a]";
        }
        return audioGraph;
    }

    public static List<string> BuildArguments(ExportOptions o)
    {
        if (o.AudioOnly)
        {
            // Sound only, as MP3. VBR quality 2 is around 190 kbit/s: transparent for nearly everything.
            return
            [
                "-hide_banner", "-loglevel", "error", "-y",
                "-ss", F(o.Start), "-t", F(o.ClipSeconds), "-i", o.SourcePath,
                "-filter_complex", BuildAudioFilter(o),
                "-map", "[a]", "-vn",
                "-c:a", "libmp3lame", "-q:a", "2",
                "-progress", "pipe:1", "-nostats",
                o.OutputPath,
            ];
        }

        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-ss", F(o.Start), "-t", F(o.ClipSeconds), "-i", o.SourcePath,
            "-filter_complex", BuildFilter(o),
            "-map", "[v]",
        };

        if (o.IncludeAudio)
            args.AddRange(["-map", "[a]", "-c:a", "aac", "-b:a", "160k"]);
        else
            args.Add("-an");

        args.AddRange(
        [
            "-c:v", "libx264", "-preset", o.Preset, "-crf", o.Crf.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p",
            "-movflags", "+faststart",
            "-progress", "pipe:1", "-nostats",
            o.OutputPath,
        ]);
        return args;
    }

    /// <summary>Runs the export, reporting progress from 0 to 1. Deletes the partial file if cancelled or failed.</summary>
    public static async Task ExportAsync(string ffmpegPath, ExportOptions o, IProgress<double> progress, CancellationToken ct)
    {
        double total = Math.Max(0.1, o.TotalSeconds);
        try
        {
            await RunAsync(ffmpegPath, BuildArguments(o), line =>
            {
                // -progress writes key=value lines; out_time_us is the position in the output.
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out long us))
                {
                    progress.Report(Math.Clamp(us / 1_000_000.0 / total, 0, 1));
                }
            }, ct);
            progress.Report(1);
        }
        catch
        {
            TryDelete(o.OutputPath);
            throw;
        }
    }

    /// <summary>Saves the first frame of a video as a JPEG, for use as the stand-in still image.</summary>
    public static Task SavePosterAsync(string ffmpegPath, string videoPath, string imagePath, CancellationToken ct) =>
        RunAsync(ffmpegPath,
            ["-hide_banner", "-loglevel", "error", "-y", "-i", videoPath, "-frames:v", "1", "-q:v", "3", imagePath],
            _ => { }, ct);

    private static async Task RunAsync(string ffmpegPath, IEnumerable<string> args, Action<string> onOutput, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpegPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        var errors = new Queue<string>();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (errors)
            {
                errors.Enqueue(e.Data);
                while (errors.Count > 20) errors.Dequeue();
            }
        };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null) onOutput(e.Data);
        };

        process.Start();
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        if (process.ExitCode != 0)
        {
            string detail;
            lock (errors) detail = string.Join(Environment.NewLine, errors);
            throw new FfmpegException(string.IsNullOrWhiteSpace(detail)
                ? $"ffmpeg stopped with exit code {process.ExitCode}."
                : detail);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
