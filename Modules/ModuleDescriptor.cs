using System.Windows;

namespace Gta6SaudiLauncher.Modules;

/// <summary>One sidebar entry. ViewModel is what the shell's ContentControl renders (DataTemplates in App.xaml).</summary>
public sealed class ModuleDescriptor
{
    public string Id { get; }
    public string Title { get; }
    public string Glyph { get; }
    public bool IsComingSoon { get; }
    public object ViewModel { get; }

    public ModuleDescriptor(string id, string title, string glyph, bool isComingSoon, object viewModel)
    {
        Id = id;
        Title = title;
        Glyph = glyph;
        IsComingSoon = isComingSoon;
        ViewModel = viewModel;
    }

    public Visibility BadgeVisibility => IsComingSoon ? Visibility.Visible : Visibility.Collapsed;
}
