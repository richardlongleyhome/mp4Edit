using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;

namespace mp4Edit;

public partial class MainWindow : Window
{
    private const double TargetMegabytes = 5;
    private const double DefaultClipSeconds = 10;

    private readonly AppSettings _settings = AppSettings.Load();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };

    private string? _ffmpegPath;
    private bool _ffmpegChecked;
    private string? _sourcePath;
    private bool _mediaReady;
    private bool _isPlaying;
    private CancellationTokenSource? _exportCts;
    private string? _lastOutput;

    public MainWindow()
    {
        InitializeComponent();
        _timer.Tick += Timer_Tick;
        Loaded += async (_, _) =>
        {
            UpdateOptionsSummary();
            var ffmpegReady = PrepareFfmpegAsync();

            // Allow "mp4Edit.exe clip.mp4" and dropping a file on the exe.
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1]))
                OpenVideo(args[1]);

            await ffmpegReady;
        };
    }

    // ---------- Opening a video ----------

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Open a video",
            Filter = "Video files|*.mp4;*.m4v;*.mov|All files|*.*",
            InitialDirectory = ExistingFolder(_settings.LastOpenFolder),
        };
        if (dlg.ShowDialog(this) == true)
            OpenVideo(dlg.FileName);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedFile(e) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (DroppedFile(e) is { } path)
            OpenVideo(path);
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && File.Exists(files[0]) ? files[0] : null;

    private void OpenVideo(string path)
    {
        if (_exportCts is not null) return; // don't swap the source mid-export

        StopPlayback();
        _mediaReady = false;
        _sourcePath = path;
        _settings.LastOpenFolder = Path.GetDirectoryName(path);
        _settings.Save();

        FileNameText.Text = path;
        DropHint.Text = "Loading…";
        DropHint.Visibility = Visibility.Visible;
        ResultPanel.Visibility = Visibility.Collapsed;
        StatusText.Text = "";

        Player.Source = new Uri(path);
        Player.Pause(); // opens the file and shows the first frame
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (!Player.NaturalDuration.HasTimeSpan)
        {
            DropHint.Text = "This file has no length that can be read.";
            return;
        }

        double duration = Player.NaturalDuration.TimeSpan.TotalSeconds;
        Timeline.Duration = duration;
        Timeline.SetRange(0, Math.Min(DefaultClipSeconds, duration));
        Timeline.Position = 0;
        Player.Position = TimeSpan.Zero;

        _mediaReady = true;
        DropHint.Visibility = Visibility.Collapsed;
        SetPlaybackButtonsEnabled(true);
        FileNameText.Text = $"{_sourcePath}   ·   {Player.NaturalVideoWidth}×{Player.NaturalVideoHeight}, {RangeTimeline.FormatTime(duration)}";
        _timer.Start();
        UpdateTimeText();
        UpdateOptionsSummary();
        Keyboard.Focus(this);
    }

    private void Player_MediaFailed(object? sender, ExceptionRoutedEventArgs e)
    {
        _mediaReady = false;
        _timer.Stop();
        SetPlaybackButtonsEnabled(false);
        DropHint.Visibility = Visibility.Visible;
        DropHint.Text = "Windows couldn't play this file.\nIf it was filmed on a phone it may use HEVC (H.265):\ninstall \"HEVC Video Extensions\" from the Microsoft Store, or convert it first.";
        UpdateOptionsSummary();
    }

    // ---------- Playback ----------

    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

    private void TogglePlay()
    {
        if (!_mediaReady) return;
        if (_isPlaying)
        {
            StopPlayback();
            return;
        }

        // Starting outside the selection with looping on: begin at the start marker.
        double pos = Player.Position.TotalSeconds;
        if (LoopPreviewCheck.IsChecked == true && (pos < Timeline.Start || pos >= Timeline.End - 0.05))
            Seek(Timeline.Start);

        Player.Play();
        _isPlaying = true;
        PlayButton.Content = "❚❚ Pause";
    }

    private void StopPlayback()
    {
        if (_mediaReady) Player.Pause();
        _isPlaying = false;
        PlayButton.Content = "▶ Play";
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        if (_isPlaying && LoopPreviewCheck.IsChecked == true)
        {
            Seek(Timeline.Start);
            Player.Play();
        }
        else
        {
            StopPlayback();
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (!_mediaReady) return;

        if (_isPlaying && LoopPreviewCheck.IsChecked == true && Player.Position.TotalSeconds >= Timeline.End)
            Seek(Timeline.Start);

        Timeline.Position = Player.Position.TotalSeconds;
        UpdateTimeText();
    }

    private void Seek(double seconds)
    {
        if (!_mediaReady) return;
        seconds = Math.Clamp(seconds, 0, Timeline.Duration);
        Player.Position = TimeSpan.FromSeconds(seconds);
        Timeline.Position = seconds;
        UpdateTimeText();
    }

    private void Step(double seconds)
    {
        if (_isPlaying) StopPlayback();
        Seek(Player.Position.TotalSeconds + seconds);
    }

    /// <summary>One setting for sound: the preview is heard exactly when the export will have sound.</summary>
    private void Audio_Changed(object sender, RoutedEventArgs e)
    {
        Player.IsMuted = AudioCheck.IsChecked != true;
        UpdateOptionsSummary();
    }

    private void UpdateTimeText() =>
        TimeText.Text = $"{RangeTimeline.FormatTime(Player.Position.TotalSeconds)} / {RangeTimeline.FormatTime(Timeline.Duration)}";

    // ---------- Selection ----------

    private void Timeline_SeekRequested(object? sender, double seconds) => Seek(seconds);

    private void Timeline_RangeChanged(object? sender, EventArgs e) => UpdateOptionsSummary();

    private void SetStart_Click(object sender, RoutedEventArgs e) => SetStartAtPlayhead();
    private void SetEnd_Click(object sender, RoutedEventArgs e) => SetEndAtPlayhead();
    private void GoStart_Click(object sender, RoutedEventArgs e) => Seek(Timeline.Start);
    private void GoEnd_Click(object sender, RoutedEventArgs e) => Seek(Timeline.End);

    private void Back1s_Click(object sender, RoutedEventArgs e) => Step(-1);
    private void Forward1s_Click(object sender, RoutedEventArgs e) => Step(1);
    private void BackFrame_Click(object sender, RoutedEventArgs e) => Step(-1.0 / SelectedFrameRate);
    private void ForwardFrame_Click(object sender, RoutedEventArgs e) => Step(1.0 / SelectedFrameRate);

    private void SetPlaybackButtonsEnabled(bool enabled)
    {
        foreach (var button in new[] { PlayButton, Back1sButton, BackFrameButton, ForwardFrameButton, Forward1sButton,
                                       GoStartButton, SetStartButton, SetEndButton, GoEndButton })
            button.IsEnabled = enabled;
    }

    private void SetStartAtPlayhead()
    {
        if (!_mediaReady) return;
        double pos = Player.Position.TotalSeconds;
        double end = Timeline.End;
        // Keep the clip length when the new start would pass the end.
        bool endMoves = pos > end - Timeline.MinimumGap;
        if (endMoves)
            end = Math.Min(Timeline.Duration, pos + (Timeline.End - Timeline.Start));
        Timeline.SetRange(pos, end);
        Timeline.Flash(start: true, end: endMoves);
        UpdateOptionsSummary();
    }

    private void SetEndAtPlayhead()
    {
        if (!_mediaReady) return;
        double pos = Player.Position.TotalSeconds;
        double start = Timeline.Start;
        bool startMoves = pos < start + Timeline.MinimumGap;
        if (startMoves)
            start = Math.Max(0, pos - (Timeline.End - Timeline.Start));
        Timeline.SetRange(start, pos);
        Timeline.Flash(start: startMoves, end: true);
        UpdateOptionsSummary();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Leave keys alone while a list or slider is being used.
        if (Keyboard.FocusedElement is ComboBox or ComboBoxItem or Slider) return;

        double frame = 1.0 / SelectedFrameRate;
        switch (e.Key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.I: SetStartAtPlayhead(); break;
            case Key.O: SetEndAtPlayhead(); break;
            case Key.Left: Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : -frame); break;
            case Key.Right: Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 1 : frame); break;
            case Key.Home: Seek(Timeline.Start); break;
            case Key.End: Seek(Timeline.End); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---------- Export options ----------

    private LoopSmoothing SelectedSmoothing =>
        FadeRadio.IsChecked == true ? LoopSmoothing.FadeToBlack
        : NoSmoothRadio.IsChecked == true ? LoopSmoothing.None
        : LoopSmoothing.Crossfade;

    private FrameShape SelectedShape => (FrameShape)Math.Max(0, ShapeCombo.SelectedIndex);

    private int SelectedShortSide => TagAsInt(SizeCombo, 1080);
    private int SelectedFrameRate => TagAsInt(FpsCombo, 30);

    private static int TagAsInt(ComboBox combo, int fallback) =>
        combo.SelectedItem is ComboBoxItem { Tag: string s } && int.TryParse(s, out int v) ? v : fallback;

    private void Option_Changed(object sender, RoutedEventArgs e) => UpdateOptionsSummary();

    private void UpdateOptionsSummary()
    {
        if (!IsLoaded) return;

        TransitionText.Text = $"{TransitionSlider.Value:0.0} s";
        TransitionSlider.IsEnabled = SelectedSmoothing != LoopSmoothing.None;
        CrfText.Text = $"CRF {CrfSlider.Value:0}";

        double clip = Timeline.End - Timeline.Start;
        SelectionText.Text = _mediaReady
            ? $"Start {RangeTimeline.FormatTime(Timeline.Start)}  ·  End {RangeTimeline.FormatTime(Timeline.End)}  ·  {clip:0.0} s"
            : "";

        string? problem = null;
        if (!_mediaReady)
        {
            OutputLengthText.Text = "Open a video to start.";
        }
        else
        {
            double transition = SelectedSmoothing == LoopSmoothing.None ? 0 : TransitionSlider.Value;
            double output = SelectedSmoothing == LoopSmoothing.Crossfade ? clip - transition : clip;
            OutputLengthText.Text = $"Finished loop: {Math.Max(0, output):0.0} s";

            double min = ExportOptions.MinimumSelection(SelectedSmoothing, transition);
            if (AudioCheck.IsChecked == true && !Player.HasAudio)
                OutputLengthText.Text += "\nThis video has no sound, so the export will be silent.";

            if (clip < min)
                problem = $"Make the selection at least {min:0.0} s long, or shorten the transition.";
            else if (!_ffmpegChecked)
                problem = "Getting ready to export…";
            else if (_ffmpegPath is null)
                problem = "This copy of mp4Edit can't export: its built-in ffmpeg couldn't be set up.";
        }

        ValidationText.Text = problem ?? "";
        ValidationText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = PreviewButton.IsEnabled = _mediaReady && problem is null && _exportCts is null;
        ExportMp3Button.IsEnabled = ExportButton.IsEnabled && Player.HasAudio;
        ExportMp3Button.ToolTip = _mediaReady && !Player.HasAudio
            ? "This video has no sound to export."
            : "Save just the sound of the selection as an MP3, with the same loop smoothing. Shape, size, frame rate and compression don't apply.";    }

    // ---------- Export ----------

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_sourcePath is null || _ffmpegPath is null || !_mediaReady) return;

        string suffix = SelectedShape switch
        {
            FrameShape.Portrait => "-portrait",
            FrameShape.Landscape => "-landscape",
            _ => "",
        };
        // A date stamp in the name acts as the version marker, so browsers fetch a replaced video straight away.
        string defaultName = $"{Path.GetFileNameWithoutExtension(_sourcePath)}-loop{suffix}-{DateTime.Now:yyyyMMdd-HHmm}.mp4";

        var dlg = new SaveFileDialog
        {
            Title = "Save the loop",
            Filter = "MP4 video|*.mp4",
            FileName = defaultName,
            InitialDirectory = ExistingFolder(_settings.LastSaveFolder) ?? Path.GetDirectoryName(_sourcePath),
        };
        if (dlg.ShowDialog(this) != true) return;

        var options = CurrentOptions(dlg.FileName);
        if (options.Validate() is { } problem)
        {
            MessageBox.Show(this, problem, "Can't export", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.LastSaveFolder = Path.GetDirectoryName(dlg.FileName);
        _settings.Save();
        ClosePreview();
        string ffmpeg = _ffmpegPath;

        await RunJobAsync("Exporting", async (progress, ct) =>
        {
            await LoopExporter.ExportAsync(ffmpeg, options, progress, ct);

            string? posterNote = null;
            if (PosterCheck.IsChecked == true)
            {
                string poster = Path.ChangeExtension(options.OutputPath, ".jpg");
                await LoopExporter.SavePosterAsync(ffmpeg, options.OutputPath, poster, ct);
                posterNote = $"Still image: {Path.GetFileName(poster)}";
            }

            _lastOutput = options.OutputPath;
            double mb = new FileInfo(options.OutputPath).Length / (1024.0 * 1024.0);
            string verdict = mb <= TargetMegabytes
                ? $"✓ under the {TargetMegabytes:0} MB target."
                : $"⚠ over the {TargetMegabytes:0} MB target. Try more compression, a smaller size, 24 fps or a shorter clip.";
            string sound = options.IncludeAudio ? "with sound" : "silent";
            StatusText.Text = $"Saved {Path.GetFileName(options.OutputPath)}: {mb:0.0} MB, {options.OutputSeconds:0.0} s, {sound}. {verdict}"
                              + (posterNote is null ? "" : $"\n{posterNote}");
            ResultPanel.Visibility = Visibility.Visible;
        });
    }

    /// <summary>Saves only the sound of the selection, as MP3, with the chosen loop smoothing.</summary>
    private async void ExportMp3_Click(object sender, RoutedEventArgs e)
    {
        if (_sourcePath is null || _ffmpegPath is null || !_mediaReady || !Player.HasAudio) return;

        var dlg = new SaveFileDialog
        {
            Title = "Save the sound",
            Filter = "MP3 audio|*.mp3",
            FileName = $"{Path.GetFileNameWithoutExtension(_sourcePath)}-sound-{DateTime.Now:yyyyMMdd-HHmm}.mp3",
            InitialDirectory = ExistingFolder(_settings.LastSaveFolder) ?? Path.GetDirectoryName(_sourcePath),
        };
        if (dlg.ShowDialog(this) != true) return;

        var options = CurrentOptions(dlg.FileName) with { IncludeAudio = true, AudioOnly = true };
        if (options.Validate() is { } problem)
        {
            MessageBox.Show(this, problem, "Can't export", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.LastSaveFolder = Path.GetDirectoryName(dlg.FileName);
        _settings.Save();
        ClosePreview();
        string ffmpeg = _ffmpegPath;

        await RunJobAsync("Exporting sound", async (progress, ct) =>
        {
            await LoopExporter.ExportAsync(ffmpeg, options, progress, ct);

            _lastOutput = options.OutputPath;
            double mb = new FileInfo(options.OutputPath).Length / (1024.0 * 1024.0);
            StatusText.Text = $"Saved {Path.GetFileName(options.OutputPath)}: {mb:0.0} MB, {options.OutputSeconds:0.0} s of sound.";
            ResultPanel.Visibility = Visibility.Visible;
        });
    }

    /// <summary>The loop as currently set up on screen, saved to the given path.</summary>
    private ExportOptions CurrentOptions(string outputPath) => new(
        _sourcePath!, outputPath,
        Timeline.Start, Timeline.End,
        SelectedSmoothing,
        SelectedSmoothing == LoopSmoothing.None ? 0 : TransitionSlider.Value,
        SelectedShape, SelectedShortSide, SelectedFrameRate, (int)CrfSlider.Value,
        IncludeAudio: AudioCheck.IsChecked == true && Player.HasAudio);

    // ---------- Preview of the loop ----------

    private const int PreviewShortSide = 480;
    private const int PreviewRepeats = 4;
    private static readonly string PreviewFolder = Path.Combine(Path.GetTempPath(), "mp4Edit-preview");
    private PreviewWindow? _previewWindow;

    /// <summary>
    /// Makes a quick, smaller version of the loop with exactly the export's settings (cut, fades or crossfade,
    /// crop, sound), joins it to itself a few times, and plays it on repeat.
    /// </summary>
    private async void Preview_Click(object sender, RoutedEventArgs e)
    {
        if (_sourcePath is null || _ffmpegPath is null || !_mediaReady) return;

        ClosePreview();
        Directory.CreateDirectory(PreviewFolder);
        string file = Path.Combine(PreviewFolder, $"{Guid.NewGuid():N}.mp4");

        int shortSide = SelectedShortSide is > 0 and < PreviewShortSide ? SelectedShortSide : PreviewShortSide;
        var options = CurrentOptions(file) with
        {
            ShortSide = shortSide, Crf = 23, Preset = "veryfast", Repeats = PreviewRepeats,
        };
        if (options.Validate() is { } problem)
        {
            MessageBox.Show(this, problem, "Can't preview", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string ffmpeg = _ffmpegPath;
        await RunJobAsync("Making preview", async (progress, ct) =>
        {
            await LoopExporter.ExportAsync(ffmpeg, options, progress, ct);

            StatusText.Text = $"Preview ready: the {options.OutputSeconds:0.0} s loop, played {PreviewRepeats} times in a row.";
            _previewWindow = new PreviewWindow(file,
                $"Preview of the loop at lower resolution, played {PreviewRepeats} times in a row so the joins you see are the real ones. " +
                $"A short pause every {PreviewRepeats}th time is only the Windows player starting the file again.")
            { Owner = this };
            _previewWindow.Closed += (_, _) => TryDelete(file);
            _previewWindow.Show();
        });
    }

    private void ClosePreview()
    {
        _previewWindow?.Close();
        _previewWindow = null;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Runs an ffmpeg job with the progress bar, Cancel button and error handling shared by export and preview.</summary>
    private async Task RunJobAsync(string verb, Func<IProgress<double>, CancellationToken, Task> job)
    {
        StopPlayback();
        _exportCts = new CancellationTokenSource();
        SetExporting(true);
        StatusText.Text = $"{verb}…";
        var progress = new Progress<double>(p =>
        {
            ExportProgress.Value = p;
            StatusText.Text = $"{verb}… {p:P0}";
        });

        try
        {
            await job(progress, _exportCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Cancelled.";
        }
        catch (Exception ex) when (ex is FfmpegException or IOException or Win32Exception or UnauthorizedAccessException)
        {
            StatusText.Text = "Something went wrong.";
            MessageBox.Show(this, "ffmpeg reported a problem:\n\n" + ex.Message, "Couldn't finish",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _exportCts.Dispose();
            _exportCts = null;
            SetExporting(false);
        }
    }

    private void SetExporting(bool exporting)
    {
        ExportProgress.Value = 0;
        ExportProgress.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Visibility = exporting ? Visibility.Visible : Visibility.Collapsed;
        if (exporting) ResultPanel.Visibility = Visibility.Collapsed;
        UpdateOptionsSummary();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _exportCts?.Cancel();

    private void PlayResult_Click(object sender, RoutedEventArgs e)
    {
        if (_lastOutput is not null && File.Exists(_lastOutput))
            new PreviewWindow(_lastOutput) { Owner = this }.Show();
    }

    private void ShowInFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_lastOutput is not null && File.Exists(_lastOutput))
            Process.Start("explorer.exe", $"/select,\"{_lastOutput}\"");
    }

    // ---------- ffmpeg ----------

    /// <summary>Unpacks the built-in ffmpeg on first run (a second or two), in the background.</summary>
    private async Task PrepareFfmpegAsync()
    {
        _ffmpegPath = await FfmpegLocator.FindAsync();
        _ffmpegChecked = true;
        UpdateOptionsSummary();
    }

    // ---------- Closing ----------

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_exportCts is not null)
        {
            if (MessageBox.Show(this, "An export is still running. Stop it and close?", "mp4Edit",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            _exportCts.Cancel();
        }
        _timer.Stop();
        Player.Close();
        ClosePreview();
        try { if (Directory.Exists(PreviewFolder)) Directory.Delete(PreviewFolder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? ExistingFolder(string? folder) =>
        !string.IsNullOrEmpty(folder) && Directory.Exists(folder) ? folder : null;
}
