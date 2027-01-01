using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Services;
using Credfeto.ChangeLog.Tests.TestHelpers;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Tests;

public sealed class ChangeLogLinterProhibitedCharacterTests : TestBase
{
    private const string UNRELEASED_ENTRY = "{unreleased}";
    private const string RELEASED_ENTRY = "{released}";

    // The [Unreleased] entry is on line 6 and the released entry on line 15.
    private const string CHANGE_LOG_TEMPLATE = """
        # Changelog

        ## [Unreleased]
        ### Security
        ### Added
        {unreleased}
        ### Fixed
        ### Changed
        ### Deprecated
        ### Removed
        ### Deployment Changes

        ## [1.0.0] - 2024-01-01
        ### Added
        {released}

        ## [0.0.0] - Project created
        """;

    private const int UNRELEASED_LINE = 6;
    private const int RELEASED_LINE = 15;

    private const string PLAIN_UNRELEASED = "- New feature";
    private const string PLAIN_RELEASED = "- Initial release";

    // "- Fixed" is seven characters, so the character under test is always in column 8.
    private const string ENTRY_PREFIX = "- Fixed";
    private const string ENTRY_SUFFIX = "thing";
    private const int CHARACTER_COLUMN = 8;

    private static readonly ChangeLogLanguage Language = new ChangeLogLanguageFactory().Get(
        ChangeLogLanguageFactory.English
    );

    // Sort order: code point, ascending
    public static TheoryData<int, string, string> FixableCharacters =>
        new()
        {
            { 0x00A0, "NO-BREAK SPACE", " " },
            { 0x2000, "EN QUAD", " " },
            { 0x2001, "EM QUAD", " " },
            { 0x2002, "EN SPACE", " " },
            { 0x2003, "EM SPACE", " " },
            { 0x2004, "THREE-PER-EM SPACE", " " },
            { 0x2005, "FOUR-PER-EM SPACE", " " },
            { 0x2006, "SIX-PER-EM SPACE", " " },
            { 0x2007, "FIGURE SPACE", " " },
            { 0x2008, "PUNCTUATION SPACE", " " },
            { 0x2009, "THIN SPACE", " " },
            { 0x200A, "HAIR SPACE", " " },
            { 0x2010, "HYPHEN", "-" },
            { 0x2011, "NON-BREAKING HYPHEN", "-" },
            { 0x2012, "FIGURE DASH", "-" },
            { 0x2013, "EN DASH", "-" },
            { 0x2014, "EM DASH", "-" },
            { 0x2015, "HORIZONTAL BAR", "-" },
            { 0x2018, "LEFT SINGLE QUOTATION MARK", "'" },
            { 0x2019, "RIGHT SINGLE QUOTATION MARK", "'" },
            { 0x201A, "SINGLE LOW-9 QUOTATION MARK", "'" },
            { 0x201B, "SINGLE HIGH-REVERSED-9 QUOTATION MARK", "'" },
            { 0x201C, "LEFT DOUBLE QUOTATION MARK", "\"" },
            { 0x201D, "RIGHT DOUBLE QUOTATION MARK", "\"" },
            { 0x201E, "DOUBLE LOW-9 QUOTATION MARK", "\"" },
            { 0x201F, "DOUBLE HIGH-REVERSED-9 QUOTATION MARK", "\"" },
            { 0x2026, "HORIZONTAL ELLIPSIS", "..." },
            { 0x202F, "NARROW NO-BREAK SPACE", " " },
            { 0x2032, "PRIME", "'" },
            { 0x2033, "DOUBLE PRIME", "\"" },
            { 0x205F, "MEDIUM MATHEMATICAL SPACE", " " },
            { 0x2212, "MINUS SIGN", "-" },
            { 0x3000, "IDEOGRAPHIC SPACE", " " },
        };

    // Sort order: code point, ascending
    public static TheoryData<int, string> UnfixableCharacters =>
        new()
        {
            { 0x0001, "CONTROL CHARACTER" },
            { 0x000B, "CONTROL CHARACTER" },
            { 0x007F, "CONTROL CHARACTER" },
            { 0x0085, "CONTROL CHARACTER" },
            { 0x00AD, "FORMAT CHARACTER" },
            { 0x200B, "ZERO WIDTH SPACE" },
            { 0x200C, "ZERO WIDTH NON-JOINER" },
            { 0x200D, "ZERO WIDTH JOINER" },
            { 0x200E, "FORMAT CHARACTER" },
            { 0x202A, "LEFT-TO-RIGHT EMBEDDING" },
            { 0x202B, "RIGHT-TO-LEFT EMBEDDING" },
            { 0x202C, "POP DIRECTIONAL FORMATTING" },
            { 0x202D, "LEFT-TO-RIGHT OVERRIDE" },
            { 0x202E, "RIGHT-TO-LEFT OVERRIDE" },
            { 0x2060, "WORD JOINER" },
            { 0x2066, "LEFT-TO-RIGHT ISOLATE" },
            { 0x2067, "RIGHT-TO-LEFT ISOLATE" },
            { 0x2068, "FIRST STRONG ISOLATE" },
            { 0x2069, "POP DIRECTIONAL ISOLATE" },
            { 0xFEFF, "ZERO WIDTH NO-BREAK SPACE" },
            { 0xE0001, "FORMAT CHARACTER" },
        };

    // Neighbours of the listed ranges, and ordinary non-ASCII text, which the rule must not catch.
    // Sort order: code point, ascending
    public static TheoryData<int> AllowedCharacters =>
        [0x0009, 0x00E9, 0x2016, 0x2017, 0x2034, 0x20AC, 0x2192, 0x1F600];

    private static string ChangeLog(string unreleased, string released)
    {
        return CHANGE_LOG_TEMPLATE
            .Replace(oldValue: UNRELEASED_ENTRY, newValue: unreleased, comparisonType: StringComparison.Ordinal)
            .Replace(oldValue: RELEASED_ENTRY, newValue: released, comparisonType: StringComparison.Ordinal);
    }

    private static string EntryWith(int codePoint)
    {
        return ENTRY_PREFIX + char.ConvertFromUtf32(codePoint) + ENTRY_SUFFIX;
    }

    private static async Task<IReadOnlyList<LintError>> LintAsync(string changeLog)
    {
        return ChangeLogLinter.Lint(await ChangeLogTestHelper.ParseAsync(changeLog, Language), Language);
    }

    private static async Task<string> FixAsync(string changeLog)
    {
        ChangeLogDocument fixedDocument = ChangeLogFixer.Fix(
            await ChangeLogTestHelper.ParseAsync(changeLog, Language),
            Language
        );

        return await ChangeLogTestHelper.SerialiseAsync(fixedDocument, Language);
    }

    private static void AssertProhibited(LintError error, int lineNumber, int codePoint, string name, string action)
    {
        Assert.Equal(expected: lineNumber, actual: error.LineNumber);
        AssertProhibited(error: error, codePoint: codePoint, name: name, action: action);
    }

    // Fixing inserts the preamble, which moves every later line, so checks after a fix leave the
    // line number out.
    private static void AssertProhibited(LintError error, int codePoint, string name, string action)
    {
        Assert.Contains(
            expectedSubstring: $"U+{codePoint:X4} {name} at column {CHARACTER_COLUMN} ({action})",
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "'### Added'",
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task PlainAsciiEntriesPassAsync()
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: "- Fixed \"quoted\" it's a - b... done", released: PLAIN_RELEASED)
        );

        Assert.Empty(errors);
    }

    [Theory]
    [MemberData(nameof(AllowedCharacters))]
    public static async Task AllowedCharacterPassesAsync(int codePoint)
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: EntryWith(codePoint), released: EntryWith(codePoint))
        );

        Assert.Empty(errors);
    }

    [Theory]
    [MemberData(nameof(FixableCharacters))]
    public static async Task FixableCharacterInUnreleasedEntryFailsAsync(int codePoint, string name, string replacement)
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: EntryWith(codePoint), released: PLAIN_RELEASED)
        );

        AssertProhibited(
            error: Assert.Single(errors),
            lineNumber: UNRELEASED_LINE,
            codePoint: codePoint,
            name: name,
            action: $"replace it with '{replacement}'"
        );
    }

    [Theory]
    [MemberData(nameof(FixableCharacters))]
    public static async Task FixableCharacterInReleasedEntryFailsAsync(int codePoint, string name, string replacement)
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: PLAIN_UNRELEASED, released: EntryWith(codePoint))
        );

        AssertProhibited(
            error: Assert.Single(errors),
            lineNumber: RELEASED_LINE,
            codePoint: codePoint,
            name: name,
            action: $"replace it with '{replacement}'"
        );
    }

    [Theory]
    [MemberData(nameof(UnfixableCharacters))]
    public static async Task UnfixableCharacterInUnreleasedEntryFailsAsync(int codePoint, string name)
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: EntryWith(codePoint), released: PLAIN_RELEASED)
        );

        AssertProhibited(
            error: Assert.Single(errors),
            lineNumber: UNRELEASED_LINE,
            codePoint: codePoint,
            name: name,
            action: "remove it"
        );
    }

    [Theory]
    [MemberData(nameof(UnfixableCharacters))]
    public static async Task UnfixableCharacterInReleasedEntryFailsAsync(int codePoint, string name)
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: PLAIN_UNRELEASED, released: EntryWith(codePoint))
        );

        AssertProhibited(
            error: Assert.Single(errors),
            lineNumber: RELEASED_LINE,
            codePoint: codePoint,
            name: name,
            action: "remove it"
        );
    }

    [Fact]
    public static async Task EveryOccurrenceIsReportedWithItsColumnAsync()
    {
        // A surrogate pair counts as two columns, as an editor using UTF-16 would show it.
        const string entry = "- ‘a’ \U0001F600\u2014b";

        IReadOnlyList<LintError> errors = await LintAsync(ChangeLog(unreleased: entry, released: PLAIN_RELEASED));

        Assert.Collection(
            errors,
            first => AssertColumn(error: first, codePoint: "U+2018", column: 3),
            second => AssertColumn(error: second, codePoint: "U+2019", column: 5),
            third => AssertColumn(error: third, codePoint: "U+2014", column: 9)
        );
    }

    [Fact]
    public static async Task LeadingAndTrailingNonAsciiSpacesAreReportedAsync()
    {
        const string entry = " - Fixed thing　";

        IReadOnlyList<LintError> errors = await LintAsync(ChangeLog(unreleased: entry, released: PLAIN_RELEASED));

        Assert.Collection(
            errors,
            first => AssertColumn(error: first, codePoint: "U+00A0", column: 1),
            second => AssertColumn(error: second, codePoint: "U+3000", column: 15)
        );
    }

    [Fact]
    public static async Task MessageNamesTheCharacterWithoutEchoingItAsync()
    {
        IReadOnlyList<LintError> errors = await LintAsync(
            ChangeLog(unreleased: EntryWith(0x202E), released: PLAIN_RELEASED)
        );

        Assert.DoesNotContain(
            expectedSubstring: "‮",
            actualString: Assert.Single(errors).Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task FixReplacesFixableCharactersInEverySectionAsync()
    {
        string changeLog = ChangeLog(
            unreleased: "- “Smart” quotes… and ‘dashes’ \u2013 here",
            released: "- Old entry \u2014 with−minus"
        );

        string serialised = await FixAsync(changeLog);
        IReadOnlyList<LintError> errors = await LintAsync(serialised);

        Assert.Contains(
            expectedSubstring: "- \"Smart\" quotes... and 'dashes' - here",
            actualString: serialised,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "- Old entry - with-minus",
            actualString: serialised,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(errors);
    }

    [Theory]
    [MemberData(nameof(UnfixableCharacters))]
    public static async Task FixLeavesUnfixableCharactersInPlaceAsync(int codePoint, string name)
    {
        string changeLog = ChangeLog(unreleased: EntryWith(codePoint), released: EntryWith(codePoint));

        string serialised = await FixAsync(changeLog);
        IReadOnlyList<LintError> errors = await LintAsync(serialised);

        Assert.Contains(
            expectedSubstring: EntryWith(codePoint),
            actualString: serialised,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Collection(
            errors,
            first => AssertProhibited(error: first, codePoint: codePoint, name: name, action: "remove it"),
            second => AssertProhibited(error: second, codePoint: codePoint, name: name, action: "remove it")
        );
        Assert.True(errors[0].LineNumber < errors[1].LineNumber, userMessage: "Unreleased is reported first");
    }

    [Fact]
    public static async Task FixReplacesOnlyTheFixableCharactersOnAMixedLineAsync()
    {
        string changeLog = ChangeLog(unreleased: "- a\u2014b​c", released: PLAIN_RELEASED);

        string serialised = await FixAsync(changeLog);
        IReadOnlyList<LintError> errors = await LintAsync(serialised);

        Assert.Contains(
            expectedSubstring: "- a-b​c",
            actualString: serialised,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "U+200B ZERO WIDTH SPACE at column 6 (remove it)",
            actualString: Assert.Single(errors).Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task FixExpandingAnEllipsisCanLeaveAnEntryTooLongAsync()
    {
        // 99 characters before the fix, 101 after the ellipsis becomes three dots.
        string entry = "- " + new string('a', count: 98) + "…";

        string serialised = await FixAsync(ChangeLog(unreleased: entry, released: PLAIN_RELEASED));
        IReadOnlyList<LintError> errors = await LintAsync(serialised);

        LintError error = Assert.Single(errors);
        Assert.Contains(
            expectedSubstring: "is 101 characters long",
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static async Task FixLeavesAPlainChangeLogUnchangedAsync()
    {
        string changeLog = ChangeLog(unreleased: PLAIN_UNRELEASED, released: PLAIN_RELEASED);

        string once = await FixAsync(changeLog);
        string twice = await FixAsync(once);

        Assert.Equal(expected: once, actual: twice);
    }

    private static void AssertColumn(LintError error, string codePoint, int column)
    {
        Assert.Equal(expected: UNRELEASED_LINE, actual: error.LineNumber);
        Assert.Contains(
            expectedSubstring: codePoint,
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: $"at column {column} ",
            actualString: error.Message,
            comparisonType: StringComparison.Ordinal
        );
    }
}
