using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Clicky.Helpers;

namespace Clicky.Views;

public enum NavigationMode
{
    FollowingCursor,
    NavigatingToTarget,
    PointingAtTarget
}

public partial class OverlayWindow : Window
{
    private readonly DispatcherTimer _cursorFollowTimer;
    private Storyboard? _pulseStoryboard;
    private double _dpiScale = 1.0;

    private NavigationMode _navigationMode = NavigationMode.FollowingCursor;
    private DispatcherTimer? _navigationTimer;
    private double _currentDotX;
    private double _currentDotY;
    private double _cursorXWhenNavigationStarted;
    private double _cursorYWhenNavigationStarted;
    private bool _isReturningToCursor;

    private static readonly string[] PointerPhrases =
    {
        "right here!", "this one!", "over here!",
        "click this!", "here it is!", "found it!"
    };

    private static readonly Random Rng = new();

    public OverlayWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _cursorFollowTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _cursorFollowTimer.Tick += OnCursorFollowTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        MakeClickThrough();
        UpdateDpiScale();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpiScale = newDpi.DpiScaleX;
    }

    private void UpdateDpiScale()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        uint dpi = Win32Interop.GetDpiForWindow(hwnd);
        if (dpi > 0)
            _dpiScale = dpi / 96.0;
    }

    private void MakeClickThrough()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE,
            extendedStyle
            | Win32Interop.WS_EX_TRANSPARENT
            | Win32Interop.WS_EX_TOOLWINDOW
            | Win32Interop.WS_EX_NOACTIVATE);
    }

    public void ShowCursor()
    {
        CursorDot.Visibility = Visibility.Visible;
        _cursorFollowTimer.Start();
        if (!IsVisible) Show();
    }

    public void HideCursor()
    {
        _cursorFollowTimer.Stop();
        CursorDot.Visibility = Visibility.Collapsed;
    }

    public void ShowListening()
    {
        ListeningRing.Visibility = Visibility.Visible;
        StatusBubble.Visibility = Visibility.Visible;
        StatusText.Text = "Listening...";
        StartPulseAnimation();
        ShowCursor();
    }

    public void ShowProcessing()
    {
        StopPulseAnimation();
        ListeningRing.Visibility = Visibility.Collapsed;
        StatusText.Text = "Thinking...";
    }

    public void ShowResponse(string text)
    {
        StatusBubble.Visibility = Visibility.Collapsed;
        ResponseBubble.Visibility = Visibility.Visible;
        ResponseText.Text = text;
    }

    public void AppendResponseText(string delta)
    {
        if (ResponseBubble.Visibility != Visibility.Visible)
        {
            StatusBubble.Visibility = Visibility.Collapsed;
            ResponseBubble.Visibility = Visibility.Visible;
            ResponseText.Text = "";
        }
        ResponseText.Text += delta;
    }

    public void HideAll()
    {
        CancelNavigation();
        StopPulseAnimation();
        _cursorFollowTimer.Stop();

        CursorDot.Visibility = Visibility.Collapsed;
        ListeningRing.Visibility = Visibility.Collapsed;
        ResponseBubble.Visibility = Visibility.Collapsed;
        StatusBubble.Visibility = Visibility.Collapsed;
        NavigationBubble.Visibility = Visibility.Collapsed;
    }

    public void FadeOutAfterDelay(TimeSpan delay)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var fadeOut = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(500));
            fadeOut.Completed += (_, _) =>
            {
                HideAll();
                Opacity = 1.0;
            };
            BeginAnimation(OpacityProperty, fadeOut);
        };
        timer.Start();
    }

    // --- Element Navigation ---

    public void NavigateToScreenPointInPhysicalPixels(double physicalX, double physicalY)
    {
        double targetCanvasX = (physicalX / _dpiScale) - Left;
        double targetCanvasY = (physicalY / _dpiScale) - Top;

        targetCanvasX = Math.Max(20, Math.Min(targetCanvasX, Width - 20));
        targetCanvasY = Math.Max(20, Math.Min(targetCanvasY, Height - 20));

        GetCurrentCursorCanvasPosition(out var cursorCanvasX, out var cursorCanvasY);
        _cursorXWhenNavigationStarted = cursorCanvasX;
        _cursorYWhenNavigationStarted = cursorCanvasY;

        _navigationMode = NavigationMode.NavigatingToTarget;
        _isReturningToCursor = false;

        ResponseBubble.Visibility = Visibility.Collapsed;
        StatusBubble.Visibility = Visibility.Collapsed;

        AnimateBezierArc(targetCanvasX, targetCanvasY, () =>
        {
            if (_navigationMode != NavigationMode.NavigatingToTarget) return;
            StartPointingAtElement();
        });
    }

    private void AnimateBezierArc(double destX, double destY, Action onComplete)
    {
        _navigationTimer?.Stop();

        double startX = _currentDotX;
        double startY = _currentDotY;

        double deltaX = destX - startX;
        double deltaY = destY - startY;
        double distance = Math.Sqrt(deltaX * deltaX + deltaY * deltaY);

        double flightDurationSeconds = Math.Min(Math.Max(distance / 800.0, 0.5), 1.4);
        double frameInterval = 1.0 / 60.0;
        int totalFrames = (int)(flightDurationSeconds / frameInterval);
        int currentFrame = 0;

        double midX = (startX + destX) / 2.0;
        double midY = (startY + destY) / 2.0;
        double arcHeight = Math.Min(distance * 0.2, 80.0);
        double controlX = midX;
        double controlY = midY - arcHeight;

        _navigationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _navigationTimer.Tick += (_, _) =>
        {
            currentFrame++;

            if (currentFrame > totalFrames)
            {
                _navigationTimer!.Stop();
                _navigationTimer = null;
                SetDotPosition(destX, destY);
                onComplete();
                return;
            }

            double linearProgress = (double)currentFrame / totalFrames;
            // Smoothstep: 3t² - 2t³
            double t = linearProgress * linearProgress * (3.0 - 2.0 * linearProgress);

            double oneMinusT = 1.0 - t;
            double bezierX = oneMinusT * oneMinusT * startX
                           + 2.0 * oneMinusT * t * controlX
                           + t * t * destX;
            double bezierY = oneMinusT * oneMinusT * startY
                           + 2.0 * oneMinusT * t * controlY
                           + t * t * destY;

            SetDotPosition(bezierX, bezierY);

            double scalePulse = Math.Sin(linearProgress * Math.PI);
            double scale = 1.0 + scalePulse * 0.3;
            CursorDot.RenderTransform = new ScaleTransform(scale, scale,
                CursorDot.Width / 2, CursorDot.Height / 2);
        };
        _navigationTimer.Start();
    }

    private void StartPointingAtElement()
    {
        _navigationMode = NavigationMode.PointingAtTarget;
        CursorDot.RenderTransform = Transform.Identity;

        NavigationBubble.Visibility = Visibility.Visible;
        NavigationBubbleText.Text = "";

        var phrase = PointerPhrases[Rng.Next(PointerPhrases.Length)];
        StreamNavigationBubbleText(phrase, 0, () =>
        {
            var holdTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            holdTimer.Tick += (_, _) =>
            {
                holdTimer.Stop();
                if (_navigationMode != NavigationMode.PointingAtTarget) return;
                NavigationBubble.Visibility = Visibility.Collapsed;
                StartFlyingBackToCursor();
            };
            holdTimer.Start();
        });
    }

    private void StreamNavigationBubbleText(string phrase, int charIndex, Action onComplete)
    {
        if (_navigationMode != NavigationMode.PointingAtTarget) return;
        if (charIndex >= phrase.Length)
        {
            onComplete();
            return;
        }

        NavigationBubbleText.Text += phrase[charIndex];

        double delayMs = Rng.Next(30, 60);
        var charTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
        charTimer.Tick += (_, _) =>
        {
            charTimer.Stop();
            StreamNavigationBubbleText(phrase, charIndex + 1, onComplete);
        };
        charTimer.Start();
    }

    private void StartFlyingBackToCursor()
    {
        GetCurrentCursorCanvasPosition(out var cursorX, out var cursorY);

        _navigationMode = NavigationMode.NavigatingToTarget;
        _isReturningToCursor = true;

        AnimateBezierArc(cursorX, cursorY, FinishNavigationAndResumeFollowing);
    }

    private void CancelNavigation()
    {
        _navigationTimer?.Stop();
        _navigationTimer = null;
        _navigationMode = NavigationMode.FollowingCursor;
        _isReturningToCursor = false;
        NavigationBubble.Visibility = Visibility.Collapsed;
        CursorDot.RenderTransform = Transform.Identity;
    }

    private void FinishNavigationAndResumeFollowing()
    {
        _navigationTimer?.Stop();
        _navigationTimer = null;
        _navigationMode = NavigationMode.FollowingCursor;
        _isReturningToCursor = false;
        NavigationBubble.Visibility = Visibility.Collapsed;
        CursorDot.RenderTransform = Transform.Identity;
    }

    private void SetDotPosition(double canvasX, double canvasY)
    {
        _currentDotX = canvasX;
        _currentDotY = canvasY;

        double dotOffset = CursorDot.Width / 2;
        Canvas.SetLeft(CursorDot, canvasX - dotOffset);
        Canvas.SetTop(CursorDot, canvasY - dotOffset);

        double bubbleOffsetX = 20;
        double bubbleOffsetY = -25;
        Canvas.SetLeft(NavigationBubble, canvasX + bubbleOffsetX);
        Canvas.SetTop(NavigationBubble, canvasY + bubbleOffsetY);
    }

    // --- Cursor Following ---

    private void OnCursorFollowTick(object? sender, EventArgs e)
    {
        if (_navigationMode == NavigationMode.NavigatingToTarget && !_isReturningToCursor)
            return;

        if (_navigationMode == NavigationMode.PointingAtTarget)
            return;

        if (_navigationMode == NavigationMode.NavigatingToTarget && _isReturningToCursor)
        {
            GetCurrentCursorCanvasPosition(out var curX, out var curY);
            double distFromStart = Math.Sqrt(
                Math.Pow(curX - _cursorXWhenNavigationStarted, 2) +
                Math.Pow(curY - _cursorYWhenNavigationStarted, 2));
            if (distFromStart > 100)
                CancelNavigation();
            return;
        }

        GetCurrentCursorCanvasPosition(out var canvasX, out var canvasY);
        _currentDotX = canvasX;
        _currentDotY = canvasY;

        double dotCenterOffset = CursorDot.Width / 2;
        Canvas.SetLeft(CursorDot, canvasX - dotCenterOffset);
        Canvas.SetTop(CursorDot, canvasY - dotCenterOffset);

        if (ListeningRing.Visibility == Visibility.Visible)
        {
            double ringOffset = ListeningRing.Width / 2;
            Canvas.SetLeft(ListeningRing, canvasX - ringOffset);
            Canvas.SetTop(ListeningRing, canvasY - ringOffset);
        }

        double bubbleOffsetX = 30;
        double bubbleOffsetY = 30;

        if (StatusBubble.Visibility == Visibility.Visible)
        {
            Canvas.SetLeft(StatusBubble, canvasX + bubbleOffsetX);
            Canvas.SetTop(StatusBubble, canvasY + bubbleOffsetY);
        }

        if (ResponseBubble.Visibility == Visibility.Visible)
        {
            double responseBubbleX = canvasX + bubbleOffsetX;
            double responseBubbleY = canvasY + bubbleOffsetY + 30;

            if (responseBubbleX + 420 > Width)
                responseBubbleX = canvasX - 420 - bubbleOffsetX;
            if (responseBubbleY + 200 > Height)
                responseBubbleY = canvasY - 200 - bubbleOffsetY;

            Canvas.SetLeft(ResponseBubble, responseBubbleX);
            Canvas.SetTop(ResponseBubble, responseBubbleY);
        }
    }

    private void GetCurrentCursorCanvasPosition(out double canvasX, out double canvasY)
    {
        if (!Win32Interop.GetCursorPos(out var cursorPos))
        {
            canvasX = _currentDotX;
            canvasY = _currentDotY;
            return;
        }
        canvasX = (cursorPos.X / _dpiScale) - Left;
        canvasY = (cursorPos.Y / _dpiScale) - Top;
    }

    // --- Pulse Animation ---

    private void StartPulseAnimation()
    {
        StopPulseAnimation();

        var opacityAnimation = new DoubleAnimation
        {
            From = 0.3,
            To = 1.0,
            Duration = TimeSpan.FromMilliseconds(800),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase()
        };

        _pulseStoryboard = new Storyboard();
        Storyboard.SetTarget(opacityAnimation, ListeningRing);
        Storyboard.SetTargetProperty(opacityAnimation, new PropertyPath(OpacityProperty));
        _pulseStoryboard.Children.Add(opacityAnimation);
        _pulseStoryboard.Begin();
    }

    private void StopPulseAnimation()
    {
        _pulseStoryboard?.Stop();
        _pulseStoryboard = null;
        ListeningRing.Opacity = 0;
    }
}
