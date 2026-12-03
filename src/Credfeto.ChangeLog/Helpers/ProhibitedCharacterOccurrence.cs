using System.Diagnostics;

namespace Credfeto.ChangeLog.Helpers;

[DebuggerDisplay("U+{CodePoint,h}{Character.Name} at column {Column}")]
internal sealed record ProhibitedCharacterOccurrence(int CodePoint, int Column, ProhibitedCharacter Character);
