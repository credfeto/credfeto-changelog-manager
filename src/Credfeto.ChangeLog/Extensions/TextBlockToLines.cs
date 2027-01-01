using System;
using System.Collections.Generic;

namespace Credfeto.ChangeLog.Extensions;

public static class TextBlockToLines
{
    private const string WindowsLineEnding = "\r\n";
    private const string UnixLineEnding = "\n";

    // Longest first, so "\r\n" is one break; "\n\r" is not a line ending, so it is a "\n" break then a "\r" break
    private static readonly string[] LineSeparators = [WindowsLineEnding, UnixLineEnding, "\r"];

    public static IReadOnlyList<string> SplitToLines(this string value)
    {
        return value.Split(separator: LineSeparators, options: StringSplitOptions.None);
    }

    public static int ToGitLineNumber(this string value, int lineNumber)
    {
        ReadOnlySpan<char> text = value.AsSpan();
        int lineBreaks = 0;
        int newLines = 0;
        int index = 0;

        // Walks the breaks in the same separator precedence as SplitToLines; git counts only those holding a "\n"
        while (lineBreaks < lineNumber - 1 && index < text.Length)
        {
            ReadOnlySpan<char> remaining = text[index..];

            if (remaining.StartsWith(WindowsLineEnding, StringComparison.Ordinal))
            {
                ++lineBreaks;
                ++newLines;
                index += 2;
            }
            else if (remaining[0] == '\n')
            {
                ++lineBreaks;
                ++newLines;
                ++index;
            }
            else
            {
                if (remaining[0] == '\r')
                {
                    ++lineBreaks;
                }

                ++index;
            }
        }

        return newLines + 1;
    }

    public static string LinesToText(this IEnumerable<string> lines)
    {
        return string.Join(separator: Environment.NewLine, values: lines).Trim();
    }

    public static string DetectLineEnding(this string value)
    {
        ReadOnlySpan<char> text = value.AsSpan();
        int index = text.IndexOfAny('\r', '\n');

        if (index < 0)
        {
            return Environment.NewLine;
        }

        return text[index..].StartsWith(WindowsLineEnding, StringComparison.Ordinal)
            ? WindowsLineEnding
            : UnixLineEnding;
    }

    public static string WithLineEnding(this string value, string lineEnding)
    {
        return string.Join(separator: lineEnding, values: value.SplitToLines());
    }
}
