using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DaleelHub.ViewModels;

namespace DaleelHub.Views;

public partial class RadioView : UserControl
{
    private const double WideThreshold = 840;
    private const double Gap = 14;

    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };

    public static readonly DependencyProperty CompactProperty = DependencyProperty.Register(
        nameof(Compact), typeof(bool), typeof(RadioView), new PropertyMetadata(false, OnCompactChanged));

    private RadioViewModel? _vm;
    private bool _isWide;
    private bool _layoutApplied;

    /// <summary>True in the F4 in-game overlay: radio settings, logo and theme only.</summary>
    public bool Compact
    {
        get => (bool)GetValue(CompactProperty);
        set => SetValue(CompactProperty, value);
    }

    public RadioView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachVm();
        Loaded += OnLoaded;
        Unloaded += (_, _) => DetachVm();
    }

    private static void OnCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RadioView view) view.ApplyMode();
    }

    private void ApplyMode()
    {
        bool compact = Compact;
        CompactLayout.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        HeaderBar.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        BodyScroll.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    // ===== ViewModel wiring =====

    private void AttachVm()
    {
        var vm = DataContext as RadioViewModel;
        if (ReferenceEquals(vm, _vm)) return;
        DetachVm();
        _vm = vm;
        if (_vm == null) return;
        _vm.BusyChanged += UpdateBusyVisuals;
        _layoutApplied = false;
        if (IsLoaded) SyncFromVm();
    }

    private void DetachVm()
    {
        if (_vm == null) return;
        _vm.BusyChanged -= UpdateBusyVisuals;
        _vm = null;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachVm();
        SyncFromVm();
    }

    private void SyncFromVm()
    {
        if (_vm == null) return;
        ApplyResponsive(ActualWidth >= WideThreshold, force: true);
        UpdateBusyVisuals(_vm.IsBusy);
    }

    // ===== Responsive layout =====

    private void View_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_vm == null) return;
        ApplyResponsive(e.NewSize.Width >= WideThreshold);
    }

    private void ApplyResponsive(bool wide, bool force = false)
    {
        if (!force && _layoutApplied && wide == _isWide) return;
        _isWide = wide;
        _layoutApplied = true;

        StackA.Children.Clear();
        StackB.Children.Clear();

        if (wide)
        {
            StackA.Children.Add(AddCard);
            StackA.Children.Add(TracksCard);
            StackB.Children.Add(StationCard);
            StackB.Children.Add(NotesCard);
            TracksCard.Margin = new Thickness(0, Gap, 0, 0);
            NotesCard.Margin = new Thickness(0, Gap, 0, 0);
            ColGap.Width = new GridLength(Gap);
        }
        else
        {
            StackA.Children.Add(AddCard);
            StackA.Children.Add(TracksCard);
            StackA.Children.Add(StationCard);
            StackA.Children.Add(NotesCard);
            TracksCard.Margin = new Thickness(0, Gap, 0, 0);
            StationCard.Margin = new Thickness(0, Gap, 0, 0);
            NotesCard.Margin = new Thickness(0, Gap, 0, 0);
            ColGap.Width = new GridLength(0);
        }
    }

    // ===== Track title editing =====

    private void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: RadioTrackItem item }) item.CommitTitle();
    }

    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (sender is TextBox { DataContext: RadioTrackItem item } tb)
        {
            item.CommitTitle();
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Keyboard.ClearFocus();
        }
        e.Handled = true;
    }

    // ===== Busy state =====

    private void UpdateBusyVisuals(bool busy)
    {
        BusyStrip.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        InstallContent.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        InstallBusy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CompactSpinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;

        AnimateSpinner(BusySpinner, busy);
        AnimateSpinner(InstallSpinner, busy);
        AnimateSpinner(CompactSpinner, busy);
    }

    private void CompactQuickBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (DataContext is RadioViewModel vm && vm.AddLinksCommand.CanExecute(null))
        {
            vm.AddLinksCommand.Execute(null);
            e.Handled = true;
        }
    }

    private static void AnimateSpinner(System.Windows.Shapes.Shape spinner, bool busy)
    {
        if (spinner.RenderTransform is not RotateTransform rotate) return;
        if (busy)
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900))
            {
                RepeatBehavior = RepeatBehavior.Forever,
            });
        }
        else
        {
            rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }
}
