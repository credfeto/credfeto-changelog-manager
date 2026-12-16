using System.Collections.Immutable;
using System.Diagnostics;

namespace Credfeto.ChangeLog.Tests.Properties;

[DebuggerDisplay("[{Version}] - {Date}: {Sections.Length} sections")]
internal sealed record CanonicalRelease(
    string Version,
    string Date,
    bool IsYanked,
    ImmutableArray<CanonicalSection> Sections
);
