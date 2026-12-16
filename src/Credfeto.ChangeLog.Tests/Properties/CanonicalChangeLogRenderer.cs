using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.ChangeLog.Constants;
using Credfeto.ChangeLog.Tests.TestHelpers;

namespace Credfeto.ChangeLog.Tests.Properties;

internal static class CanonicalChangeLogRenderer
{
    public static IReadOnlyList<string> ToLines(CanonicalChangeLog changeLog)
    {
        // In document order
        List<string> lines =
        [
            "# " + ChangeLogTestHelper.EnglishLanguage.DocumentTitle,
            "All notable changes to this project will be documented in this file.",
            string.Empty,
            TemplateFile.PreambleLine1,
            TemplateFile.PreambleLine2,
            string.Empty,
            ChangeLogTestHelper.EnglishLanguage.UnreleasedHeader,
        ];

        AddSections(lines: lines, sections: changeLog.Unreleased);
        AddTrailerComment(lines: lines, changeLog: changeLog);
        AddReleases(lines: lines, changeLog: changeLog);

        return lines;
    }

    // endings[i] separates line i from line i + 1; no ending follows the last line, as the serialiser writes none.
    public static string Render(IReadOnlyList<string> lines, IReadOnlyList<string> endings)
    {
        StringBuilder builder = new(lines[0]);

        for (int i = 1; i < lines.Count; i++)
        {
            builder.Append(endings[i - 1]).Append(lines[i]);
        }

        return builder.ToString();
    }

    public static string Render(IReadOnlyList<string> lines, string ending)
    {
        return string.Join(separator: ending, values: lines);
    }

    public static string ExpectedReleaseNotes(CanonicalRelease release)
    {
        List<string> lines = [];

        foreach (CanonicalSection section in release.Sections)
        {
            lines.Add("### " + section.Name);
            lines.AddRange(section.Entries);
        }

        return string.Join(separator: Environment.NewLine, values: lines);
    }

    private static void AddSections(List<string> lines, IEnumerable<CanonicalSection> sections)
    {
        foreach (CanonicalSection section in sections)
        {
            lines.Add("### " + section.Name);
            lines.AddRange(section.Entries);
        }
    }

    private static void AddTrailerComment(List<string> lines, CanonicalChangeLog changeLog)
    {
        if (!changeLog.HasTrailerComment)
        {
            return;
        }

        // In document order
        lines.AddRange([string.Empty, "<!--", "Releases that have at least been deployed to staging.", "-->"]);
    }

    private static void AddReleases(List<string> lines, CanonicalChangeLog changeLog)
    {
        if (changeLog.Releases.IsEmpty)
        {
            return;
        }

        lines.Add(string.Empty);

        foreach (CanonicalRelease release in changeLog.Releases)
        {
            lines.Add(ReleaseHeader(release));
            AddSections(lines: lines, sections: release.Sections);
            lines.Add(string.Empty);
        }

        if (changeLog.HasComparisonLinks)
        {
            foreach (CanonicalRelease release in changeLog.Releases)
            {
                lines.Add("[" + release.Version + "]: https://example.com/compare/" + release.Version);
            }
        }
        else
        {
            lines.RemoveAt(lines.Count - 1);
        }
    }

    private static string ReleaseHeader(CanonicalRelease release)
    {
        string header = string.IsNullOrEmpty(release.Date)
            ? "## [" + release.Version + "]"
            : "## [" + release.Version + "] - " + release.Date;

        return release.IsYanked ? header + " [YANKED]" : header;
    }
}
