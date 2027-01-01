using Gta6SaudiLauncher.Infrastructure;

namespace Gta6SaudiLauncher.ViewModels;

/// <summary>Shared view model for every "coming soon" tab; one view (PlaceholderView) renders them all.</summary>
public sealed class PlaceholderViewModel : ObservableObject
{
    public string Title { get; }
    public string Subtitle { get; }
    public string Glyph { get; }
    public string Headline { get; }
    public string Description { get; }
    public string Hint { get; }

    public PlaceholderViewModel(string title, string subtitle, string glyph, string headline, string description)
    {
        Title = title;
        Subtitle = subtitle;
        Glyph = glyph;
        Headline = headline;
        Description = description;
        Hint = "هذا القسم محجوز لميزة قادمة — جاهز للربط لاحقاً دون تعديل الهيكل.";
    }
}
