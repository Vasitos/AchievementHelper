using System.Globalization;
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

    public string ApiName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string DisplayNameEnglish { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool IsHidden { get; init; }
    public bool IsUnlocked { get; init; }
    public DateTimeOffset? UnlockTime { get; init; }
    public double? GlobalUnlockPercent { get; set; }
    public string IconUrl { get; init; } = string.Empty;
    public string IconGrayUrl { get; init; } = string.Empty;

    public string EffectiveIconUrl => IsUnlocked
        ? (string.IsNullOrWhiteSpace(IconUrl) ? IconGrayUrl : IconUrl)
        : (string.IsNullOrWhiteSpace(IconGrayUrl) ? IconUrl : IconGrayUrl);

    public string EffectiveDescription =>
        !string.IsNullOrWhiteSpace(Description)
            ? Description
            : (IsHidden
                ? "Logro secreto (consulta la guía a la derecha para descubrir cómo desbloquearlo)."
                : "Sin descripción disponible en Steam.");

    public bool HasDifferentEnglishName =>
        !string.IsNullOrWhiteSpace(DisplayNameEnglish) &&
        !string.Equals(DisplayName.Trim(), DisplayNameEnglish.Trim(), StringComparison.OrdinalIgnoreCase);

    public string RarityLabel => GlobalUnlockPercent.HasValue
        ? $"{GlobalUnlockPercent.Value.ToString("0.0", CultureInfo.InvariantCulture)}% de jugadores"
        : "Sin datos globales";

    public bool IsRare => GlobalUnlockPercent is < 10.0;

    public string UnlockDateFormatted => UnlockTime.HasValue
        ? $"Desbloqueado el {UnlockTime.Value.ToLocalTime():dd/MM/yyyy HH:mm}"
        : (IsUnlocked ? "Desbloqueado" : "Pendiente");

    public string StatusBadgeText => IsUnlocked ? "DESBLOQUEADO" : "FALTANTE";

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
