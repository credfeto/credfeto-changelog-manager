using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Credfeto.ChangeLog.Helpers;

// Characters that look like ASCII punctuation or spacing, or are invisible, let an entry read
// differently from what it contains, so they are rejected wherever an entry is written or linted.
internal static class ProhibitedCharacters
{
    private const string DASH = "-";
    private const string SINGLE_QUOTE = "'";
    private const string DOUBLE_QUOTE = "\"";
    private const string SPACE = " ";
    private const string ELLIPSIS = "...";

    private const string CONTROL_CHARACTER = "CONTROL CHARACTER";
    private const string FORMAT_CHARACTER = "FORMAT CHARACTER";

    private const int TAB = 0x09;
    private const int LINE_FEED = 0x0A;
    private const int CARRIAGE_RETURN = 0x0D;

    // A null replacement means the character is invisible or reorders text, so a person has to
    // decide what the entry should say: the fixer leaves it in place and lint keeps failing.
    // Sort order: code point, ascending
    private static readonly FrozenDictionary<int, ProhibitedCharacter> Listed = new Dictionary<int, ProhibitedCharacter>
    {
        [0x00A0] = new(Name: "NO-BREAK SPACE", Replacement: SPACE),
        [0x2000] = new(Name: "EN QUAD", Replacement: SPACE),
        [0x2001] = new(Name: "EM QUAD", Replacement: SPACE),
        [0x2002] = new(Name: "EN SPACE", Replacement: SPACE),
        [0x2003] = new(Name: "EM SPACE", Replacement: SPACE),
        [0x2004] = new(Name: "THREE-PER-EM SPACE", Replacement: SPACE),
        [0x2005] = new(Name: "FOUR-PER-EM SPACE", Replacement: SPACE),
        [0x2006] = new(Name: "SIX-PER-EM SPACE", Replacement: SPACE),
        [0x2007] = new(Name: "FIGURE SPACE", Replacement: SPACE),
        [0x2008] = new(Name: "PUNCTUATION SPACE", Replacement: SPACE),
        [0x2009] = new(Name: "THIN SPACE", Replacement: SPACE),
        [0x200A] = new(Name: "HAIR SPACE", Replacement: SPACE),
        [0x200B] = new(Name: "ZERO WIDTH SPACE", Replacement: null),
        [0x200C] = new(Name: "ZERO WIDTH NON-JOINER", Replacement: null),
        [0x200D] = new(Name: "ZERO WIDTH JOINER", Replacement: null),
        [0x2010] = new(Name: "HYPHEN", Replacement: DASH),
        [0x2011] = new(Name: "NON-BREAKING HYPHEN", Replacement: DASH),
        [0x2012] = new(Name: "FIGURE DASH", Replacement: DASH),
        [0x2013] = new(Name: "EN DASH", Replacement: DASH),
        [0x2014] = new(Name: "EM DASH", Replacement: DASH),
        [0x2015] = new(Name: "HORIZONTAL BAR", Replacement: DASH),
        [0x2018] = new(Name: "LEFT SINGLE QUOTATION MARK", Replacement: SINGLE_QUOTE),
        [0x2019] = new(Name: "RIGHT SINGLE QUOTATION MARK", Replacement: SINGLE_QUOTE),
        [0x201A] = new(Name: "SINGLE LOW-9 QUOTATION MARK", Replacement: SINGLE_QUOTE),
        [0x201B] = new(Name: "SINGLE HIGH-REVERSED-9 QUOTATION MARK", Replacement: SINGLE_QUOTE),
        [0x201C] = new(Name: "LEFT DOUBLE QUOTATION MARK", Replacement: DOUBLE_QUOTE),
        [0x201D] = new(Name: "RIGHT DOUBLE QUOTATION MARK", Replacement: DOUBLE_QUOTE),
        [0x201E] = new(Name: "DOUBLE LOW-9 QUOTATION MARK", Replacement: DOUBLE_QUOTE),
        [0x201F] = new(Name: "DOUBLE HIGH-REVERSED-9 QUOTATION MARK", Replacement: DOUBLE_QUOTE),
        [0x2026] = new(Name: "HORIZONTAL ELLIPSIS", Replacement: ELLIPSIS),
        [0x202A] = new(Name: "LEFT-TO-RIGHT EMBEDDING", Replacement: null),
        [0x202B] = new(Name: "RIGHT-TO-LEFT EMBEDDING", Replacement: null),
        [0x202C] = new(Name: "POP DIRECTIONAL FORMATTING", Replacement: null),
        [0x202D] = new(Name: "LEFT-TO-RIGHT OVERRIDE", Replacement: null),
        [0x202E] = new(Name: "RIGHT-TO-LEFT OVERRIDE", Replacement: null),
        [0x202F] = new(Name: "NARROW NO-BREAK SPACE", Replacement: SPACE),
        [0x2032] = new(Name: "PRIME", Replacement: SINGLE_QUOTE),
        [0x2033] = new(Name: "DOUBLE PRIME", Replacement: DOUBLE_QUOTE),
        [0x205F] = new(Name: "MEDIUM MATHEMATICAL SPACE", Replacement: SPACE),
        [0x2060] = new(Name: "WORD JOINER", Replacement: null),
        [0x2066] = new(Name: "LEFT-TO-RIGHT ISOLATE", Replacement: null),
        [0x2067] = new(Name: "RIGHT-TO-LEFT ISOLATE", Replacement: null),
        [0x2068] = new(Name: "FIRST STRONG ISOLATE", Replacement: null),
        [0x2069] = new(Name: "POP DIRECTIONAL ISOLATE", Replacement: null),
        [0x2212] = new(Name: "MINUS SIGN", Replacement: DASH),
        [0x3000] = new(Name: "IDEOGRAPHIC SPACE", Replacement: SPACE),
        [0xFEFF] = new(Name: "ZERO WIDTH NO-BREAK SPACE", Replacement: null),
    }.ToFrozenDictionary();

    // Text is checked as written, never trimmed: Trim() treats the non-ASCII spaces as whitespace,
    // so a leading or trailing one would otherwise go unreported.
    public static ImmutableArray<ProhibitedCharacterOccurrence> Find(string text)
    {
        ImmutableArray<ProhibitedCharacterOccurrence>.Builder? found = null;
        int index = 0;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (TryGet(rune: rune, out ProhibitedCharacter? character))
            {
                found ??= ImmutableArray.CreateBuilder<ProhibitedCharacterOccurrence>();
                found.Add(new(CodePoint: rune.Value, Column: index + 1, Character: character));
            }

            index += rune.Utf16SequenceLength;
        }

        return found?.ToImmutable() ?? [];
    }

    public static string ReplaceFixable(string text)
    {
        if (Find(text).IsEmpty)
        {
            return text;
        }

        StringBuilder replaced = new(text.Length);
        Span<char> buffer = stackalloc char[2];

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (TryGet(rune: rune, out ProhibitedCharacter? character) && character.Replacement is not null)
            {
                replaced.Append(character.Replacement);
            }
            else
            {
                int written = rune.EncodeToUtf16(buffer);
                replaced.Append(buffer[..written]);
            }
        }

        return replaced.ToString();
    }

    // Names the character by code point and never echoes it, since a bidi control printed in the
    // message would reorder the message itself.
    public static string Describe(ProhibitedCharacterOccurrence occurrence)
    {
        string action = occurrence.Character.Replacement is null
            ? "remove it"
            : $"replace it with '{occurrence.Character.Replacement}'";

        return string.Create(
            provider: CultureInfo.InvariantCulture,
            $"U+{occurrence.CodePoint:X4} {occurrence.Character.Name} at column {occurrence.Column} ({action})"
        );
    }

    public static string DescribeAll(in ImmutableArray<ProhibitedCharacterOccurrence> occurrences)
    {
        string[] descriptions = new string[occurrences.Length];

        for (int i = 0; i < occurrences.Length; i++)
        {
            descriptions[i] = Describe(occurrences[i]);
        }

        return string.Join(separator: ", ", value: descriptions);
    }

    private static bool TryGet(in Rune rune, [NotNullWhen(true)] out ProhibitedCharacter? character)
    {
        if (Listed.TryGetValue(key: rune.Value, value: out character))
        {
            return true;
        }

        character = Rune.GetUnicodeCategory(rune) switch
        {
            UnicodeCategory.Control when !IsAllowedControl(rune) => new(Name: CONTROL_CHARACTER, Replacement: null),
            UnicodeCategory.Format => new(Name: FORMAT_CHARACTER, Replacement: null),
            _ => null,
        };

        return character is not null;
    }

    private static bool IsAllowedControl(in Rune rune)
    {
        return rune.Value is TAB or CARRIAGE_RETURN or LINE_FEED;
    }
}
