using System;
using System.ComponentModel;

namespace Credfeto.ChangeLog.Exceptions;

[Description("Changelog entry contains a prohibited character.")]
public sealed partial class ChangeLogEntryProhibitedCharacterException : Exception;
