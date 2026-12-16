using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using CsCheck;

namespace Credfeto.ChangeLog.Tests.Properties;

internal static class ChangeLogGenerators
{
    private const int MAX_RELEASES = 5;

    // Every separator the parser splits on, plus "\r\r" which it reads as two line breaks; sorted by length, then ordinal
    private static readonly string[] LineEndings = ["\n", "\r", "\n\r", "\r\n", "\r\r"];

    // The English section order, then names the language does not know about
    private static readonly string[] UnreleasedSectionNames =
    [
        "Security",
        "Added",
        "Fixed",
        "Changed",
        "Deprecated",
        "Removed",
        "Deployment Changes",
        "Notes",
        "Misc",
    ];

    // The English section order, which the serialiser keeps for released sections
    private static readonly string[] ReleaseSectionNames =
    [
        "Security",
        "Added",
        "Fixed",
        "Changed",
        "Deprecated",
        "Removed",
        "Deployment Changes",
    ];

    // Characters that make up changelog structure, so random text often forms headings, links and comments
    private const string SINGLE_LINE_STRUCTURAL_CHARACTERS = "\t !#-.0123456789:<>?ADUY[]abcdelnrs";
    private const string STRUCTURAL_CHARACTERS = "\n\r" + SINGLE_LINE_STRUCTURAL_CHARACTERS;

    public static Gen<string> LineEnding { get; } = Gen.OneOf<string>(LineEndings);

    public static Gen<string> RandomText { get; } = Gen.String[Gen.Char, 0, 400];

    public static Gen<string> StructuralText { get; } = Gen.String[Gen.Char[STRUCTURAL_CHARACTERS], 0, 400];

    private static Gen<string> Word { get; } = Gen.String[Gen.Char.AlphaNumeric, 1, 8];

    private static Gen<string> Entry { get; } =
        Gen.String[Gen.Char['a', 'y'], 1, 8]
            .Array[1, 6]
            .Select(words => "- " + string.Join(separator: ' ', value: words));

    private static Gen<string> VersionText { get; } =
        Gen.Select(Gen.Int[0, 9], Gen.Int[0, 20], Gen.Int[0, 50], FormatVersion);

    private static Gen<string> IsoDate { get; } =
        Gen.Select(Gen.Int[2000, 2030], Gen.Int[1, 12], Gen.Int[1, 28], (year, month, day) =>
            string.Create(CultureInfo.InvariantCulture, $"{year:D4}-{month:D2}-{day:D2}")
        );

    private static Gen<string> ReleaseDate { get; } =
        Gen.OneOf<string>(Gen.Const(string.Empty), Gen.Const("TBD"), IsoDate);

    private static Gen<string> ShapedLine { get; } = BuildShapedLine();

    public static Gen<string> ShapedText { get; } =
        Gen.Select(ShapedLine, LineEnding, (line, ending) => line + ending)
            .Array[0, 60]
            .Select(parts => string.Concat(parts));

    public static Gen<string> ArbitraryText { get; } = Gen.OneOf<string>(RandomText, StructuralText, ShapedText);

    public static Gen<CanonicalChangeLog> Canonical { get; } = BuildCanonical();

    // A canonical changelog written with a randomly chosen line ending after every line
    public static Gen<(CanonicalChangeLog Model, string Text)> CanonicalWithMixedLineEndings { get; } =
        Canonical.SelectMany(model =>
        {
            IReadOnlyList<string> lines = CanonicalChangeLogRenderer.ToLines(model);

            return LineEnding
                .Array[lines.Count - 1]
                .Select(endings => (model, CanonicalChangeLogRenderer.Render(lines: lines, endings: endings)));
        });

    // A canonical changelog written with one consistent line ending, exactly as the library would save it
    public static Gen<(CanonicalChangeLog Model, string Text)> CanonicalWithConsistentLineEndings { get; } =
        Gen.Select(Canonical, Gen.OneOf<string>("\n", "\r\n"), (model, ending) =>
            (model, CanonicalChangeLogRenderer.Render(lines: CanonicalChangeLogRenderer.ToLines(model), ending: ending))
        );

    private static string FormatVersion(int major, int minor, int build)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{major}.{minor}.{build}");
    }

    private static Gen<string> BuildShapedLine()
    {
        Gen<string> heading = Gen.OneOf<string>(Gen.OneOf<string>(UnreleasedSectionNames), Word)
            .Select(name => "### " + name);
        Gen<string> versionOrWord = Gen.OneOf<string>(VersionText, Word);
        Gen<string> dateSuffix = Gen.OneOf<string>(
            Gen.Const(string.Empty),
            ReleaseDate.Select(date => " - " + date),
            Word.Select(word => " " + word)
        );
        Gen<string> yankedSuffix = Gen.OneOf<string>(string.Empty, " [YANKED]", " [yanked]");
        Gen<string> releaseHeader = Gen.Select(versionOrWord, dateSuffix, yankedSuffix, (version, date, yanked) =>
            "## [" + version + "]" + date + yanked
        );
        Gen<string> malformedHeader = Word.Select(word => "## [" + word);
        Gen<string> comparisonLink = VersionText.Select(version => "[" + version + "]: https://example.com/" + version);
        Gen<string> fixedLine = Gen.OneOf<string>(
            string.Empty,
            " ",
            "\t",
            "-->",
            "<!--",
            "<!-- comment -->",
            "# Changelog",
            "## [Unreleased]",
            "### ",
            "- "
        );
        Gen<string> plainText = Gen.String[Gen.Char[SINGLE_LINE_STRUCTURAL_CHARACTERS], 0, 30];

        return Gen.OneOf<string>(fixedLine, heading, Entry, releaseHeader, malformedHeader, comparisonLink, plainText);
    }

    private static Gen<CanonicalChangeLog> BuildCanonical()
    {
        Gen<ImmutableArray<CanonicalSection>> unreleased = Gen.Select(
            Gen.Int[1, UnreleasedSectionNames.Length],
            Gen.Int[0, 1000].Array[UnreleasedSectionNames.Length],
            Entry.Array[0, 3].Array[UnreleasedSectionNames.Length],
            BuildUnreleasedSections
        );

        Gen<CanonicalRelease> releaseDetail = Gen.Select(
            ReleaseDate,
            Gen.Bool,
            Gen.Bool.Array[ReleaseSectionNames.Length],
            Entry.Array[1, 3].Array[ReleaseSectionNames.Length],
            (date, yanked, present, entries) =>
                new CanonicalRelease(
                    Version: string.Empty,
                    Date: date,
                    IsYanked: yanked,
                    Sections: BuildReleaseSections(present: present, entries: entries)
                )
        );

        Gen<(int Major, int Minor, int Build)[]> versions = Gen.Select(
            Gen.Int[0, 9],
            Gen.Int[0, 20],
            Gen.Int[0, 50]
        ).Array[0, MAX_RELEASES];

        return Gen.Select(
            unreleased,
            Gen.Bool,
            versions,
            releaseDetail.Array[MAX_RELEASES],
            Gen.Bool,
            (sections, trailer, releaseVersions, details, links) =>
                new CanonicalChangeLog(
                    Unreleased: sections,
                    HasTrailerComment: trailer,
                    Releases: BuildReleases(versions: releaseVersions, details: details),
                    HasComparisonLinks: links
                )
        );
    }

    private static ImmutableArray<CanonicalSection> BuildUnreleasedSections(
        int count,
        int[] sortKeys,
        string[][] entries
    )
    {
        return
        [
            .. UnreleasedSectionNames
                .Select((name, index) => (Name: name, Key: sortKeys[index], Entries: entries[index]))
                .OrderBy(section => section.Key)
                .Take(count)
                .Select(section => new CanonicalSection(Name: section.Name, Entries: [.. section.Entries])),
        ];
    }

    private static ImmutableArray<CanonicalSection> BuildReleaseSections(bool[] present, string[][] entries)
    {
        return
        [
            .. ReleaseSectionNames
                .Select((name, index) => (Name: name, Present: present[index], Entries: entries[index]))
                .Where(section => section.Present)
                .Select(section => new CanonicalSection(Name: section.Name, Entries: [.. section.Entries])),
        ];
    }

    private static ImmutableArray<CanonicalRelease> BuildReleases(
        (int Major, int Minor, int Build)[] versions,
        CanonicalRelease[] details
    )
    {
        return
        [
            .. versions
                .Distinct()
                .OrderDescending()
                .Select(
                    (version, index) =>
                        details[index] with
                        {
                            Version = FormatVersion(major: version.Major, minor: version.Minor, build: version.Build),
                        }
                ),
        ];
    }
}
