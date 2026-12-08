using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using NexaDock.UI.Widgets;

namespace NexaDock.UI.Controls;

/// <summary>
/// A widget tile on the bar. To screen readers and Voice Access it is a button named after the
/// widget ("Clock, 6:42 PM"), and invoking it does what a click does.
/// </summary>
public sealed class AccessibleTile : Border
{
    public static readonly RoutedEvent InvokedEvent =
        EventManager.RegisterRoutedEvent(nameof(Invoked), RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(AccessibleTile));

    public event RoutedEventHandler Invoked
    {
        add => AddHandler(InvokedEvent, value);
        remove => RemoveHandler(InvokedEvent, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TilePeer(this);

    private sealed class TilePeer(AccessibleTile owner) : FrameworkElementAutomationPeer(owner), IInvokeProvider
    {
        private WidgetViewModel? Widget => owner.DataContext as WidgetViewModel;

        protected override string GetNameCore() =>
            AutomationProperties.GetName(owner) is { Length: > 0 } set ? set : Widget?.AccessibleName ?? base.GetNameCore();

        protected override string GetHelpTextCore() => Widget?.AccessibleStatus ?? string.Empty;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        protected override string GetClassNameCore() => "NexaDockTile";

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;

        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

        public void Invoke() => owner.Dispatcher.BeginInvoke(() => owner.RaiseEvent(new RoutedEventArgs(InvokedEvent, owner)));
    }
}
