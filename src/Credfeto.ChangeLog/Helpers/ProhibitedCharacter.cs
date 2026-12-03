using System.Diagnostics;

namespace Credfeto.ChangeLog.Helpers;

[DebuggerDisplay("{Name}: {Replacement}")]
internal sealed record ProhibitedCharacter(string Name, string? Replacement);
