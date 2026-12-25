using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BizAccounts.App.Infrastructure;

/// <summary>Short, optional motion. Off when Windows animations are disabled or there is no graphics acceleration.</summary>
public static class Motion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation && RenderCapability.Tier >> 16 > 0;

    public static DoubleAnimation Ease(double to, int ms, double? from = null) => new()
    {
        From = from, To = to, Duration = TimeSpan.FromMilliseconds(Enabled ? ms : 0),
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
    };

    /// <summary>Fades an element in while it settles by a few pixels.</summary>
    public static void Enter(UIElement e, double offset = 8, int ms = 180)
    {
        if (!Enabled) return;
        var move = new TranslateTransform();
        e.RenderTransform = move;
        e.BeginAnimation(UIElement.OpacityProperty, Ease(1, ms, 0));
        move.BeginAnimation(TranslateTransform.YProperty, Ease(0, ms, offset));
    }
}
