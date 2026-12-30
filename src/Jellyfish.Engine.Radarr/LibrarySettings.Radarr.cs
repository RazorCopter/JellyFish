using System.Collections.Generic;
using System.Linq;
using DryIoc;
using FluentValidation;
using Jellyfish.Contracts;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Languages;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Movies;
using NzbDrone.Core.Movies.Events;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace Jellyfish.Engine;

/// <summary>What only movies have: a language for each profile, and one size for each quality.</summary>
internal sealed partial class LibrarySettings
{
    public IReadOnlyList<JellyfishTitleProfile> GetTitleProfiles()
        => container.Resolve<IMovieService>().GetAllMovies()
            .Select(m => new JellyfishTitleProfile(m.Id, m.TmdbId, m.Title, m.Year, m.QualityProfileId))
            .OrderBy(t => t.Title, System.StringComparer.OrdinalIgnoreCase)
            .ToList();

    public int SetTitleProfile(int profileId, IReadOnlyCollection<int> titleIds) => Guard(() =>
    {
        // Only this column: the service would also move files or write tags.
        var profile = Profiles.Get(profileId);
        var movies = container.Resolve<IMovieService>().GetMovies(titleIds).Where(m => m.QualityProfileId != profile.Id).ToList();
        movies.ForEach(m => (m.QualityProfileId, m.QualityProfile) = (profile.Id, profile));
        container.Resolve<IMovieRepository>().SetFields(movies, m => m.QualityProfileId);
        container.Resolve<IEventAggregator>().PublishEvent(new MoviesBulkEditedEvent(movies));
        return movies.Count;
    });

    private static List<Language> ProfileLanguages() => Language.All;

    private static void SetLanguage(QualityProfile profile, int? language)
        => profile.Language = Language.All.Find(l => l.Id == language) ?? profile.Language;

    // The sizes are in the definitions.
    private static void SetSizes(QualityProfileQualityItem item, JellyfishSizes sizes)
    {
    }

    private static void CheckProfile(QualityProfileResource profile)
    {
        if (Language.All.TrueForAll(l => l.Id != profile.Language?.Id))
        {
            throw Invalid("Language: must be chosen");
        }
    }

    private List<SizedDefinition> ReadDefinitions()
        => Definitions.All()
            .Select(d => new SizedDefinition { Id = d.Id, Quality = d.Quality, Title = d.Title, Weight = d.Weight, MinSize = d.MinSize, PreferredSize = d.PreferredSize, MaxSize = d.MaxSize })
            .ToList();

    // One by one: UpdateMany does not clear the engine's cache.
    private void Store(List<QualityDefinition> changed, List<QualityDefinition> sized) => changed.ForEach(Definitions.Update);

    private void Check(NamingConfigResource naming)
    {
        // As NamingConfigController.
        var rules = new InlineValidator<NamingConfigResource>();
        rules.RuleFor(c => c.StandardMovieFormat).ValidMovieFormat();
        rules.RuleFor(c => c.MovieFolderFormat).ValidMovieFolderFormat();
        rules.RuleFor(c => c.ColonReplacementFormat).IsInEnum();
        Check(rules.Validate(naming));
        if (container.Resolve<IFilenameValidationService>().ValidateMovieFilename(container.Resolve<IFilenameSampleService>().GetMovieSample(naming.ToModel())) is { } failure)
        {
            throw new ValidationException([failure]);
        }
    }

    private object Sample(NamingConfig naming)
    {
        var samples = container.Resolve<IFilenameSampleService>();
        return new { File = samples.GetMovieSample(naming).FileName, Folder = samples.GetMovieFolderSample(naming) };
    }

    private void Check(MediaManagementConfigResource files, bool mayWrite)
    {
        // As MediaManagementConfigController.
        var rules = new InlineValidator<MediaManagementConfigResource>();
        rules.RuleFor(c => c.RecycleBinCleanupDays).GreaterThanOrEqualTo(0);
        rules.RuleFor(c => c.ChmodFolder).SetValidator(container.Resolve<FolderChmodValidator>()).When(c => !string.IsNullOrEmpty(c.ChmodFolder) && (OsInfo.IsLinux || OsInfo.IsOsx));
        rules.RuleFor(c => c.MinimumFreeSpaceWhenImporting).GreaterThanOrEqualTo(100);
        rules.RuleFor(c => c.DownloadPropersAndRepacks).IsInEnum();
        rules.RuleFor(c => c.FileDate).IsInEnum();
        rules.RuleFor(c => c.RescanAfterRefresh).IsInEnum();
        rules.RuleFor(c => c.RecycleBin).IsValidPath()
            .SetValidator(container.Resolve<RootFolderValidator>())
            .SetValidator(container.Resolve<PathExistsValidator>())
            .SetValidator(container.Resolve<RootFolderAncestorValidator>())
            .SetValidator(container.Resolve<StartupFolderValidator>())
            .SetValidator(container.Resolve<SystemFolderValidator>())
            .SetValidator(container.Resolve<MoviePathValidator>())
            .When(c => !string.IsNullOrWhiteSpace(c.RecycleBin));
        rules.RuleFor(c => c.RecycleBin).SetValidator(container.Resolve<FolderWritableValidator>()).When(c => mayWrite && !string.IsNullOrWhiteSpace(c.RecycleBin));
        Check(rules.Validate(files));
    }
}
