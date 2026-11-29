using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskDock.Services;

namespace TaskDock.Widgets;

/// <summary>Zeigt, was gerade läuft (Spotify, Browser, …), mit Fortschritt und Steuerung.</summary>
public partial class MediaWidget : UserControl
{
    private readonly MediaService _media = MediaService.Instance;
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly TextBlock _tipText = new();

    public MediaWidget()
    {
        InitializeComponent();
        Root.ToolTip = new ToolTip { Content = _tipText, Placement = PlacementMode.Top };
        _media.TrackChanged += OnTrackChanged;
        _media.StateChanged += UpdateProgress;
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _progressTimer.Start();
        Loaded += async (_, _) =>
        {
            await _media.StartAsync();
            OnTrackChanged();
        };
    }

    internal string DebugText => _tipText.Text.Replace("\n", " | ");

    private void OnTrackChanged()
    {
        if (!_media.HasTrack)
        {
            Root.Visibility = Visibility.Collapsed;
            return;
        }
        TitleText.Text = _media.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(_media.Artist) ? _media.Album : _media.Artist;
        var cover = _media.Cover;
        Art.Background = cover != null ? new ImageBrush(cover) { Stretch = Stretch.UniformToFill } : null;
        ArtPlaceholder.Visibility = cover != null ? Visibility.Collapsed : Visibility.Visible;
        Root.Visibility = Visibility.Visible;
        UpdateProgress();
    }

    private void UpdateProgress()
    {
        if (Root.Visibility != Visibility.Visible) return;
        PlayGlyph.Text = _media.IsPlaying ? "" : "";

        var total = _media.Duration;
        if (total.TotalSeconds <= 1)
        {
            ProgressArea.Visibility = Visibility.Collapsed;
            _tipText.Text = $"{TitleText.Text}\n{ArtistText.Text}";
            return;
        }
        var position = _media.Position;
        ProgressArea.Visibility = Visibility.Visible;
        ProgressArea.Cursor = _media.CanSeek ? Cursors.Hand : null;
        double width = ProgressArea.ActualWidth > 0 ? ProgressArea.ActualWidth : 128;
        ProgressFill.Width = Math.Max(0, width * position.TotalSeconds / total.TotalSeconds);
        _tipText.Text = $"{TitleText.Text}\n{ArtistText.Text}\n{FormatTime(position)} / {FormatTime(total)}"
                        + (_media.CanSeek ? "\nKlick auf den Balken: an diese Stelle springen" : "");
    }

    internal static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private async void Progress_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // Klick auf den Balken soll das Dock nicht verschieben
        if (!_media.CanSeek || ProgressArea.ActualWidth <= 0) return;
        double fraction = Math.Clamp(e.GetPosition(ProgressArea).X / ProgressArea.ActualWidth, 0, 1);
        await _media.SeekAsync(TimeSpan.FromSeconds(_media.Duration.TotalSeconds * fraction));
        UpdateProgress();
    }

    /// <summary>Klick auf Cover oder Titel: die Musik-App (z. B. Spotify) nach vorne holen bzw. öffnen.</summary>
    private void OpenApp_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _media.OpenSourceApp();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _media.PlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => _media.Next();
    private void Prev_Click(object sender, RoutedEventArgs e) => _media.Previous();
}
