using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DaleelHub.Core;
using DaleelHub.Infrastructure;

namespace DaleelHub.ViewModels;

/// <summary>One row in the radio track list. Owns the editable title and commits renames to disk.</summary>
public sealed class RadioTrackItem : ObservableObject
{
    private readonly Action<RadioTrackItem> _remove;
    private readonly Action<RadioTrackItem> _retry;
    private string _title;

    public RadioTrack Model { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand RetryCommand { get; }

    public event Action<RadioTrackItem>? CommitRequested;

    public RadioTrackItem(RadioTrack model, Action<RadioTrackItem> remove, Action<RadioTrackItem> retry, Func<bool> canAct)
    {
        Model = model;
        _title = model.Title;
        _remove = remove;
        _retry = retry;
        RemoveCommand = new RelayCommand(() => _remove(this), canAct);
        RetryCommand = new RelayCommand(() => _retry(this), canAct);
    }

    public string Title
    {
        get => _title;
        set
        {
            string v = value ?? "";
            if (_title == v) return;
            _title = v;
            OnPropertyChanged();
        }
    }

    public bool IsReady => Model.Status == "ready";
    public bool IsError => Model.Status == "error";
    public bool ShowRetry => Model.Status == "error" || Model.Status == "pending";
    public bool ShowSpinner => Model.Status == "downloading";

    public string StatusText => Model.Status switch
    {
        "ready" => "جاهزة",
        "downloading" => "جارٍ التنزيل",
        "pending" => "في الانتظار",
        "error" => "فشل",
        _ => Model.Status,
    };

    public Brush StatusBrush => Model.Status switch
    {
        "ready" => Res("Emerald"),
        "downloading" => Res("GoldBright"),
        "error" => Res("Danger"),
        _ => Res("Text2"),
    };

    public Brush StatusSoft => Model.Status switch
    {
        "ready" => Res("EmeraldSoft"),
        "downloading" => Res("GoldSoft"),
        "error" => Res("DangerSoft"),
        _ => Res("CardHi"),
    };

    public string Details
    {
        get
        {
            if (Model.Status == "error") return string.IsNullOrEmpty(Model.Error) ? "فشل التنزيل" : Model.Error;
            if (Model.Status == "downloading") return "جارٍ التنزيل من يوتيوب...";
            if (Model.Status == "pending" || Model.Status == "") return "بانتظار التنزيل";
            string size = FormatSize(Model.SizeBytes);
            string ext = string.IsNullOrEmpty(Model.FileName) ? "" : Path.GetExtension(Model.FileName).TrimStart('.').ToUpperInvariant();
            var parts = new List<string>();
            if (size.Length > 0) parts.Add(size);
            if (ext.Length > 0) parts.Add(ext);
            if (!string.IsNullOrEmpty(Model.Author)) parts.Add(Model.Author);
            return parts.Count > 0 ? string.Join(" • ", parts) : Model.FileName;
        }
    }

    /// <summary>Applies the edited title: renames the audio file on disk and updates the model.</summary>
    public void CommitTitle()
    {
        string desired = (_title ?? "").Trim();
        if (desired.Length == 0) desired = string.IsNullOrEmpty(Model.Author) ? "أغنية" : Model.Author;
        if (string.Equals(desired, Model.Title, StringComparison.Ordinal) && string.Equals(_title, Model.Title, StringComparison.Ordinal))
            return;
        try
        {
            RadioCore.RenameTrackFile(Model, desired);
        }
        catch
        {
            // File locked or read-only: keep the model title, the file keeps its old name until retry.
        }
        _title = Model.Title;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Details));
        CommitRequested?.Invoke(this);
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(ShowRetry));
        OnPropertyChanged(nameof(ShowSpinner));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBrush));
        OnPropertyChanged(nameof(StatusSoft));
        OnPropertyChanged(nameof(Details));
    }

    public void RaiseCommands()
    {
        RemoveCommand.RaiseCanExecuteChanged();
        RetryCommand.RaiseCanExecuteChanged();
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        double mb = bytes / 1024.0 / 1024.0;
        // LRM wrappers keep the number and unit left-to-right inside the RTL row.
        if (mb >= 1) return "\u200E" + string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", mb) + "\u200E";
        return "\u200E" + string.Format(CultureInfo.InvariantCulture, "{0:F0} KB", bytes / 1024.0) + "\u200E";
    }

    private static Brush Res(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}

/// <summary>
/// Radio tab: link queue, downloads to the Daleel station folder, renaming and mod installation
/// into VODKA / Suspect. Singleton so downloads keep running while switching tabs.
/// </summary>
public sealed class RadioViewModel : ObservableObject
{
    private bool _isBusy;
    private string _busyText = "";
    private string _linksText = "";
    private string _stationSummary = "";
    private string _vodkaStateText = "";
    private string _suspectStateText = "";
    private Brush _vodkaStateBrush = Brushes.Gray;
    private Brush _vodkaStateSoft = Brushes.Transparent;
    private Brush _suspectStateBrush = Brushes.Gray;
    private Brush _suspectStateSoft = Brushes.Transparent;
    private string _installButtonText = "تثبيت / تحديث الراديو في اللانشر";
    private bool _shuffle;
    private bool _radioClock;
    private bool _showHud;
    private double _volume;
    private double _exteriorVolume;
    private string _lastStatus = "";
    private readonly DispatcherTimer _settingsApplyTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public Settings Config { get; } = SettingsStore.Current;
    public RadioLibrary Library { get; private set; }
    public ObservableCollection<RadioTrackItem> Tracks { get; } = new();

    public RelayCommand InstallCommand { get; }
    public RelayCommand OpenStationFolderCommand { get; }
    public RelayCommand AddLinksCommand { get; }
    public RelayCommand ClearLinksCommand { get; }
    public RelayCommand ApplySettingsCommand { get; }

    public event Action<string, ToastKind>? ToastRequested;
    public event Action<bool>? BusyChanged;

    public RadioViewModel()
    {
        LocalizationCore.AutoDetect(Config, out _, out _, out _);
        Library = RadioCore.LoadLibrary();
        RadioCore.TidyLibraryTitles(Library);
        foreach (var track in Library.Tracks) Tracks.Add(CreateItem(track));

        InstallCommand = new RelayCommand(() => _ = InstallAsync(), () => !IsBusy);
        OpenStationFolderCommand = new RelayCommand(OpenStationFolder, () => !IsBusy);
        AddLinksCommand = new RelayCommand(() => _ = AddLinksAsync(), () => !IsBusy && !string.IsNullOrWhiteSpace(LinksText));
        ClearLinksCommand = new RelayCommand(() => LinksText = "", () => !IsBusy && LinksText.Length > 0);
        ApplySettingsCommand = new RelayCommand(ApplySettingsNow);

        var prefs = RadioCore.LoadSettings();
        _shuffle = prefs.Shuffle;
        _radioClock = prefs.RadioClock;
        _showHud = prefs.ShowHud;
        _volume = prefs.Volume;
        _exteriorVolume = prefs.ExteriorVolume;
        _settingsApplyTimer.Tick += (_, _) => { _settingsApplyTimer.Stop(); ApplySettingsQuiet(); };

        RefreshStation();
    }

    // ===== Bindable state =====

    public bool IsBusy => _isBusy;
    public bool IsNotBusy => !_isBusy;

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public string LinksText
    {
        get => _linksText;
        set
        {
            if (!SetProperty(ref _linksText, value ?? "")) return;
            AddLinksCommand.RaiseCanExecuteChanged();
            ClearLinksCommand.RaiseCanExecuteChanged();
        }
    }

    public string StationSummary
    {
        get => _stationSummary;
        private set => SetProperty(ref _stationSummary, value);
    }

    public string VodkaStateText
    {
        get => _vodkaStateText;
        private set => SetProperty(ref _vodkaStateText, value);
    }

    public string SuspectStateText
    {
        get => _suspectStateText;
        private set => SetProperty(ref _suspectStateText, value);
    }

    public Brush VodkaStateBrush
    {
        get => _vodkaStateBrush;
        private set => SetProperty(ref _vodkaStateBrush, value);
    }

    public Brush VodkaStateSoft
    {
        get => _vodkaStateSoft;
        private set => SetProperty(ref _vodkaStateSoft, value);
    }

    public Brush SuspectStateBrush
    {
        get => _suspectStateBrush;
        private set => SetProperty(ref _suspectStateBrush, value);
    }

    public Brush SuspectStateSoft
    {
        get => _suspectStateSoft;
        private set => SetProperty(ref _suspectStateSoft, value);
    }

    public string InstallButtonText
    {
        get => _installButtonText;
        private set => SetProperty(ref _installButtonText, value);
    }

    public string StationPath => RadioCore.StationDir;

    public bool Shuffle
    {
        get => _shuffle;
        set { if (SetProperty(ref _shuffle, value)) ScheduleSettingsApply(); }
    }

    public bool RadioClock
    {
        get => _radioClock;
        set { if (SetProperty(ref _radioClock, value)) ScheduleSettingsApply(); }
    }

    public bool ShowHud
    {
        get => _showHud;
        set { if (SetProperty(ref _showHud, value)) ScheduleSettingsApply(); }
    }

    /// <summary>0..100, mapped to the 0.00..1.00 volume keys in station.ini / local_radio.ini.</summary>
    public double VolumePercent
    {
        get => Math.Round(_volume * 100);
        set
        {
            double v = Math.Clamp(value, 0, 100) / 100.0;
            if (SetProperty(ref _volume, v))
            {
                OnPropertyChanged(nameof(VolumeText));
                ScheduleSettingsApply();
            }
        }
    }

    public string VolumeText => $"{Math.Round(_volume * 100):0}٪";

    /// <summary>0..100, mapped to the 0.00..1.00 exterior_volume key in station.ini / local_radio.ini.</summary>
    public double ExteriorVolumePercent
    {
        get => Math.Round(_exteriorVolume * 100);
        set
        {
            double v = Math.Clamp(value, 0, 100) / 100.0;
            if (SetProperty(ref _exteriorVolume, v))
            {
                OnPropertyChanged(nameof(ExteriorVolumeText));
                ScheduleSettingsApply();
            }
        }
    }

    public string ExteriorVolumeText => $"{Math.Round(_exteriorVolume * 100):0}٪";

    /// <summary>Last user-visible status; shown inside the F4 overlay where the main toast host is hidden.</summary>
    public string LastStatus
    {
        get => _lastStatus;
        private set => SetProperty(ref _lastStatus, value);
    }

    /// <summary>One-line status for the F4 overlay: busy text while working, else the last result.</summary>
    public string CompactStatusText => _isBusy ? (_busyText ?? "جارٍ التنفيذ...") : (_lastStatus ?? "جاهز");

    /// <summary>Shows a spinner while a download/install runs in the F4 overlay.</summary>
    public bool CompactBusy => _isBusy;

    private RadioSettings BuildSettings() => new()
    {
        Shuffle = _shuffle,
        RadioClock = _radioClock,
        ShowHud = _showHud,
        Volume = _volume,
        ExteriorVolume = _exteriorVolume,
    };

    private void ScheduleSettingsApply()
    {
        _settingsApplyTimer.Stop();
        _settingsApplyTimer.Start();
    }

    private void ApplySettingsQuiet()
    {
        try { RadioCore.ApplySettings(Config, BuildSettings()); }
        catch { }
    }

    private void ApplySettingsNow()
    {
        try
        {
            RadioCore.ApplySettings(Config, BuildSettings());
            Toast("تم تطبيق إعدادات الراديو — تُحدَّث داخل اللعبة تلقائياً", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Toast("تعذر حفظ إعدادات الراديو: " + ex.Message, ToastKind.Error);
        }
    }

    public void RefreshSettings()
    {
        var prefs = RadioCore.LoadSettings();
        _shuffle = prefs.Shuffle;
        _radioClock = prefs.RadioClock;
        _showHud = prefs.ShowHud;
        _volume = prefs.Volume;
        _exteriorVolume = prefs.ExteriorVolume;
        OnPropertyChanged(nameof(Shuffle));
        OnPropertyChanged(nameof(RadioClock));
        OnPropertyChanged(nameof(ShowHud));
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(ExteriorVolumePercent));
        OnPropertyChanged(nameof(ExteriorVolumeText));
    }

    // ===== Helpers =====

    private RadioTrackItem CreateItem(RadioTrack model)
    {
        var item = new RadioTrackItem(model, RemoveItem, i => _ = RetryItemAsync(i), () => !IsBusy);
        item.CommitRequested += OnItemCommit;
        return item;
    }

    private void OnItemCommit(RadioTrackItem item)
    {
        SaveLibrary();
        RadioCore.SyncStation();
        RefreshStation();
        Toast("تم تحديث اسم الأغنية", ToastKind.Success);
    }

    private void SaveLibrary()
    {
        try
        {
            RadioCore.SaveLibrary(Library);
        }
        catch (Exception ex)
        {
            Toast("تعذر حفظ مكتبة الراديو: " + ex.Message, ToastKind.Error);
        }
    }

    private static Brush Res(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    private void Toast(string message, ToastKind kind = ToastKind.Success)
    {
        _lastStatus = message;
        OnPropertyChanged(nameof(LastStatus));
        OnPropertyChanged(nameof(CompactStatusText));
        ToastRequested?.Invoke(message, kind);
    }

    private void SetBusy(bool busy, string text)
    {
        bool changed = _isBusy != busy;
        _isBusy = busy;
        if (busy) BusyText = string.IsNullOrEmpty(text) ? "جارٍ التنفيذ..." : text;
        if (changed)
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(IsNotBusy));
            OnPropertyChanged(nameof(CompactStatusText));
            OnPropertyChanged(nameof(CompactBusy));
            BusyChanged?.Invoke(busy);
        }
        InstallCommand.RaiseCanExecuteChanged();
        OpenStationFolderCommand.RaiseCanExecuteChanged();
        AddLinksCommand.RaiseCanExecuteChanged();
        ClearLinksCommand.RaiseCanExecuteChanged();
        foreach (var item in Tracks) item.RaiseCommands();
    }

    private static string TrackWord(int n) => n switch
    {
        0 => "لا توجد أغاني",
        1 => "أغنية واحدة",
        2 => "أغنيتان",
        <= 10 => $"{n} أغانٍ",
        _ => $"{n} أغنية",
    };

    private static string TrackIdFor(string link)
    {
        string yt = RadioCore.ExtractYouTubeId(link);
        return yt.Length == 11 ? yt : "u" + RadioCore.Sha1Hex(link).Substring(0, 10);
    }

    /// <summary>Recomputes the station summary, install chips and command states.</summary>
    public void RefreshStation()
    {
        int ready = Tracks.Count(t => t.Model.Status == "ready");
        long bytes = Tracks.Where(t => t.Model.Status == "ready").Sum(t => t.Model.SizeBytes);
        double mb = bytes / 1024.0 / 1024.0;
        int total = Tracks.Count;
        string sizeText = "\u200E" + string.Format(CultureInfo.InvariantCulture, "{0:F1} MB", mb) + "\u200E";
        StationSummary = total == 0
            ? "لم تُضف أغاني بعد"
            : $"{TrackWord(total)} • {sizeText}" + (ready < total ? $" • {total - ready} قيد الانتظار" : "");

        var cfg = Config;
        LocalizationCore.AutoDetect(cfg, out _, out _, out _);
        var state = RadioCore.GetInstallState(cfg);

        if (!state.VodkaReady)
        {
            VodkaStateText = "VODKA: غير موجود";
            VodkaStateBrush = Res("Text3");
            VodkaStateSoft = Res("CardHi");
        }
        else if (state.VodkaInstalled)
        {
            VodkaStateText = "VODKA: مثبّت";
            VodkaStateBrush = Res("Emerald");
            VodkaStateSoft = Res("EmeraldSoft");
        }
        else
        {
            VodkaStateText = "VODKA: غير مثبّت";
            VodkaStateBrush = Res("Warn");
            VodkaStateSoft = Res("WarnSoft");
        }

        if (!state.SuspectReady)
        {
            SuspectStateText = "Suspect: غير موجود";
            SuspectStateBrush = Res("Text3");
            SuspectStateSoft = Res("CardHi");
        }
        else if (state.SuspectInstalled)
        {
            SuspectStateText = "Suspect: مثبّت";
            SuspectStateBrush = Res("Emerald");
            SuspectStateSoft = Res("EmeraldSoft");
        }
        else
        {
            SuspectStateText = "Suspect: غير مثبّت";
            SuspectStateBrush = Res("Warn");
            SuspectStateSoft = Res("WarnSoft");
        }

        InstallButtonText = state.AnyInstalled
            ? "تحديث الراديو في اللانشر"
            : "تثبيت الراديو في اللانشر";
    }

    // ===== Operations =====

    private async Task AddLinksAsync()
    {
        if (IsBusy) return;

        string raw = LinksText ?? "";
        string[] tokens = raw.Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            Toast("الصق رابط يوتيوب أو أكثر أولاً", ToastKind.Warn);
            return;
        }

        var links = new List<string>();
        var retryExisting = new List<RadioTrackItem>();
        int invalid = 0;
        int duplicates = 0;
        foreach (string token in tokens)
        {
            string link = RadioCore.NormalizeLink(token);
            if (link.Length == 0)
            {
                invalid++;
                continue;
            }
            if (links.Contains(link, StringComparer.OrdinalIgnoreCase))
            {
                duplicates++;
                continue;
            }
            string id = TrackIdFor(link);
            var existing = Library.Tracks.FirstOrDefault(t =>
                string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(t.Url) && string.Equals(RadioCore.NormalizeLink(t.Url), link, StringComparison.OrdinalIgnoreCase)));
            if (existing != null)
            {
                bool ready = existing.Status == "ready"
                    && !string.IsNullOrEmpty(existing.FileName)
                    && File.Exists(Path.Combine(RadioCore.StationDir, existing.FileName));
                if (ready)
                {
                    duplicates++;
                    continue;
                }

                var existingItem = Tracks.FirstOrDefault(i => ReferenceEquals(i.Model, existing));
                if (existingItem == null)
                {
                    existingItem = CreateItem(existing);
                    Tracks.Insert(0, existingItem);
                }
                if (existing.Status != "downloading")
                    retryExisting.Add(existingItem);
                else
                    duplicates++;
                continue;
            }
            links.Add(link);
        }

        if (invalid > 0) Toast($"تم تجاهل {invalid} رابط غير صالح", ToastKind.Warn);
        if (links.Count == 0 && retryExisting.Count == 0)
        {
            if (duplicates > 0) Toast("الروابط موجودة في القائمة مسبقاً", ToastKind.Info);
            else Toast("لم يتم العثور على رابط صالح", ToastKind.Warn);
            return;
        }

        SetBusy(true, "جارٍ تجهيز الروابط...");
        int added = 0;
        int failed = 0;
        try
        {
            RadioCore.SyncStation();
            int total = retryExisting.Count + links.Count;
            int index = 0;

            foreach (var existingItem in retryExisting)
            {
                index++;
                var model = existingItem.Model;
                try
                {
                    if (string.IsNullOrWhiteSpace(model.Title))
                    {
                        BusyText = $"جارٍ جلب اسم الأغنية... ({index}/{total})";
                        string ytId = RadioCore.ExtractYouTubeId(model.Url);
                        var (title, author) = await RadioCore.FetchTitleAsync(model.Url);
                        model.Author = author;
                        model.Title = title.Length > 0
                            ? title
                            : (ytId.Length == 11 ? "أغنية يوتيوب " + ytId : "أغنية");
                        existingItem.Title = model.Title;
                    }

                    model.Status = "downloading";
                    model.Error = "";
                    existingItem.Refresh();
                    SaveLibrary();
                    BusyText = $"جارٍ تنزيل: {model.Title} ({index}/{total})";
                    await RadioCore.DownloadTrackAsync(model);
                    added++;
                    RadioCore.SyncStation();
                    Toast($"تم تنزيل: {model.Title}", ToastKind.Success);
                }
                catch
                {
                    failed++;
                    Toast($"فشل تنزيل: {(string.IsNullOrEmpty(model.Title) ? model.Url : model.Title)}", ToastKind.Error);
                }
                existingItem.Refresh();
                SaveLibrary();
                RefreshStation();
            }

            foreach (string link in links)
            {
                index++;
                string ytId = RadioCore.ExtractYouTubeId(link);
                var model = new RadioTrack
                {
                    Id = TrackIdFor(link),
                    Url = link,
                    Title = "",
                    Author = "",
                    Status = "pending",
                    AddedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                };
                Library.Tracks.Add(model);
                var item = CreateItem(model);
                Tracks.Insert(0, item);
                RefreshStation();
                SaveLibrary();
                RadioCore.SyncStation();

                BusyText = $"جارٍ جلب اسم الأغنية... ({index}/{total})";
                var (title, author) = await RadioCore.FetchTitleAsync(link);
                model.Author = author;
                model.Title = title.Length > 0
                    ? title
                    : (ytId.Length == 11 ? "أغنية يوتيوب " + ytId : "أغنية");
                item.Title = model.Title;
                model.Status = "downloading";
                item.Refresh();
                SaveLibrary();

                BusyText = $"جارٍ تنزيل: {model.Title} ({index}/{total})";
                try
                {
                    await RadioCore.DownloadTrackAsync(model);
                    added++;
                    RadioCore.SyncStation();
                    Toast($"تم تنزيل: {model.Title}", ToastKind.Success);
                }
                catch
                {
                    failed++;
                    Toast($"فشل تنزيل: {model.Title}", ToastKind.Error);
                }
                item.Refresh();
                SaveLibrary();
                RefreshStation();
            }

            if (failed == 0) LinksText = "";
            if (failed == 0)
                Toast($"تمت إضافة {TrackWord(added)} إلى راديو دَليل", ToastKind.Success);
            else
                Toast($"تم تنزيل {added} وفشل {failed} — أعد المحاولة من القائمة", ToastKind.Error);
        }
        catch (Exception ex)
        {
            Toast("تعذر إضافة الروابط: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            SetBusy(false, "");
            RefreshStation();
        }
    }

    private async Task RetryItemAsync(RadioTrackItem item)
    {
        if (IsBusy) return;
        var model = item.Model;
        SetBusy(true, "جارٍ إعادة المحاولة...");
        try
        {
            if (string.IsNullOrWhiteSpace(model.Title))
            {
                string ytId = RadioCore.ExtractYouTubeId(model.Url);
                var (title, author) = await RadioCore.FetchTitleAsync(model.Url);
                model.Author = author;
                model.Title = title.Length > 0
                    ? title
                    : (ytId.Length == 11 ? "أغنية يوتيوب " + ytId : "أغنية");
                item.Title = model.Title;
            }
            model.Status = "downloading";
            model.Error = "";
            item.Refresh();
            BusyText = $"جارٍ تنزيل: {model.Title}";
            await RadioCore.DownloadTrackAsync(model);
            RadioCore.SyncStation();
            Toast($"تم تنزيل: {model.Title}", ToastKind.Success);
        }
        catch
        {
            Toast($"فشل تنزيل: {(string.IsNullOrEmpty(model.Title) ? model.Url : model.Title)}", ToastKind.Error);
        }
        finally
        {
            item.Refresh();
            SaveLibrary();
            SetBusy(false, "");
            RefreshStation();
        }
    }

    private void RemoveItem(RadioTrackItem item)
    {
        if (IsBusy) return;
        string? file = item.Model.FileName;
        if (!string.IsNullOrEmpty(file))
        {
            string path = Path.Combine(RadioCore.StationDir, file);
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                Toast("تعذر حذف الملف: " + ex.Message, ToastKind.Error);
                return;
            }
        }
        Library.Tracks.Remove(item.Model);
        Tracks.Remove(item);
        SaveLibrary();
        RadioCore.SyncStation();
        RefreshStation();
        Toast($"تم حذف: {item.Title}", ToastKind.Info);
    }

    private async Task InstallAsync()
    {
        if (IsBusy) return;
        var cfg = Config;
        LocalizationCore.AutoDetect(cfg, out _, out _, out _);
        var state = RadioCore.GetInstallState(cfg);
        if (!state.VodkaReady && !state.SuspectReady)
        {
            Toast("لم يتم العثور على VODKA أو Suspect — حدد مسار أحدهما من تبويب التعريب", ToastKind.Warn);
            return;
        }

        SetBusy(true, "جارٍ تثبيت الراديو...");
        try
        {
            var logs = new List<string>();
            var targets = await Task.Run(() => RadioCore.InstallMod(cfg, m => logs.Add(m)));
            string where = string.Join(" و ", targets);
            Toast($"تم تثبيت راديو دَليل في: {where}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Toast("فشل تثبيت الراديو: " + ex.Message, ToastKind.Error);
        }
        finally
        {
            SetBusy(false, "");
            RefreshStation();
        }
    }

    private void OpenStationFolder()
    {
        try
        {
            Directory.CreateDirectory(RadioCore.StationDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RadioCore.StationDir) { UseShellExecute = true });
            Toast("تم فتح مجلد المحطة", ToastKind.Info);
        }
        catch (Exception ex)
        {
            Toast("تعذر فتح المجلد: " + ex.Message, ToastKind.Error);
        }
    }
}
