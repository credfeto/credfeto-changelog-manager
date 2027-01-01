using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Constants;
using Credfeto.ChangeLog.Extensions;
using Credfeto.ChangeLog.Helpers;
using Credfeto.ChangeLog.Models;
using ZLinq;

namespace Credfeto.ChangeLog.Services;

public sealed class ChangeLogLinter : IChangeLogLinter
{
    private readonly IChangeLogStorage _storage;

    public ChangeLogLinter(IChangeLogStorage storage)
    {
        this._storage = storage;
    }

    public async ValueTask<IReadOnlyList<LintError>> LintAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument document = await this._storage.LoadAsync(
            changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );

        return Lint(document: document, language: language);
    }

    public static IReadOnlyList<LintError> Lint(ChangeLogDocument document, ChangeLogLanguage language)
    {
        List<LintError> errors = [];
        CheckUnreleased(document: document, errors: errors, language: language);
        CheckVersionHeaders(releases: document.Releases, errors: errors);
        CheckReleaseDates(releases: document.Releases, errors: errors, language: language);
        CheckBlankLinesBeforeReleaseHeadings(releases: document.Releases, errors: errors);
        CheckEntries(document: document, errors: errors);
        return errors;
    }

    // Applies to every section, released or not: --fix never shortens an entry, since rewording
    // one needs a human or an agent, so an over-long entry keeps failing until it is reworded.
    // --fix does replace a prohibited character that has a plain ASCII equivalent, but leaves an
    // invisible or bidi character for a person to remove, so that one keeps failing too.
    private static void CheckEntries(ChangeLogDocument document, List<LintError> errors)
    {
        if (document.Unreleased is not null)
        {
            CheckSectionEntries(sections: document.Unreleased.Sections, errors: errors);
        }

        foreach (ChangeLogRelease release in document.Releases)
        {
            CheckSectionEntries(sections: release.Sections, errors: errors);
        }
    }

    private static void CheckSectionEntries(in ImmutableArray<ChangeLogSection> sections, List<LintError> errors)
    {
        foreach (ChangeLogSection section in sections)
        {
            CheckEntries(section: section, errors: errors);
        }
    }

    // A section's entries are every line after its heading, blank ones included, so an entry's
    // line number follows from its index.
    private static void CheckEntries(ChangeLogSection section, List<LintError> errors)
    {
        for (int i = 0; i < section.Entries.Length; i++)
        {
            string entry = section.Entries[i];
            int lineNumber = section.LineNumber + 1 + i;
            int length = EntryLength.OfLine(entry);

            if (EntryLength.IsTooLong(length))
            {
                errors.Add(EntryTooLongError(lineNumber: lineNumber, section: section, length: length));
            }

            foreach (ProhibitedCharacterOccurrence occurrence in ProhibitedCharacters.Find(entry))
            {
                errors.Add(ProhibitedCharacterError(lineNumber: lineNumber, section: section, occurrence: occurrence));
            }
        }
    }

    private static LintError ProhibitedCharacterError(
        int lineNumber,
        ChangeLogSection section,
        ProhibitedCharacterOccurrence occurrence
    )
    {
        return new(
            LineNumber: lineNumber,
            Message: $"Entry in '### {section.Name}' contains {ProhibitedCharacters.Describe(occurrence)}"
        );
    }

    private static LintError EntryTooLongError(int lineNumber, ChangeLogSection section, int length)
    {
        return new(
            LineNumber: lineNumber,
            Message: string.Create(
                provider: CultureInfo.InvariantCulture,
                $"Entry in '### {section.Name}' is {length} characters long; the limit is {ChangeLogLimits.MaxEntryLength} characters"
            )
        );
    }

    private static void CheckUnreleased(ChangeLogDocument document, List<LintError> errors, ChangeLogLanguage language)
    {
        if (document.Unreleased is null)
        {
            errors.Add(new(LineNumber: 1, Message: $"Missing [{language.UnreleasedSectionName}] section"));
            return;
        }

        CheckUnreleasedSections(unreleased: document.Unreleased, errors: errors, language: language);
    }

    private static void CheckUnreleasedSections(
        ChangeLogUnreleased unreleased,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        CheckPreambleLines(preambleLines: unreleased.PreambleLines, errors: errors, language: language);
        CheckDuplicateSections(sections: unreleased.Sections, errors: errors, language: language);
        CheckUnknownSections(sections: unreleased.Sections, errors: errors, language: language);
        CheckSectionOrderAndPresence(
            sections: unreleased.Sections,
            unreleasedLineNumber: unreleased.LineNumber,
            errors: errors,
            language: language
        );
        CheckBlankLinesAfterHeadings(sections: unreleased.Sections, errors: errors);
        CheckBlankLinesBeforeTrailerComment(unreleased: unreleased, errors: errors);
    }

    // Only applies when the trailer actually starts with an HTML comment (preceded by nothing
    // but blank lines); a trailer with no comment, or with other content before one, is left to
    // whatever else governs that content: this rule owns only the comment's own leading gap.
    private static void CheckBlankLinesBeforeTrailerComment(ChangeLogUnreleased unreleased, List<LintError> errors)
    {
        int blankLineCount = unreleased.TrailingLines.CountBlankLinesBeforeHtmlComment();

        if (ChangeLogBlankLineRules.IsAlreadyOneBlankLineOrNoComment(blankLineCount))
        {
            return;
        }

        int lineNumber = unreleased.TrailingLinesStartLineNumber + blankLineCount;
        LintError error = BlankLineCountError(
            lineNumber: lineNumber,
            blankLineCount: blankLineCount,
            subject: "deployment trailer comment"
        );
        errors.Add(error);
    }

    private static void CheckPreambleLines(
        in ImmutableArray<ChangeLogPreambleLine> preambleLines,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        // Blank lines before the first heading are kept so they round-trip, but they are not content
        foreach (
            ChangeLogPreambleLine preambleLine in preambleLines
                .AsValueEnumerable()
                .Where(p => !string.IsNullOrWhiteSpace(p.Text))
        )
        {
            errors.Add(
                new(
                    LineNumber: preambleLine.LineNumber,
                    Message: $"Unexpected content '{preambleLine.Text}' between [{language.UnreleasedSectionName}] and its first '### ' heading"
                )
            );
        }
    }

    private static void CheckDuplicateSections(
        in ImmutableArray<ChangeLogSection> sections,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        HashSet<string> seen = [with(StringComparer.Ordinal)];

        foreach (ChangeLogSection section in sections.AsValueEnumerable().Where(s => !seen.Add(s.Name)))
        {
            errors.Add(
                new(
                    LineNumber: section.LineNumber,
                    Message: $"Section '### {section.Name}' is duplicated in [{language.UnreleasedSectionName}]"
                )
            );
        }
    }

    private static void CheckUnknownSections(
        in ImmutableArray<ChangeLogSection> sections,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        foreach (
            ChangeLogSection section in sections
                .AsValueEnumerable()
                .Where(s => !language.SectionOrder.AsValueEnumerable().Any(n => n.EqualsOrdinal(s.Name)))
        )
        {
            errors.Add(
                new(
                    LineNumber: section.LineNumber,
                    Message: $"Unknown section '### {section.Name}' in [{language.UnreleasedSectionName}]"
                )
            );
        }
    }

    private static void CheckSectionOrderAndPresence(
        in ImmutableArray<ChangeLogSection> sections,
        int unreleasedLineNumber,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        int lastFoundIndex = -1;

        foreach (string required in language.SectionOrder)
        {
            CheckRequiredSection(
                sections: sections,
                required: required,
                unreleasedLineNumber: unreleasedLineNumber,
                errors: errors,
                language: language,
                lastFoundIndex: ref lastFoundIndex
            );
        }
    }

    private static void CheckRequiredSection(
        in ImmutableArray<ChangeLogSection> sections,
        string required,
        int unreleasedLineNumber,
        List<LintError> errors,
        ChangeLogLanguage language,
        ref int lastFoundIndex
    )
    {
        int pos = FindSectionIndex(sections: sections, name: required);

        if (pos < 0)
        {
            errors.Add(
                new(
                    LineNumber: unreleasedLineNumber,
                    Message: $"Missing required section '### {required}' in [{language.UnreleasedSectionName}]"
                )
            );
        }
        else if (pos < lastFoundIndex)
        {
            errors.Add(
                new(
                    LineNumber: sections[pos].LineNumber,
                    Message: $"Section '### {required}' is out of order in [{language.UnreleasedSectionName}]"
                )
            );
        }
        else
        {
            lastFoundIndex = pos;
        }
    }

    private static int FindSectionIndex(in ImmutableArray<ChangeLogSection> sections, string name)
    {
        for (int i = 0; i < sections.Length; i++)
        {
            if (sections[i].Name.EqualsOrdinal(name))
            {
                return i;
            }
        }

        return -1;
    }

    private static void CheckBlankLinesAfterHeadings(
        in ImmutableArray<ChangeLogSection> sections,
        List<LintError> errors
    )
    {
        foreach (ChangeLogSection section in sections.AsValueEnumerable().Where(HasLeadingBlank))
        {
            errors.Add(new(LineNumber: section.LineNumber, Message: $"Blank line after heading '### {section.Name}'"));
        }
    }

    private static bool HasLeadingBlank(ChangeLogSection section) =>
        section.Entries.Length > 0
        && string.IsNullOrWhiteSpace(section.Entries[0])
        && section.Entries.AsValueEnumerable().Any(e => !string.IsNullOrWhiteSpace(e));

    private static void CheckVersionHeaders(in ImmutableArray<ChangeLogRelease> releases, List<LintError> errors)
    {
        List<(Version Parsed, int LineNumber, string Original)> valid = [];

        foreach (ChangeLogRelease release in releases)
        {
            CheckReleaseVersion(release: release, valid: valid, errors: errors);
        }

        CheckVersionsDescendingOrder(versions: valid, errors: errors);
    }

    private static void CheckReleaseVersion(
        ChangeLogRelease release,
        List<(Version Parsed, int LineNumber, string Original)> valid,
        List<LintError> errors
    )
    {
        if (!Version.TryParse(input: release.Version, result: out Version? parsed) || parsed.Build < 0)
        {
            errors.Add(
                new(
                    LineNumber: release.LineNumber,
                    Message: $"Invalid version '{release.Version}' - must be a valid semver version"
                )
            );
            return;
        }

        valid.Add((parsed, release.LineNumber, release.Version));
    }

    private static void CheckVersionsDescendingOrder(
        List<(Version Parsed, int LineNumber, string Original)> versions,
        List<LintError> errors
    )
    {
        for (int i = 1; i < versions.Count; i++)
        {
            if (versions[i].Parsed >= versions[i - 1].Parsed)
            {
                errors.Add(
                    new(
                        LineNumber: versions[i].LineNumber,
                        Message: $"Version '{versions[i].Original}' is not in descending order"
                    )
                );
            }
        }
    }

    private static void CheckBlankLinesBeforeReleaseHeadings(
        in ImmutableArray<ChangeLogRelease> releases,
        List<LintError> errors
    )
    {
        foreach (ChangeLogRelease release in releases.AsValueEnumerable().Where(r => r.BlankLinesBeforeHeading != 1))
        {
            errors.Add(
                BlankLineCountError(
                    lineNumber: release.LineNumber,
                    blankLineCount: release.BlankLinesBeforeHeading,
                    subject: $"release heading '## [{release.Version}]'"
                )
            );
        }
    }

    // blankLineCount must already be known to be wrong (never 1, and never the -1 "not
    // applicable" sentinel some callers use): callers filter those cases out first, since what
    // counts as "not applicable" differs per subject (there is no release-heading equivalent of
    // "no HTML comment present").
    private static LintError BlankLineCountError(int lineNumber, int blankLineCount, string subject)
    {
        string detail = blankLineCount == 0 ? "Missing" : "Extra";
        return new(
            LineNumber: lineNumber,
            Message: $"{detail} blank line(s) before {subject}; expected exactly one blank line"
        );
    }

    private static void CheckReleaseDates(
        in ImmutableArray<ChangeLogRelease> releases,
        List<LintError> errors,
        ChangeLogLanguage language
    )
    {
        foreach (ChangeLogRelease release in releases.AsValueEnumerable())
        {
            CheckReleaseDate(release: release, language: language, errors: errors);
        }
    }

    private const string ProjectCreatedDate = "Project created";

    private static void CheckReleaseDate(ChangeLogRelease release, ChangeLogLanguage language, List<LintError> errors)
    {
        if (string.IsNullOrWhiteSpace(release.Date))
        {
            return;
        }

        if (release.Date.EqualsOrdinal(ChangeLogRelease.PendingDate) || release.Date.EqualsOrdinal(ProjectCreatedDate))
        {
            return;
        }

        if (
            DateTime.TryParseExact(
                release.Date,
                language.DateFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _
            )
        )
        {
            return;
        }

        errors.Add(
            new(
                LineNumber: release.LineNumber,
                Message: $"Release date '{release.Date}' for version '{release.Version}' is not in the expected format '{language.DateFormat}'"
            )
        );
    }
}
