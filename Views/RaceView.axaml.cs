using System;
using Avalonia.Controls;
using ApexRush.ViewModels;

namespace ApexRush.Views;

public partial class RaceView : UserControl
{
    public RaceView()
    {
        InitializeComponent();
        Canvas.ExitRequested += () => (DataContext as RaceViewModel)?.Exit();
        Canvas.RestartRequested += () => (DataContext as RaceViewModel)?.Restart();
        Canvas.ContinueRequested += () => (DataContext as RaceViewModel)?.Continue();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Canvas.Race = (DataContext as RaceViewModel)?.Race;
    }
}
