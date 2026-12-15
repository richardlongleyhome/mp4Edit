using System.Windows;

namespace mp4Edit;

/// <summary>
/// Plays a loop on repeat, with an optional dark layer like the website's overlay. Used for exported files and
/// for quick previews made before exporting. Sound plays only if the file has any (that is, Keep sound was on).
/// </summary>
public partial class PreviewWindow : Window
{
    public PreviewWindow(string videoPath, string? note = null)
    {
        InitializeComponent();
        Title = note is null ? $"Loop preview – {Path.GetFileName(videoPath)}" : "Loop preview";
        if (note is not null) NoteText.Text = note;
        Player.Source = new Uri(videoPath);
        Loaded += (_, _) => Player.Play();
        Closed += (_, _) => Player.Close();
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        Player.Position = TimeSpan.Zero;
        Player.Play();
    }

    private void DarkSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Overlay is not null) Overlay.Opacity = e.NewValue;
    }
}
