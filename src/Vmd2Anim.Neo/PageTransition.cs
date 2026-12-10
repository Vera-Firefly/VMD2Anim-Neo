using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Vmd2Anim.Neo;

public sealed class PageTransition
{
    private readonly FrameworkElement[] pages;
    private readonly TranslateTransform[] offsets;
    private int current;
    private int revision;

    public PageTransition(params FrameworkElement[] pages)
    {
        this.pages = pages;
        offsets = pages.Select(_ => new TranslateTransform()).ToArray();
        for (var i = 0; i < pages.Length; i++)
        {
            pages[i].RenderTransform = offsets[i];
            Reset(i, i == current);
        }
    }

    public void Show(int index, bool animate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, pages.Length);
        if (index == current && animate) return;

        var previous = current;
        var incomingVisible = pages[index].Visibility == Visibility.Visible;
        var incomingOpacity = pages[index].Opacity;
        var incomingOffset = offsets[index].Y;
        var outgoingOpacity = pages[previous].Opacity;
        var outgoingOffset = offsets[previous].Y;
        var direction = index > previous ? 1 : -1;
        var version = ++revision;
        current = index;

        // Removing old clocks also prevents interrupted completions from hiding a new page.
        for (var i = 0; i < pages.Length; i++) Reset(i, i == index);
        if (!animate || index == previous) return;

        var incoming = pages[index];
        var outgoing = pages[previous];
        outgoing.Visibility = Visibility.Visible;
        outgoing.IsHitTestVisible = false;
        KeyboardNavigation.SetTabNavigation(outgoing, KeyboardNavigationMode.None);
        Panel.SetZIndex(incoming, 1);

        var entrance = new DoubleAnimation(incomingVisible ? incomingOpacity : 0, 1,
            TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        entrance.Completed += (_, _) =>
        {
            if (version != revision) return;
            for (var i = 0; i < pages.Length; i++) Reset(i, i == current);
        };
        incoming.BeginAnimation(UIElement.OpacityProperty, entrance);
        offsets[index].BeginAnimation(TranslateTransform.YProperty,
            Motion(incomingVisible ? incomingOffset : direction * 10, 0, 200));
        outgoing.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(outgoingOpacity, 0, TimeSpan.FromMilliseconds(110)));
        offsets[previous].BeginAnimation(TranslateTransform.YProperty,
            Motion(outgoingOffset, -direction * 4, 110));
    }

    private static DoubleAnimation Motion(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

    private void Reset(int index, bool visible)
    {
        var page = pages[index];
        page.BeginAnimation(UIElement.OpacityProperty, null);
        offsets[index].BeginAnimation(TranslateTransform.YProperty, null);
        page.Opacity = 1;
        offsets[index].Y = 0;
        page.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        page.IsHitTestVisible = visible;
        page.ClearValue(KeyboardNavigation.TabNavigationProperty);
        Panel.SetZIndex(page, 0);
    }
}
