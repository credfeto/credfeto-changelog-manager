using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Extensions;
using Credfeto.ChangeLog.Models;
using ZLinq;

namespace Credfeto.ChangeLog.Services;

public sealed class ChangeLogSerialiser : IChangeLogSerialiser
{
    public ValueTask<string> SerialiseAsync(
        ChangeLogDocument document,
        ChangeLogLanguage language,
        CancellationToken cancellationToken
    )
    {
        string serialised = SerialiseCore(document: document, unreleasedHeader: language.UnreleasedHeader);
        return ValueTask.FromResult(serialised);
    }

    private static string SerialiseCore(ChangeLogDocument document, string unreleasedHeader)
    {
        List<string> lines = [];
        lines.AddRange(document.HeaderLines);

        if (document.Unreleased is not null)
        {
            SerialiseUnreleased(
                unreleased: document.Unreleased,
                lines: lines,
                hasFollowingRelease: !document.Releases.IsEmpty,
                unreleasedHeader: unreleasedHeader
            );
        }

        foreach (ChangeLogRelease release in document.Releases)
        {
            SerialiseRelease(release, lines);
        }

        lines.AddRange(document.TrailingLines);

        return lines.LinesToText();
    }

    private static void SerialiseUnreleased(
        ChangeLogUnreleased unreleased,
        List<string> lines,
        bool hasFollowingRelease,
        string unreleasedHeader
    )
    {
        lines.Add(unreleasedHeader);

        foreach (ChangeLogPreambleLine preambleLine in unreleased.PreambleLines)
        {
            lines.Add(preambleLine.Text);
        }

        foreach (ChangeLogSection section in unreleased.Sections)
        {
            SerialiseSection(section, lines);
        }

        if (hasFollowingRelease)
        {
            // Every other release boundary is regenerated with exactly one blank line by
            // SerialiseRelease below; normalise this one the same way instead of reproducing
            // whatever gap happened to be in the source file (see #370).
            AddNormalisedTrailer(lines: lines, trailer: unreleased.TrailingLines);
        }
        else
        {
            lines.AddRange(unreleased.TrailingLines);
        }
    }

    private static void AddNormalisedTrailer(List<string> lines, in ImmutableArray<string> trailer)
    {
        lines.AddRange(trailer.TrimTrailingBlanks());
        lines.Add(string.Empty);
    }

    private static void SerialiseRelease(ChangeLogRelease release, List<string> lines)
    {
        string header = string.IsNullOrEmpty(release.Date)
            ? $"## [{release.Version}]"
            : $"## [{release.Version}] - {release.Date}";

        if (release.IsYanked)
        {
            header += " [YANKED]";
        }

        lines.Add(header);

        foreach (ChangeLogSection section in release.Sections)
        {
            if (section.Entries.Length > 0)
            {
                SerialiseSection(section, lines);
            }
        }

        lines.Add(string.Empty);
    }

    private static void SerialiseSection(ChangeLogSection section, List<string> lines)
    {
        lines.Add(section.Name.AsChangeTypeHeading());
        lines.AddRange(section.Entries);
    }

    public static ImmutableArray<ChangeLogSection> OrderSections(
        in ImmutableArray<ChangeLogSection> sections,
        in ImmutableArray<string> sectionOrder
    )
    {
        List<ChangeLogSection> result = [];
        Dictionary<string, ChangeLogSection> byName = BuildSectionMap(sections);

        foreach (string name in sectionOrder)
        {
            result.Add(
                byName.TryGetValue(name, out ChangeLogSection? existing)
                    ? existing with
                    {
                        Name = name,
                    }
                    : new(Name: name, LineNumber: 0, Entries: [])
            );
        }

        AddUnknownSections(sections: sections, sectionOrder: sectionOrder, byName: byName, result: result);
        return [.. result];
    }

    // Keyed case-insensitively, as the updater finds sections, so sections that differ only in case are merged
    private static Dictionary<string, ChangeLogSection> BuildSectionMap(in ImmutableArray<ChangeLogSection> sections)
    {
        Dictionary<string, ChangeLogSection> map = [with(System.StringComparer.OrdinalIgnoreCase)];

        foreach (ChangeLogSection section in sections)
        {
            if (map.TryGetValue(section.Name, out ChangeLogSection? existing))
            {
                map[section.Name] = MergeSections(existing, section);
            }
            else
            {
                map[section.Name] = section;
            }
        }

        return map;
    }

    internal static ChangeLogSection MergeSections(ChangeLogSection first, ChangeLogSection second) =>
        first with
        {
            Entries = [.. first.Entries, .. second.Entries],
        };

    // Each unknown section is added once, where it first appears, holding the entries of every section of that name
    private static void AddUnknownSections(
        in ImmutableArray<ChangeLogSection> sections,
        in ImmutableArray<string> sectionOrder,
        Dictionary<string, ChangeLogSection> byName,
        List<ChangeLogSection> result
    )
    {
        HashSet<string> known = new(sectionOrder, System.StringComparer.OrdinalIgnoreCase);
        HashSet<string> added = [with(System.StringComparer.OrdinalIgnoreCase)];

        foreach (
            ChangeLogSection section in sections
                .AsValueEnumerable()
                .Where(s => !known.Contains(s.Name) && added.Add(s.Name))
        )
        {
            result.Add(byName[section.Name]);
        }
    }
}
