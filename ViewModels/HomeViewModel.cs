using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Gta6SaudiLauncher.Core;
using Gta6SaudiLauncher.Infrastructure;
using Gta6SaudiLauncher.Modules;

namespace Gta6SaudiLauncher.ViewModels;

/// <summary>One module card shown on the Daleel hub dashboard.</summary>
public sealed class HomeModuleCard
{
    public string Id { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public string Glyph { get; }
    public bool IsComingSoon { get; }
    public RelayCommand OpenCommand { get; }

    public string StatusText => IsComingSoon ? "قريباً" : "جاهز";
    public bool IsReady => !IsComingSoon;

    public HomeModuleCard(ModuleDescriptor module, string subtitle, Action<string> select)
    {
        Id = module.Id;
        Title = module.Title;
        Subtitle = subtitle;
        Glyph = module.Glyph;
        IsComingSoon = module.IsComingSoon;
        OpenCommand = new RelayCommand(() => select(module.Id));
    }
}

/// <summary>Landing dashboard for the hub: brand hero, live stats and a card for every module.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private const string BrandSubtitle = "مركزك العربي لعالم الألعاب";

    public string BrandName => "دَليل";
    public string Subtitle => BrandSubtitle;
    public string VersionLabel => UpdateService.CurrentVersionLabel;
    public string VersionText => $"الإصدار {UpdateService.CurrentVersionLabel}";
    public string LocalizationStatus { get; }
    public int ReadyCount { get; }
    public int ComingSoonCount { get; }

    public ObservableCollection<HomeModuleCard> Cards { get; }

    public HomeViewModel(IReadOnlyList<ModuleDescriptor> modules, Action<string> select, string localizationStatus)
    {
        LocalizationStatus = localizationStatus;
        var cards = new List<HomeModuleCard>();

        foreach (var m in modules)
        {
            if (m.Id == "home") continue;
            cards.Add(new HomeModuleCard(m, SubtitleFor(m.Id), select));
        }

        Cards = new ObservableCollection<HomeModuleCard>(cards);
        ReadyCount = cards.Count(c => !c.IsComingSoon);
        ComingSoonCount = cards.Count(c => c.IsComingSoon);
    }

    private static string SubtitleFor(string id) => id switch
    {
        "localization" => "الترجمة العربية وتشغيل اللعبة",
        "library" => "ألعابك ومحتواك وإضافاتك",
        "tools" => "أدوات مساعدة واختصارات",
        "downloads" => "التنزيلات والتحديثات",
        "settings" => "المظهر والمزايا والبيانات",
        _ => "وحدة من وحدات دليل"
    };
}
