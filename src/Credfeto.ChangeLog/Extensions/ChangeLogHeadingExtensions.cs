using System;
using System.Collections.Generic;
using Credfeto.ChangeLog.Constants;

namespace Credfeto.ChangeLog.Extensions;

public static class ChangeLogHeadingExtensions
{
    private const string BARE_CHANGE_TYPE_HEADING = "###";
    private const string CHANGE_TYPE_HEADING_PREFIX = BARE_CHANGE_TYPE_HEADING + " ";
    private const string REFERENCE_LINK_SEPARATOR = "]: ";

    public static bool IsComparisonLink(this string line)
    {
        return line.Length > 3
            && line[0] == '['
            && line.Contains(value: REFERENCE_LINK_SEPARATOR, comparisonType: StringComparison.Ordinal);
    }

    public static bool IsChangeTypeHeading(this string line)
    {
        return line.StartsWith(value: CHANGE_TYPE_HEADING_PREFIX, comparisonType: StringComparison.Ordinal);
    }

    // A heading with no name is not a section, so it must never collect entries or be moved into a release
    public static bool IsBareChangeTypeHeading(this string line)
    {
        return line.TrimEnd().EqualsOrdinal(BARE_CHANGE_TYPE_HEADING);
    }

    public static bool IsVersionHeader(this string line)
    {
        return line.StartsWith(
            value: ChangeLogHeadingConstants.VersionHeaderPrefix,
            comparisonType: StringComparison.Ordinal
        );
    }

    public static bool IsReleaseHeader(this string line, string unreleasedHeader)
    {
        return line.IsVersionHeader() && !line.EqualsOrdinal(unreleasedHeader);
    }

    public static string GetChangeTypeName(this string line)
    {
        return line[CHANGE_TYPE_HEADING_PREFIX.Length..];
    }

    public static string AsChangeTypeHeading(this string name)
    {
        return CHANGE_TYPE_HEADING_PREFIX + name;
    }

    public static int FindUnreleasedStart(this IReadOnlyList<string> lines, string unreleasedHeader)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].EqualsOrdinal(unreleasedHeader))
            {
                return i;
            }
        }

        return -1;
    }

    public static int FindUnreleasedEnd(this IReadOnlyList<string> lines, int unreleasedStart, string unreleasedHeader)
    {
        for (int i = unreleasedStart + 1; i < lines.Count; i++)
        {
            if (lines[i].IsReleaseHeader(unreleasedHeader))
            {
                return i;
            }
        }

        return lines.Count;
    }

    public static bool StartsWithHtmlComment(this string line)
    {
        return line.StartsWith(value: "<!--", comparisonType: StringComparison.Ordinal);
    }

    public static bool EqualsOrdinal(this string str, string other)
    {
        return StringComparer.Ordinal.Equals(x: str, y: other);
    }

    public static bool EqualsOrdinalIgnoreCase(this string str, string other)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: str, y: other);
    }
}
