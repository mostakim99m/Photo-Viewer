using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace PhotoViewer;

// Slideshow: full screen, timed advance with a fade, progress bar, floating controls
// (pause / previous / next / time per photo / shuffle / repeat), next photo decoded in advance.
public sealed partial class MainWindow
{
    private static readonly int[] SlideIntervals = { 3, 5, 10, 20 };
    private static readonly TimeSpan SlideTick = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(250);

    private bool _slideshow;
    private bool _slidePaused;
    private bool _slideBusy;                 // a photo change is in progress
    private bool _fullScreenBeforeSlideshow;
    private TimeSpan _slideElapsed;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _slideTimer;
    private readonly Random _random = new();
    private List<int> _shuffleOrder = new();
    private int _shufflePos;

    // Decoded-in-advance next photo
    private string? _preloadPath;
    private SoftwareBitmap? _preloadBitmap;
    private int _preloadVersion;

    private void Slideshow_Click(object sender, RoutedEventArgs e) => ToggleSlideshow();
    private void StopSlideshow_Click(object sender, RoutedEventArgs e) => StopSlideshow();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => TogglePause();

    private void ToggleSlideshow()
    {
        if (_slideshow) StopSlideshow();
        else StartSlideshow();
    }

    private void StartSlideshow()
    {
        if (!_settings.EnableSlideshow || _index < 0 || _photos.Count < 2 || _slideshow) return;

        _slideshow = true;
        _slidePaused = false;
        _slideElapsed = TimeSpan.Zero;
        _fullScreenBeforeSlideshow = _isFullScreen;
        if (!_isFullScreen) SetFullScreen(true);

        if (_settings.SlideshowShuffle) BuildShuffleOrder();
        MainImage.OpacityTransition = new ScalarTransition { Duration = FadeTime };

        SlideshowProgress.Value = 0;
        SlideshowProgress.Visibility = Visibility.Visible;
        UpdateSlideshowControls();

        if (_slideTimer == null)
        {
            _slideTimer = DispatcherQueue.CreateTimer();
            _slideTimer.Interval = SlideTick;
            _slideTimer.IsRepeating = true;
            _slideTimer.Tick += (_, _) => OnSlideTick();
        }
        _slideTimer.Start();

        // Show the controls for a moment so people know they're there.
        SetOverlayVisible(true);
        ScheduleOverlayHide(TimeSpan.FromSeconds(2.5));

        PreloadNext();
    }

    private void StopSlideshow()
    {
        if (!_slideshow) return;
        _slideshow = false;
        _slideTimer?.Stop();

        SlideshowProgress.Visibility = Visibility.Collapsed;
        SlideshowBar.Visibility = Visibility.Collapsed;
        MainImage.OpacityTransition = null;
        MainImage.Opacity = 1;
        DropPreloaded();

        if (!_fullScreenBeforeSlideshow) SetFullScreen(false);
        else UpdateUi();
    }

    private void TogglePause()
    {
        if (!_slideshow) return;
        _slidePaused = !_slidePaused;
        UpdateSlideshowControls();
    }

    private void OnSlideTick()
    {
        if (!_slideshow || _slidePaused || _slideBusy) return;

        _slideElapsed += SlideTick;
        var interval = TimeSpan.FromSeconds(_settings.SlideshowSeconds);
        SlideshowProgress.Value = Math.Min(100, _slideElapsed.TotalMilliseconds / interval.TotalMilliseconds * 100);

        if (_slideElapsed >= interval)
            RunSafe(() => AdvanceSlideAsync(+1, manual: false));
    }

    /// <summary>Moves to the next / previous photo with a fade. Stops at the end unless Repeat is on.</summary>
    private async Task AdvanceSlideAsync(int direction, bool manual)
    {
        if (!_slideshow || _slideBusy) return;

        int? target = NextSlideIndex(direction, consume: true);
        if (target == null)
        {
            if (!manual) StopSlideshow(); // reached the end
            return;
        }

        _slideBusy = true;
        try
        {
            _slideElapsed = TimeSpan.Zero;
            SlideshowProgress.Value = 0;

            MainImage.Opacity = 0;                    // fade out (OpacityTransition animates it)
            await Task.Delay(FadeTime);
            if (!_slideshow) return;

            await ShowAsync(target.Value);
            MainImage.Opacity = 1;                    // fade in
        }
        finally
        {
            _slideBusy = false;
            if (_slideshow) MainImage.Opacity = 1;
        }

        PreloadNext();
    }

    /// <summary>
    /// The photo that comes after (or before) the current one, honouring Shuffle and Repeat.
    /// With consume = false it only peeks (used for preloading).
    /// </summary>
    private int? NextSlideIndex(int direction, bool consume)
    {
        int count = _photos.Count;
        if (count == 0) return null;

        if (_settings.SlideshowShuffle && _shuffleOrder.Count == count)
        {
            int pos = _shufflePos + direction;
            if (pos >= count || pos < 0)
            {
                if (!_settings.SlideshowLoop) return null;
                if (!consume) return null; // a new order is made when we actually get there
                BuildShuffleOrder();
                pos = Math.Min(1, count - 1);
            }
            if (consume) _shufflePos = pos;
            return _shuffleOrder[pos];
        }

        int next = _index + direction;
        if (next >= count || next < 0)
        {
            if (!_settings.SlideshowLoop) return null;
            next = (next + count) % count;
        }
        return next;
    }

    /// <summary>A random order of all photos that starts with the current one.</summary>
    private void BuildShuffleOrder()
    {
        _shuffleOrder = Enumerable.Range(0, _photos.Count).Where(i => i != _index).ToList();
        for (int i = _shuffleOrder.Count - 1; i > 0; i--)
        {
            int j = _random.Next(i + 1);
            (_shuffleOrder[i], _shuffleOrder[j]) = (_shuffleOrder[j], _shuffleOrder[i]);
        }
        if (_index >= 0) _shuffleOrder.Insert(0, _index);
        _shufflePos = 0;
    }

    // ───────── Controls ─────────

    private void Interval_Click(object sender, RoutedEventArgs e)
    {
        int i = Array.IndexOf(SlideIntervals, _settings.SlideshowSeconds);
        _settings.SlideshowSeconds = SlideIntervals[(i + 1) % SlideIntervals.Length];
        SettingsStore.Save(_settings);
        UpdateSlideshowControls();
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e)
    {
        _settings.SlideshowShuffle = !_settings.SlideshowShuffle;
        SettingsStore.Save(_settings);
        if (_settings.SlideshowShuffle) BuildShuffleOrder();
        UpdateSlideshowControls();
        DropPreloaded();
        PreloadNext();
    }

    private void Loop_Click(object sender, RoutedEventArgs e)
    {
        _settings.SlideshowLoop = !_settings.SlideshowLoop;
        SettingsStore.Save(_settings);
        UpdateSlideshowControls();
    }

    private void UpdateSlideshowControls()
    {
        PlayPauseIcon.Glyph = _slidePaused ? "" : "";
        string playTip = _slidePaused ? "Play (Space)" : "Pause (Space)";
        ToolTipService.SetToolTip(PlayPauseButton, playTip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PlayPauseButton, playTip);

        IntervalText.Text = $"Every {_settings.SlideshowSeconds} s";

        SetToggleLook(ShuffleButton, ShuffleIcon, _settings.SlideshowShuffle, "Shuffle");
        SetToggleLook(LoopButton, LoopIcon, _settings.SlideshowLoop, "Repeat");
    }

    private static void SetToggleLook(Button button, FontIcon icon, bool on, string name)
    {
        button.Background = on ? ActiveToolBrush : TransparentBrush;
        if (on) icon.Foreground = AccentBrush;
        else icon.ClearValue(IconElement.ForegroundProperty);
        string tip = $"{name}: {(on ? "on" : "off")}";
        ToolTipService.SetToolTip(button, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, tip);
    }

    // ───────── Preloading ─────────

    /// <summary>Decodes the upcoming photo in the background so the change is instant.</summary>
    private void PreloadNext()
    {
        if (!_slideshow) return;
        int? next = NextSlideIndex(+1, consume: false);
        if (next == null || next == _index) return;
        string path = _photos[next.Value].Path;
        if (string.Equals(path, _preloadPath, StringComparison.OrdinalIgnoreCase)) return;

        DropPreloaded();
        _preloadPath = path;
        int version = ++_preloadVersion;
        RunSafe(async () =>
        {
            try
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                var bitmap = await DecodeAsync(file, BitmapRotation.None);
                if (version != _preloadVersion || !_slideshow) { bitmap.Dispose(); return; }
                _preloadBitmap = bitmap;
            }
            catch
            {
                if (version == _preloadVersion) _preloadPath = null; // ShowAsync will decode it normally
            }
        });
    }

    /// <summary>Hands over the preloaded bitmap if it is the one we need.</summary>
    private SoftwareBitmap? TakePreloaded(string path, BitmapRotation rotation)
    {
        if (_preloadBitmap == null || rotation != BitmapRotation.None ||
            !string.Equals(path, _preloadPath, StringComparison.OrdinalIgnoreCase))
            return null;

        var bitmap = _preloadBitmap;
        _preloadBitmap = null;
        _preloadPath = null;
        return bitmap;
    }

    private void DropPreloaded()
    {
        _preloadVersion++;
        _preloadBitmap?.Dispose();
        _preloadBitmap = null;
        _preloadPath = null;
    }
}
