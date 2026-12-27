using System.Globalization;
using Avalonia.Data.Converters;

namespace AchievementHelper.Localization;

/// <summary>
/// Texts of the app. Spanish is the source text in the code; <see cref="Translations"/> has the other languages.
/// </summary>
public static class L
{
    public const string Spanish = "es";
    public const string English = "en";
    public const string Japanese = "ja";

    /// <summary>Language in use. Only changes before a window is created, because the views read it once.</summary>
    public static string Language { get; private set; } = Spanish;

    /// <summary>Uses the chosen language, or the one of the system if it is supported, or English.</summary>
    public static void Use(string? chosen, CultureInfo? system = null)
    {
        var code = string.IsNullOrEmpty(chosen) ? (system ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName : chosen;
        Language = code is Spanish or Japanese ? code : English;
    }

    /// <summary>Name of the language in Steam's requests and files.</summary>
    public static string SteamLanguage => Language switch { Spanish => "spanish", Japanese => "japanese", _ => "english" };

    /// <summary>Word used to look for achievement guides in the language of the app.</summary>
    public static string AchievementsSearchWord => Language switch { Spanish => "logros", Japanese => "実績", _ => "achievements" };

    /// <summary>Translates a Spanish text. With arguments, it is a composite format such as "Faltan {0}".</summary>
    public static string T(string spanish, params object?[] args)
    {
        var text = spanish;
        if (Language != Spanish && Translations.All.TryGetValue(spanish, out var translated))
            text = Language == Japanese ? translated.Japanese : translated.English;
        return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
    }
}

/// <summary>Translates a text in a view: <c>Text="{l:T 'Jugar'}"</c>.</summary>
public sealed class TExtension(string text)
{
    public string ProvideValue() => L.T(text);
}

/// <summary>Shows a value that the code keeps in Spanish, such as a filter or a tag, in the language of the app.</summary>
public sealed class TranslateConverter : IValueConverter
{
    public static readonly TranslateConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? L.T(text) : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
