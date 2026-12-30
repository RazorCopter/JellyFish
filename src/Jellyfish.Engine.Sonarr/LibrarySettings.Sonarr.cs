using System;
using System.Collections.Generic;
using System.Linq;
using DryIoc;
using FluentValidation;
using Jellyfish.Contracts;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Languages;
using NzbDrone.Core.MediaFiles;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Organizer;
using NzbDrone.Core.Profiles.Qualities;
using NzbDrone.Core.Qualities;
using NzbDrone.Core.Tv;
using NzbDrone.Core.Tv.Events;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;

namespace Jellyfish.Engine;

/// <summary>What only series have: each profile holds the sizes of its qualities. There is no language in a profile.</summary>
internal sealed partial class LibrarySettings
{
    public IReadOnlyList<JellyfishTitleProfile> GetTitleProfiles()
        => container.Resolve<ISeriesService>().GetAllSeries()
            .Select(s => new JellyfishTitleProfile(s.Id, s.TvdbId, s.Title, s.Year, s.QualityProfileId))
            .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public int SetTitleProfile(int profileId, IReadOnlyCollection<int> titleIds) => Guard(() =>
    {
        // Only this column: the service would also move files or write tags.
        var profile = Profiles.Get(profileId);
        var series = container.Resolve<ISeriesService>().GetSeries(titleIds).Where(s => s.QualityProfileId != profile.Id).ToList();
        series.ForEach(s => (s.QualityProfileId, s.QualityProfile) = (profile.Id, profile));
        container.Resolve<ISeriesRepository>().SetFields(series, s => s.QualityProfileId);
        container.Resolve<IEventAggregator>().PublishEvent(new SeriesBulkEditedEvent(series));
        return series.Count;
    });

    private static List<Language> ProfileLanguages() => [];

    private static void SetLanguage(QualityProfile profile, int? language)
    {
    }

    private static void SetSizes(QualityProfileQualityItem item, JellyfishSizes sizes)
        => (item.MinSize, item.PreferredSize, item.MaxSize) = (sizes.Min, sizes.Preferred, sizes.Max);

    private static void CheckProfile(QualityProfileResource profile)
    {
        // The rule of the engine for these sizes compares the minimum with itself: the one of the definitions is right.
        foreach (var item in profile.Items.SelectMany(i => i.Quality is null ? i.Items : [i]))
        {
            Check(new QualityDefinitionResourceValidator().Validate(new QualityDefinitionResource { MinSize = item.MinSize, PreferredSize = item.PreferredSize, MaxSize = item.MaxSize }), item.Quality.Name);
        }
    }

    private List<SizedDefinition> ReadDefinitions()
    {
        var sizes = Profiles.All().SelectMany(p => p.Items).SelectMany(i => i.Quality is null ? i.Items : [i])
            .ToLookup(i => i.Quality.Id, i => (i.MinSize, i.PreferredSize, i.MaxSize));
        return Definitions.All().ConvertAll(d =>
        {
            var used = sizes[d.Quality.Id].Distinct().ToList();
            var (min, preferred, max) = used.Count == 1 ? used[0] : (null, null, null);
            return new SizedDefinition { Id = d.Id, Quality = d.Quality, Title = d.Title, Weight = d.Weight, MinSize = min, PreferredSize = preferred, MaxSize = max, SizesDiffer = used.Count > 1 };
        });
    }

    private void Store(List<QualityDefinition> changed, List<QualityDefinition> sized)
    {
        Definitions.UpdateMany(changed);
        if (sized.Count > 0)
        {
            Profiles.UpdateAllSizeLimits(sized.Select(d => new QualityProfileSizeLimit(d)).ToArray());
        }
    }

    private void Check(NamingConfigResource naming)
    {
        // As NamingConfigController.
        var rules = new InlineValidator<NamingConfigResource>();
        rules.RuleFor(c => c.MultiEpisodeStyle).InclusiveBetween(0, 5);
        rules.RuleFor(c => c.ColonReplacementFormat).InclusiveBetween(0, 5);
        rules.RuleFor(c => c.StandardEpisodeFormat).ValidEpisodeFormat();
        rules.RuleFor(c => c.DailyEpisodeFormat).ValidDailyEpisodeFormat();
        rules.RuleFor(c => c.AnimeEpisodeFormat).ValidAnimeEpisodeFormat();
        rules.RuleFor(c => c.SeriesFolderFormat).ValidSeriesFolderFormat();
        rules.RuleFor(c => c.SeasonFolderFormat).ValidSeasonFolderFormat();
        rules.RuleFor(c => c.SpecialsFolderFormat).ValidSpecialsFolderFormat();
        rules.RuleFor(c => c.CustomColonReplacementFormat).ValidCustomColonReplacement().When(c => c.ColonReplacementFormat == (int)ColonReplacementFormat.Custom);
        Check(rules.Validate(naming));

        var model = naming.ToModel();
        var samples = container.Resolve<IFilenameSampleService>();
        var names = container.Resolve<IFilenameValidationService>();
        var failures = new[]
        {
            names.ValidateStandardFilename(samples.GetStandardSample(model)),
            names.ValidateStandardFilename(samples.GetMultiEpisodeSample(model)),
            names.ValidateDailyFilename(samples.GetDailySample(model)),
            names.ValidateAnimeFilename(samples.GetAnimeSample(model)),
            names.ValidateAnimeFilename(samples.GetAnimeMultiEpisodeSample(model))
        }.Where(f => f is not null).DistinctBy(f => f.PropertyName).ToList();
        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }
    }

    private object Sample(NamingConfig naming)
    {
        var samples = container.Resolve<IFilenameSampleService>();
        return new
        {
            File = samples.GetStandardSample(naming).FileName,
            Multi = samples.GetMultiEpisodeSample(naming).FileName,
            Daily = samples.GetDailySample(naming).FileName,
            Anime = samples.GetAnimeSample(naming).FileName,
            Folder = samples.GetSeriesFolderSample(naming),
            Season = samples.GetSeasonFolderSample(naming),
            Specials = samples.GetSpecialsFolderSample(naming)
        };
    }

    private void Check(MediaManagementConfigResource files, bool mayWrite)
    {
        // As MediaManagementConfigController.
        var rules = new InlineValidator<MediaManagementConfigResource>();
        rules.RuleFor(c => c.RecycleBinCleanupDays).GreaterThanOrEqualTo(0);
        rules.RuleFor(c => c.ChmodFolder).SetValidator(container.Resolve<FolderChmodValidator>()).When(c => !string.IsNullOrEmpty(c.ChmodFolder) && (OsInfo.IsLinux || OsInfo.IsOsx));
        rules.RuleFor(c => c.MinimumFreeSpaceWhenImporting).GreaterThanOrEqualTo(100);
        rules.RuleFor(c => c.SeasonPackUpgradeThreshold).InclusiveBetween(0, 100);
        rules.RuleFor(c => c.DownloadPropersAndRepacks).IsInEnum();
        rules.RuleFor(c => c.FileDate).IsInEnum();
        rules.RuleFor(c => c.RescanAfterRefresh).IsInEnum();
        rules.RuleFor(c => c.EpisodeTitleRequired).IsInEnum();
        rules.RuleFor(c => c.SeasonPackUpgrade).IsInEnum();
        rules.RuleFor(c => c.UserRejectedExtensions).Custom((extensions, context) =>
        {
            var known = (extensions ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e => "." + e.Trim(' ', '.'))
                .Where(e => FileExtensions.ArchiveExtensions.Contains(e) || MediaFileExtensions.Extensions.Contains(e)).ToList();
            if (known.Count > 0)
            {
                context.AddFailure($"Rejected extensions may not include valid archive or media file extensions: {string.Join(", ", known)}");
            }
        });
        rules.RuleFor(c => c.RecycleBin).IsValidPath()
            .SetValidator(container.Resolve<RootFolderValidator>())
            .SetValidator(container.Resolve<PathExistsValidator>())
            .SetValidator(container.Resolve<RootFolderAncestorValidator>())
            .SetValidator(container.Resolve<StartupFolderValidator>())
            .SetValidator(container.Resolve<SystemFolderValidator>())
            .SetValidator(container.Resolve<SeriesPathValidator>())
            .When(c => !string.IsNullOrWhiteSpace(c.RecycleBin));
        rules.RuleFor(c => c.RecycleBin).SetValidator(container.Resolve<FolderWritableValidator>()).When(c => mayWrite && !string.IsNullOrWhiteSpace(c.RecycleBin));
        Check(rules.Validate(files));
    }
}
