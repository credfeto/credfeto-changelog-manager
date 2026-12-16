using System.Collections.Immutable;
using System.Diagnostics;

namespace Credfeto.ChangeLog.Tests.Properties;

// A changelog already in the exact layout the serialiser writes, built independently of the library
// so properties can state their expected results without computing them with the code under test.
[DebuggerDisplay("{Unreleased.Length} unreleased sections, {Releases.Length} releases")]
internal sealed record CanonicalChangeLog(
    ImmutableArray<CanonicalSection> Unreleased,
    bool HasTrailerComment,
    ImmutableArray<CanonicalRelease> Releases,
    bool HasComparisonLinks
);
