using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Credfeto.ChangeLog.Models;

namespace Credfeto.ChangeLog.Tests.Properties;

// Projects a parsed document onto the content the serialiser writes, leaving out line numbers and
// blank-line counts, which describe the source text rather than the changelog's content.
internal static class ChangeLogDocumentDescriber
{
    public static string Describe(ChangeLogDocument document)
    {
        StringBuilder builder = new();

        AppendLines(builder: builder, prefix: "header", lines: document.HeaderLines);
        AppendUnreleased(builder: builder, unreleased: document.Unreleased, hasReleases: !document.Releases.IsEmpty);

        foreach (ChangeLogRelease release in document.Releases)
        {
            builder.AppendLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"release: [{release.Version}] [{release.Date}] yanked={release.IsYanked}"
                )
            );
            AppendSections(builder: builder, sections: release.Sections);
        }

        AppendLines(builder: builder, prefix: "trailing", lines: document.TrailingLines);

        return builder.ToString();
    }

    private static void AppendUnreleased(StringBuilder builder, ChangeLogUnreleased? unreleased, bool hasReleases)
    {
        if (unreleased is null)
        {
            builder.AppendLine("no unreleased");

            return;
        }

        builder.AppendLine("unreleased");

        foreach (ChangeLogPreambleLine preambleLine in unreleased.PreambleLines)
        {
            builder.Append("preamble: ").AppendLine(preambleLine.Text);
        }

        AppendSections(builder: builder, sections: unreleased.Sections);

        // The gap before the first release is always rewritten as a single blank line (#370), so only
        // the trailer's content before that gap is part of the changelog.
        IEnumerable<string> trailer = hasReleases
            ? TrimTrailingBlanks(unreleased.TrailingLines)
            : unreleased.TrailingLines;
        AppendLines(builder: builder, prefix: "unreleased trailer", lines: trailer);
    }

    private static void AppendSections(StringBuilder builder, in ImmutableArray<ChangeLogSection> sections)
    {
        foreach (ChangeLogSection section in sections)
        {
            builder.Append("section: ").AppendLine(section.Name);
            AppendLines(builder: builder, prefix: "entry", lines: section.Entries);
        }
    }

    private static void AppendLines(StringBuilder builder, string prefix, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            builder.Append(prefix).Append(": [").Append(line).AppendLine("]");
        }
    }

    private static IEnumerable<string> TrimTrailingBlanks(in ImmutableArray<string> lines)
    {
        int end = lines.Length;

        while (end > 0 && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        return lines[..end];
    }
}
