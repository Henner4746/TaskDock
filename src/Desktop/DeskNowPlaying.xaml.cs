using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaskDock.Services;
using TaskDock.Widgets;

namespace TaskDock.Desktop;

public partial class DeskNowPlaying : UserControl
{
    private readonly MediaService _media = MediaService.Instance;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public DeskNowPlaying()
    {
        InitializeComponent();
        _media.TrackChanged += OnTrackChanged;
        _media.StateChanged += UpdateProgress;
        _timer.Tick += (_, _) => UpdateProgress();
        Loaded += async (_, _) =>
        {
            await _media.StartAsync();
            OnTrackChanged();
            _timer.Start();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            _media.TrackChanged -= OnTrackChanged;
            _media.StateChanged -= UpdateProgress;
        };
    }

    private void OnTrackChanged()
    {
        if (!_media.HasTrack)
        {
            Card.Visibility = Visibility.Collapsed;
            return;
        }
        TitleText.Text = _media.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(_media.Artist) ? _media.Album : _media.Artist;
        var cover = _media.Cover;
        Cover.Background = cover != null ? new ImageBrush(cover) { Stretch = Stretch.UniformToFill } : null;
        CoverPlaceholder.Visibility = cover != null ? Visibility.Collapsed : Visibility.Visible;
        Card.Visibility = Visibility.Visible;
        UpdateProgress();
    }

    private void UpdateProgress()
    {
        if (Card.Visibility != Visibility.Visible) return;
        PlayGlyph.Text = _media.IsPlaying ? "" : "";
        var total = _media.Duration;
        if (total.TotalSeconds <= 1)
        {
            ProgressFill.Width = 0;
            PosText.Text = LenText.Text = "";
            return;
        }
        var pos = _media.Position;
        double width = ProgressArea.ActualWidth > 0 ? ProgressArea.ActualWidth : 280;
        ProgressFill.Width = Math.Max(0, width * pos.TotalSeconds / total.TotalSeconds);
        PosText.Text = MediaWidget.FormatTime(pos);
        LenText.Text = MediaWidget.FormatTime(total);
        ProgressArea.Cursor = _media.CanSeek ? Cursors.Hand : null;
    }

    private async void Progress_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // nicht das Widget verschieben
        if (!_media.CanSeek || ProgressArea.ActualWidth <= 0) return;
        double fraction = Math.Clamp(e.GetPosition(ProgressArea).X / ProgressArea.ActualWidth, 0, 1);
        await _media.SeekAsync(TimeSpan.FromSeconds(_media.Duration.TotalSeconds * fraction));
        UpdateProgress();
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e) => _media.PlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => _media.Next();
    private void Prev_Click(object sender, RoutedEventArgs e) => _media.Previous();
}
