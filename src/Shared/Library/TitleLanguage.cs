using System.Linq;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Parser;

namespace Jellyfish.Engine;

/// <summary>The language in which titles and plots are shown (docs/decisioni/0006).</summary>
internal static class TitleLanguage
{
    /// <summary>Null when the engine does not know the language: the titles stay as they are.</summary>
    public static Language Find(string code)
        => string.IsNullOrWhiteSpace(code) ? null : IsoLanguages.Find(code)?.Language;

    public static string First(params string[] texts) => texts.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
}
