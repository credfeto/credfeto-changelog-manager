using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Constants;
using Credfeto.ChangeLog.Exceptions;
using Credfeto.ChangeLog.Extensions;
using Credfeto.ChangeLog.Helpers;
using Credfeto.ChangeLog.Models;
using ZLinq;

namespace Credfeto.ChangeLog.Services;

public sealed class ChangeLogUpdater : IChangeLogUpdater
{
    private readonly IChangeLogParser _parser;
    private readonly IChangeLogStorage _storage;
    private readonly TimeProvider _timeProvider;

    public ChangeLogUpdater(IChangeLogStorage storage, IChangeLogParser parser, TimeProvider timeProvider)
    {
        this._storage = storage;
        this._parser = parser;
        this._timeProvider = timeProvider;
    }

    public async ValueTask CreateEmptyAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument empty = await this._parser.ParseAsync(
            content: TemplateFile.Build(language),
            language: language,
            cancellationToken: cancellationToken
        );
        await this._storage.SaveAsync(
            changeLogFileName,
            document: empty,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    public async Task AddEntryAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        string type,
        string message,
        CancellationToken cancellationToken
    )
    {
        // Checked before the file is loaded (or created), so a rejected entry leaves the file untouched
        EnsureEntryAllowed(message);

        ChangeLogDocument document = await this.LoadOrCreateAsync(
            changeLogFileName: changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );
        ChangeLogDocument updated = AddEntry(document: document, type: type, message: message);
        await this.SaveWithPreambleAsync(
            changeLogFileName: changeLogFileName,
            document: updated,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    public async Task RemoveEntryAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        string type,
        string message,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument document = await this.LoadOrCreateAsync(
            changeLogFileName: changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );
        ChangeLogDocument updated = RemoveEntry(document: document, type: type, message: message);
        await this.SaveWithPreambleAsync(
            changeLogFileName: changeLogFileName,
            document: updated,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    public async Task CreateReleaseAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        string version,
        bool pending,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument document = await this._storage.LoadAsync(
            changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );
        string date = pending ? ChangeLogRelease.PendingDate : this.CurrentDate(language);
        ChangeLogDocument updated = CreateRelease(document: document, version: version, date: date);
        await this.SaveWithPreambleAsync(
            changeLogFileName: changeLogFileName,
            document: updated,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask EnsureUnreleasedSectionsAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument document = await this.LoadOrCreateAsync(
            changeLogFileName: changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );
        ChangeLogDocument updated = EnsureUnreleasedSections(document: document, language: language);
        await this.SaveWithPreambleAsync(
            changeLogFileName: changeLogFileName,
            document: updated,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask SaveWithPreambleAsync(
        string changeLogFileName,
        ChangeLogDocument document,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        ChangeLogDocument withPreamble = ChangeLogFixer.EnsurePreamble(document);
        return this._storage.SaveAsync(
            changeLogFileName,
            document: withPreamble,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    public static ChangeLogDocument AddEntry(ChangeLogDocument document, string type, string message)
    {
        EnsureEntryAllowed(message);

        ChangeLogUnreleased unreleased = RequireUnreleased(document);
        ChangeLogSection section = RequireSection(unreleased: unreleased, type: type);
        string entry = "- " + message;

        if (section.Entries.AsValueEnumerable().Any(e => e.EqualsOrdinal(entry)))
        {
            return document;
        }

        ChangeLogSection updated = InsertEntry(section: section, entry: entry);
        return ReplaceSection(document: document, unreleased: unreleased, updated: updated);
    }

    // Applies the same entry rules as lint, so an entry that is added always passes lint.
    private static void EnsureEntryAllowed(string message)
    {
        int length = EntryLength.OfMessage(message);

        if (EntryLength.IsTooLong(length))
        {
            Throws.EntryTooLong(length);
        }

        ImmutableArray<ProhibitedCharacterOccurrence> prohibited = ProhibitedCharacters.Find(message);

        if (!prohibited.IsEmpty)
        {
            Throws.EntryContainsProhibitedCharacters(ProhibitedCharacters.DescribeAll(prohibited));
        }
    }

    public static ChangeLogDocument RemoveEntry(ChangeLogDocument document, string type, string message)
    {
        ChangeLogUnreleased unreleased = RequireUnreleased(document);
        ChangeLogSection section = RequireSection(unreleased: unreleased, type: type);
        string entry = "- " + message;
        ImmutableArray<string> filtered = [.. section.Entries.AsValueEnumerable().Where(e => !e.EqualsOrdinal(entry))];
        ChangeLogSection updated = section with { Entries = filtered };
        return ReplaceSection(document: document, unreleased: unreleased, updated: updated);
    }

    public static ChangeLogDocument CreateRelease(ChangeLogDocument document, string version, string date)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(date);

        ChangeLogUnreleased unreleased = RequireUnreleased(document);
        ValidateVersionNotExists(releases: document.Releases, version: version);
        ImmutableArray<ChangeLogSection> releaseSections = BuildReleaseSections(unreleased.Sections);

        if (releaseSections.IsEmpty)
        {
            throw new EmptyChangeLogException("No changes for the release");
        }

        ChangeLogRelease newRelease = new(Version: version, Date: date, LineNumber: 0, Sections: releaseSections);
        ImmutableArray<ChangeLogRelease> releases = PrependRelease(newRelease: newRelease, existing: document.Releases);
        ChangeLogUnreleased cleared = ClearUnreleasedEntries(unreleased);
        return document with { Unreleased = cleared, Releases = releases };
    }

    // The release previously at index 0 is now preceded by newRelease instead of [Unreleased], so
    // its BlankLinesBeforeHeading (describing its old boundary) is stale; every release-to-release
    // boundary always serialises to exactly one blank line (see ChangeLogSerialiser.SerialiseRelease),
    // so that is the correct value once it is displaced.
    private static ImmutableArray<ChangeLogRelease> PrependRelease(
        ChangeLogRelease newRelease,
        in ImmutableArray<ChangeLogRelease> existing
    )
    {
        if (existing.IsEmpty)
        {
            return [newRelease];
        }

        ChangeLogRelease displaced = existing[0] with { BlankLinesBeforeHeading = 1 };
        return [newRelease, displaced, .. existing[1..]];
    }

    public static ChangeLogDocument EnsureUnreleasedSections(ChangeLogDocument document, ChangeLogLanguage language)
    {
        ChangeLogUnreleased unreleased = RequireUnreleased(document);
        ImmutableArray<ChangeLogSection> ordered = ChangeLogSerialiser.OrderSections(
            sections: unreleased.Sections,
            sectionOrder: language.SectionOrder
        );
        ChangeLogUnreleased reordered = MoveTrailingBlanksOfLastSectionToTrailer(
            unreleased with
            {
                Sections = ordered,
            }
        );
        return document with { Unreleased = reordered };
    }

    // The parser keeps the gap after the last section in the trailer, which is the only gap the serialiser
    // normalises before a release; reordering can make a section whose entries end in blank lines the last one.
    private static ChangeLogUnreleased MoveTrailingBlanksOfLastSectionToTrailer(ChangeLogUnreleased unreleased)
    {
        if (unreleased.Sections.IsEmpty)
        {
            return unreleased;
        }

        int lastIndex = unreleased.Sections.Length - 1;
        ChangeLogSection last = unreleased.Sections[lastIndex];
        int blanks = last.Entries.CountTrailingBlankLines();

        if (blanks == 0)
        {
            return unreleased;
        }

        int end = last.Entries.Length - blanks;
        return unreleased with
        {
            Sections = unreleased.Sections.SetItem(index: lastIndex, last with { Entries = last.Entries[..end] }),
            TrailingLines = [.. last.Entries[end..], .. unreleased.TrailingLines],
            TrailingLinesStartLineNumber = unreleased.TrailingLinesStartLineNumber - blanks,
        };
    }

    private async ValueTask<ChangeLogDocument> LoadOrCreateAsync(
        string changeLogFileName,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        if (!File.Exists(changeLogFileName))
        {
            await this.CreateEmptyAsync(changeLogFileName, language: language, cancellationToken: cancellationToken);
        }

        return await this._storage.LoadAsync(
            changeLogFileName,
            language: language,
            cancellationToken: cancellationToken
        );
    }

    private static ChangeLogUnreleased RequireUnreleased(ChangeLogDocument document)
    {
        return document.Unreleased
            ?? throw new InvalidChangeLogException("Could not find [Unreleased] section of file");
    }

    // Sections that differ only in case are one section, so their entries are merged in the order they appear
    // and ReplaceSection writes them back as a single section.
    private static ChangeLogSection RequireSection(ChangeLogUnreleased unreleased, string type)
    {
        ChangeLogSection? merged = null;

        foreach (
            ChangeLogSection section in unreleased
                .Sections.AsValueEnumerable()
                .Where(s => s.Name.EqualsOrdinalIgnoreCase(type))
        )
        {
            merged = merged is null ? section : ChangeLogSerialiser.MergeSections(first: merged, second: section);
        }

        return merged ?? throw new InvalidChangeLogException($"Could not find {type} heading");
    }

    private static ChangeLogSection InsertEntry(ChangeLogSection section, string entry)
    {
        int insertAt = FindInsertPosition(section.Entries);
        ImmutableArray<string>.Builder builder = section.Entries.ToBuilder();
        builder.Insert(index: insertAt, item: entry);
        return section with { Entries = builder.ToImmutable() };
    }

    private static int FindInsertPosition(in ImmutableArray<string> entries)
    {
        int i = entries.Length - 1;

        while (i >= 0 && string.IsNullOrWhiteSpace(entries[i]))
        {
            i--;
        }

        return i + 1;
    }

    private static ChangeLogDocument ReplaceSection(
        ChangeLogDocument document,
        ChangeLogUnreleased unreleased,
        ChangeLogSection updated
    )
    {
        ImmutableArray<ChangeLogSection>.Builder sections = ImmutableArray.CreateBuilder<ChangeLogSection>(
            unreleased.Sections.Length
        );
        bool replaced = false;

        foreach (ChangeLogSection section in unreleased.Sections)
        {
            if (!section.Name.EqualsOrdinalIgnoreCase(updated.Name))
            {
                sections.Add(section);
            }
            else if (!replaced)
            {
                sections.Add(updated);
                replaced = true;
            }
        }

        return document with
        {
            Unreleased = unreleased with { Sections = sections.ToImmutable() },
        };
    }

    private static void ValidateVersionNotExists(in ImmutableArray<ChangeLogRelease> releases, string version)
    {
        bool requestedParsed = Version.TryParse(version, out Version? requested);

        foreach (string existingVersion in releases.AsValueEnumerable().Select(release => release.Version))
        {
            if (existingVersion.EqualsOrdinal(version))
            {
                throw new ReleaseAlreadyExistsException($"Release {version} already exists");
            }

            if (requestedParsed && Version.TryParse(existingVersion, out Version? existing) && existing > requested)
            {
                throw new ReleaseTooOldException(
                    $"Release {existingVersion} already exists and is newer than {version}"
                );
            }
        }
    }

    private static ImmutableArray<ChangeLogSection> BuildReleaseSections(in ImmutableArray<ChangeLogSection> sections)
    {
        List<ChangeLogSection> result = [];

        foreach (ChangeLogSection s in sections)
        {
            ImmutableArray<string> entries =
            [
                .. s.Entries.AsValueEnumerable().Where(e => !string.IsNullOrWhiteSpace(e)),
            ];

            if (entries.Length > 0)
            {
                result.Add(s with { Entries = entries });
            }
        }

        return [.. result];
    }

    private static ChangeLogUnreleased ClearUnreleasedEntries(ChangeLogUnreleased unreleased)
    {
        ImmutableArray<ChangeLogSection> cleared = [.. unreleased.Sections.Select(s => s with { Entries = [] })];
        return unreleased with { Sections = cleared };
    }

    private string CurrentDate(ChangeLogLanguage language) =>
        this
            ._timeProvider.GetLocalNow()
            .ToString(format: language.DateFormat, formatProvider: CultureInfo.InvariantCulture);
}
