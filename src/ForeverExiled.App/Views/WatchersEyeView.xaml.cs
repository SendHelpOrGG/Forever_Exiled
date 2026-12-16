namespace ForeverExiled.App.Views;

/// <summary>
/// The Watcher's Eyes screen.
///
/// Nothing here needs code: the cards are data the view model rebuilds on every publish, the panel's
/// rows are pooled by the same sync the cluster screen uses, and the only interaction with a state
/// machine behind it is the READ EYES button, which is a command on the view model. It exists as a
/// view so the frame can show it, hide it, and keep the cluster screen's own views untouched.
/// </summary>
public partial class WatchersEyeView : ContentView
{
    public WatchersEyeView() => InitializeComponent();
}
