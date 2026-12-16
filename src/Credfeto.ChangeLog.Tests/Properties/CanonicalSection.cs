using System.Collections.Immutable;
using System.Diagnostics;

namespace Credfeto.ChangeLog.Tests.Properties;

[DebuggerDisplay("{Name}: {Entries.Length} entries")]
internal sealed record CanonicalSection(string Name, ImmutableArray<string> Entries);
