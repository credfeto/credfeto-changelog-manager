using System.Globalization;
using Credfeto.ChangeLog.Constants;

namespace Credfeto.ChangeLog.Mcp.Tools;

public static class ToolProperties
{
    public static readonly SchemaProperty ChangeLog = new(
        Name: "changelog",
        Description: "Path to the CHANGELOG.md file, relative to the configured repository root, or the start folder when none is set. Found automatically when omitted. The file must already exist: it is never created."
    );

    public static readonly SchemaProperty AdditionalSections = new(
        Name: "additionalSections",
        Description: "Comma-separated list of extra section names allowed in the changelog."
    );

    public static readonly SchemaProperty Type = new(
        Name: "type",
        Description: "The section of the [Unreleased] section to change, for example Added, Changed, Fixed or Removed.",
        Required: true
    );

    public static readonly SchemaProperty Message = new(
        Name: "message",
        Description: "The text of the entry.",
        Required: true
    );

    public static readonly SchemaProperty AddMessage = new(
        Name: "message",
        Description: string.Create(
            provider: CultureInfo.InvariantCulture,
            $"The text of the entry: one line, at most {ChangeLogLimits.MaxEntryLength} characters, in plain ASCII punctuation and spacing. A longer entry, or one with a typographic dash, curly quote, ellipsis, non-ASCII space, or invisible, bidi or control character, is rejected."
        ),
        Required: true
    );

    public static readonly SchemaProperty Version = new(
        Name: "version",
        Description: "The release version, for example 1.2.3.",
        Required: true
    );

    public static readonly SchemaProperty Pending = new(
        Name: "pending",
        Description: "When true the release date is left as pending instead of today.",
        IsFlag: true
    );

    public static readonly SchemaProperty Branch = new(
        Name: "branch",
        Description: "The branch the changes will be merged into. Defaults to origin/main."
    );

    public static readonly SchemaProperty Fix = new(
        Name: "fix",
        Description: "When true the changelog is rewritten to fix the problems found, then checked again.",
        IsFlag: true
    );
}
