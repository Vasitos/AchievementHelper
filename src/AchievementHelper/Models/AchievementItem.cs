using System.Globalization;
using AchievementHelper.Localization;
using AchievementHelper.ViewModels;

namespace AchievementHelper.Models;

/// <summary>
/// Represents a single Steam achievement, its unlock state, global rarity, and loaded mini-guide.
/// </summary>
public sealed class AchievementItem : ObservableObject
{
    private AchievementGuide? _guide;
    private bool _isLoadingGuide;
    private string? _guideError;
    private bool _isPinned;
    private string _userTag = string.Empty;
    private bool? _friendUnlocked;
    private bool _isDlc;
    private string _dlcName = string.Empty;
    private bool? _isDlcOwned;

    public string ApiName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DisplayNameEnglish { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsHidden { get; init; }
    public bool IsUnlocked { get; init; }
    public DateTimeOffset? UnlockTime { get; init; }
    public double? GlobalUnlockPercent { get; set; }
    public double? ProgressCurrent { get; set; }
    public double? ProgressMax { get; set; }
    public string IconUrl { get; init; } = string.Empty;
    public string IconGrayUrl { get; init; } = string.Empty;

    public string EffectiveIconUrl => IsUnlocked
        ? (string.IsNullOrWhiteSpace(IconUrl) ? IconGrayUrl : IconUrl)
        : (string.IsNullOrWhiteSpace(IconGrayUrl) ? IconUrl : IconGrayUrl);

    public string EffectiveDescription =>
        !string.IsNullOrWhiteSpace(Description)
            ? Description
            : (IsHidden
                ? L.T("Logro secreto (consulta la guía a la derecha para descubrir cómo desbloquearlo).")
                : L.T("Sin descripción disponible en Steam."));

    public bool HasDifferentEnglishName =>
        !string.IsNullOrWhiteSpace(DisplayNameEnglish) &&
        !string.Equals(DisplayName.Trim(), DisplayNameEnglish.Trim(), StringComparison.OrdinalIgnoreCase);

    public string RarityLabel => GlobalUnlockPercent.HasValue
        ? L.T("{0}% de jugadores", GlobalUnlockPercent.Value.ToString("0.0", CultureInfo.InvariantCulture))
        : L.T("Sin datos globales");

    public bool IsRare => GlobalUnlockPercent is < 10.0;

    public string UnlockDateFormatted => UnlockTime.HasValue
        ? L.T("Desbloqueado el {0:dd/MM/yyyy HH:mm}", UnlockTime.Value.ToLocalTime())
        : (IsUnlocked ? L.T("Desbloqueado") : L.T("Pendiente"));

    public bool HasProgress => !IsUnlocked && ProgressCurrent.HasValue && ProgressMax.HasValue && ProgressMax.Value > 0;
    public double ProgressPercent => HasProgress
        ? Math.Clamp(ProgressCurrent!.Value * 100.0 / ProgressMax!.Value, 0.0, 100.0)
        : 0.0;
    public string ProgressLabel => HasProgress
        ? L.T("Progreso: {0} / {1}", ProgressCurrent!.Value.ToString("0.##", CultureInfo.InvariantCulture), ProgressMax!.Value.ToString("0.##", CultureInfo.InvariantCulture))
        : string.Empty;

    public bool IsPinned
    {
        get => _isPinned;
        set => SetProperty(ref _isPinned, value);
    }

    public string UserTag
    {
        get => _userTag;
        set
        {
            if (SetProperty(ref _userTag, value))
            {
                OnPropertyChanged(nameof(HasUserTag));
                OnPropertyChanged(nameof(ShowDlcBadge));
            }
        }
    }

    public bool HasUserTag => !string.IsNullOrWhiteSpace(UserTag);

    public bool IsDlc
    {
        get => _isDlc;
        set
        {
            if (SetProperty(ref _isDlc, value))
            {
                OnPropertyChanged(nameof(IsUnownedDlc));
                OnPropertyChanged(nameof(ShowDlcBadge));
            }
        }
    }

    public string DlcName
    {
        get => _dlcName;
        set => SetProperty(ref _dlcName, value);
    }

    /// <summary>Whether the current user owns the DLC this achievement belongs to, or <c>null</c> if unknown.</summary>
    public bool? IsDlcOwned
    {
        get => _isDlcOwned;
        set
        {
            if (SetProperty(ref _isDlcOwned, value))
                OnPropertyChanged(nameof(IsUnownedDlc));
        }
    }

    /// <summary>True when this achievement belongs to a DLC verified as not owned by the user (unlocked achievements are never hidden).</summary>
    public bool IsUnownedDlc => IsDlc && IsDlcOwned == false && !IsUnlocked;

    /// <summary>Shows a compact DLC badge unless the user already assigned the manual "DLC" tag.</summary>
    public bool ShowDlcBadge => IsDlc && !string.Equals(UserTag, "DLC", StringComparison.OrdinalIgnoreCase);

    public bool? FriendUnlocked
    {
        get => _friendUnlocked;
        set
        {
            if (SetProperty(ref _friendUnlocked, value))
            {
                OnPropertyChanged(nameof(HasFriendComparison));
                OnPropertyChanged(nameof(FriendStatusLabel));
            }
        }
    }

    public bool HasFriendComparison => FriendUnlocked.HasValue;
    public string FriendStatusLabel => FriendUnlocked switch
    {
        true => L.T("Amigo: ✔"),
        false => L.T("Amigo: ✘"),
        _ => string.Empty
    };

    public AchievementGuide? Guide
    {
        get => _guide;
        set
        {
            if (SetProperty(ref _guide, value))
                OnPropertyChanged(nameof(HasGuide));
        }
    }

    public bool IsLoadingGuide
    {
        get => _isLoadingGuide;
        set => SetProperty(ref _isLoadingGuide, value);
    }

    public string? GuideError
    {
        get => _guideError;
        set => SetProperty(ref _guideError, value);
    }

    public bool HasGuide => Guide is not null;
}
