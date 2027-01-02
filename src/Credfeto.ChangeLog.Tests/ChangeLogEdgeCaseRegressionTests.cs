using System.Collections.Immutable;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Services;
using Credfeto.ChangeLog.Tests.TestHelpers;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Tests;

public sealed class ChangeLogEdgeCaseRegressionTests : TestBase
{
    [Fact]
    public async Task EnsureUnreleasedSectionsMovingABlankEndedSectionLastIsIdempotentAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Notes
            - n

            ### Added
            - a

            ## [1.0.0] - 2024-01-01
            ### Added
            - First
            """;

        const string expected = """
            # Changelog
            ## [Unreleased]
            ### Security
            ### Added
            - a
            ### Fixed
            ### Changed
            ### Deprecated
            ### Removed
            ### Deployment Changes
            ### Notes
            - n

            ## [1.0.0] - 2024-01-01
            ### Added
            - First
            """;

        string once = await EnsureUnreleasedSectionsAndSerialiseAsync(changeLog);
        string twice = await EnsureUnreleasedSectionsAndSerialiseAsync(once);

        Assert.Equal(expected: expected.ToLocalEndLine(), actual: once);
        Assert.Equal(expected: once, actual: twice);
    }

    [Fact]
    public async Task EnsureUnreleasedSectionsWithNoSectionsToOrderLeavesTheUnreleasedTrailerAloneAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]

            ## [1.0.0] - 2024-01-01
            ### Added
            - First
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogLanguage noSections = ChangeLogTestHelper.EnglishLanguage with { SectionOrder = [] };

        ChangeLogDocument ensured = ChangeLogUpdater.EnsureUnreleasedSections(document: document, language: noSections);

        ChangeLogUnreleased original = Assert.IsType<ChangeLogUnreleased>(document.Unreleased);
        ChangeLogUnreleased unreleased = Assert.IsType<ChangeLogUnreleased>(ensured.Unreleased);
        Assert.Empty(unreleased.Sections);
        Assert.Equal(
            expected: original.TrailingLines,
            actual: unreleased.TrailingLines,
            comparer: System.StringComparer.Ordinal
        );
        Assert.Equal(expected: original.TrailingLinesStartLineNumber, actual: unreleased.TrailingLinesStartLineNumber);
        Assert.Equal(expected: changeLog.ToLocalEndLine(), actual: await ChangeLogTestHelper.SerialiseAsync(ensured));
    }

    [Fact]
    public async Task RemoveEntryDoesNotRemoveEntriesThatOnlyStartWithTheMessageAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Added
            - Remove Me too
            - Remove Me
            - Remove Meanwhile
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument updated = ChangeLogUpdater.RemoveEntry(
            document: document,
            type: "Added",
            message: "Remove Me"
        );

        ChangeLogSection added = Assert.Single(updated.Unreleased?.Sections ?? []);
        Assert.Equal(expected: ["- Remove Me too", "- Remove Meanwhile"], actual: added.Entries);
    }

    [Fact]
    public async Task AddEntryMergesDuplicateSectionsIntoTheFirstAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Added
            - a
            ### Fixed
            - f
            ### Added
            - b
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument updated = ChangeLogUpdater.AddEntry(document: document, type: "Added", message: "c");

        Assert.Collection(
            updated.Unreleased?.Sections ?? [],
            added =>
            {
                Assert.Equal(expected: "Added", actual: added.Name);
                Assert.Equal(expected: ["- a", "- b", "- c"], actual: added.Entries);
            },
            fixedSection =>
            {
                Assert.Equal(expected: "Fixed", actual: fixedSection.Name);
                Assert.Equal(expected: ["- f"], actual: fixedSection.Entries);
            }
        );
    }

    [Fact]
    public async Task RemoveEntryFromDuplicateSectionsKeepsTheOtherEntriesOnceAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Added
            - a
            ### Added
            - b
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument updated = ChangeLogUpdater.RemoveEntry(document: document, type: "Added", message: "b");

        ChangeLogSection added = Assert.Single(updated.Unreleased?.Sections ?? []);
        Assert.Equal(expected: ["- a"], actual: added.Entries);
    }

    [Fact]
    public async Task RemoveEntryFindsAndReplacesSectionsWhateverTheirCaseAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Added
            - a
            ### added
            - b
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument updated = ChangeLogUpdater.RemoveEntry(document: document, type: "ADDED", message: "a");

        ChangeLogSection added = Assert.Single(updated.Unreleased?.Sections ?? []);
        Assert.Equal(expected: "Added", actual: added.Name);
        Assert.Equal(expected: ["- b"], actual: added.Entries);
    }

    [Fact]
    public void OrderSectionsKeepsTheEntriesOfEveryDuplicateUnknownSection()
    {
        ImmutableArray<ChangeLogSection> sections =
        [
            new(Name: "Notes", LineNumber: 1, Entries: ["- x"]),
            new(Name: "notes", LineNumber: 3, Entries: ["- y"]),
            new(Name: "Notes", LineNumber: 5, Entries: ["- z"]),
        ];

        ImmutableArray<ChangeLogSection> ordered = ChangeLogSerialiser.OrderSections(
            sections: sections,
            sectionOrder: ChangeLogTestHelper.EnglishLanguage.SectionOrder
        );

        Assert.Equal(expected: ChangeLogTestHelper.EnglishLanguage.SectionOrder.Length + 1, actual: ordered.Length);
        ChangeLogSection notes = ordered[^1];
        Assert.Equal(expected: "Notes", actual: notes.Name);
        Assert.Equal(expected: ["- x", "- y", "- z"], actual: notes.Entries);
    }

    [Fact]
    public void OrderSectionsMergesKnownSectionsWhateverTheirCaseUsingTheLanguageName()
    {
        ImmutableArray<ChangeLogSection> sections =
        [
            new(Name: "added", LineNumber: 1, Entries: ["- x"]),
            new(Name: "Added", LineNumber: 3, Entries: ["- y"]),
        ];

        ImmutableArray<ChangeLogSection> ordered = ChangeLogSerialiser.OrderSections(
            sections: sections,
            sectionOrder: ChangeLogTestHelper.EnglishLanguage.SectionOrder
        );

        Assert.Equal(expected: ChangeLogTestHelper.EnglishLanguage.SectionOrder.Length, actual: ordered.Length);
        ChangeLogSection added = ordered[1];
        Assert.Equal(expected: "Added", actual: added.Name);
        Assert.Equal(expected: ["- x", "- y"], actual: added.Entries);
    }

    [Theory]
    [InlineData("###")]
    [InlineData("### ")]
    public static async Task BareHeadingBeforeFirstReleaseIsNotAttachedToThatReleaseAsync(string bareHeading)
    {
        string changeLog =
            "# Changelog\n## [Unreleased]\n### Added\n- a\n"
            + bareHeading
            + "\n\n## [1.0.0] - 2024-01-01\n### Fixed\n- First";

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);

        ChangeLogRelease release = Assert.Single(document.Releases);
        ChangeLogSection releaseSection = Assert.Single(release.Sections);
        Assert.Equal(expected: "Fixed", actual: releaseSection.Name);
        Assert.Equal(expected: ["- First"], actual: releaseSection.Entries);

        ChangeLogPreambleLine preambleLine = Assert.Single(document.Unreleased?.PreambleLines ?? []);
        Assert.Equal(expected: 5, actual: preambleLine.LineNumber);
        Assert.Equal(expected: "###", actual: preambleLine.Text.TrimEnd());

        ChangeLogSection added = Assert.Single(document.Unreleased?.Sections ?? []);
        Assert.Equal(expected: ["- a"], actual: added.Entries);
    }

    [Fact]
    public async Task BareHeadingIsNotMovedIntoACreatedReleaseAsync()
    {
        const string changeLog = """
            # Changelog
            ## [Unreleased]
            ### Added
            - a
            ###

            ## [1.0.0] - 2024-01-01
            ### Fixed
            - First
            """;

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument released = ChangeLogUpdater.CreateRelease(
            document: document,
            version: "1.1.0",
            date: "2024-02-02"
        );
        string serialised = await ChangeLogTestHelper.SerialiseAsync(released);
        ChangeLogDocument reparsed = await ChangeLogTestHelper.ParseAsync(serialised);

        ChangeLogRelease newRelease = reparsed.Releases[0];
        Assert.Equal(expected: "1.1.0", actual: newRelease.Version);
        ChangeLogSection added = Assert.Single(newRelease.Sections);
        Assert.Equal(expected: "Added", actual: added.Name);
        Assert.Equal(expected: ["- a"], actual: added.Entries);
        ChangeLogPreambleLine preambleLine = Assert.Single(reparsed.Unreleased?.PreambleLines ?? []);
        Assert.Equal(expected: "###", actual: preambleLine.Text);
    }

    [Fact]
    public async Task NewLineFollowedByCarriageReturnIsTwoLineBreaksAsync()
    {
        const string changeLog = "# Changelog\n\r## [Unreleased]\n### Added\n- a";

        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);

        Assert.Equal(expected: ["# Changelog", ""], actual: document.HeaderLines);
        Assert.Equal(expected: 3, actual: document.Unreleased?.LineNumber);
    }

    private static async Task<string> EnsureUnreleasedSectionsAndSerialiseAsync(string changeLog)
    {
        ChangeLogDocument document = await ChangeLogTestHelper.ParseAsync(changeLog);
        ChangeLogDocument ensured = ChangeLogUpdater.EnsureUnreleasedSections(
            document: document,
            language: ChangeLogTestHelper.EnglishLanguage
        );

        return await ChangeLogTestHelper.SerialiseAsync(ensured);
    }
}
