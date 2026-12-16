using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogRoundTripPropertyTests : TestBase
{
    private const long ITERATIONS = 500;

    private readonly ITestOutputHelper _output;

    public ChangeLogRoundTripPropertyTests(ITestOutputHelper output)
    {
        this._output = output;
    }

    [Fact]
    public Task ParsingTheSerialisedDocumentGivesTheSameDocumentAsync()
    {
        return ChangeLogGenerators.CanonicalWithMixedLineEndings.SampleAsync(
            assert: async sample =>
            {
                ChangeLogDocument parsed = await ChangeLogTestHelper.ParseAsync(content: sample.Text);
                string serialised = await ChangeLogTestHelper.SerialiseAsync(document: parsed);
                ChangeLogDocument reparsed = await ChangeLogTestHelper.ParseAsync(content: serialised);

                Assert.Equal(
                    expected: ChangeLogDocumentDescriber.Describe(parsed),
                    actual: ChangeLogDocumentDescriber.Describe(reparsed)
                );
                Assert.Equal(expected: sample.Model.Releases.Length, actual: reparsed.Releases.Length);
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }

    [Fact]
    public Task SerialisingACanonicalChangeLogReproducesItExactlyAsync()
    {
        return ChangeLogGenerators.Canonical.SampleAsync(
            assert: async model =>
            {
                string text = CanonicalChangeLogRenderer.Render(
                    lines: CanonicalChangeLogRenderer.ToLines(model),
                    ending: Environment.NewLine
                );

                ChangeLogDocument parsed = await ChangeLogTestHelper.ParseAsync(content: text);
                string serialised = await ChangeLogTestHelper.SerialiseAsync(document: parsed);

                Assert.Equal(expected: text, actual: serialised);
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }

    [Fact]
    public async Task SerialisingIsStableAfterTheFirstNormalisationAsync()
    {
        int checkedCases = 0;

        await ChangeLogGenerators.ShapedText.SampleAsync(
            assert: async text =>
            {
                string? once = await TryNormaliseAsync(text);

                if (once is null)
                {
                    return;
                }

                string? twice = await TryNormaliseAsync(once);

                Assert.Equal(expected: once, actual: twice);
                Interlocked.Increment(ref checkedCases);
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );

        // Guards against rejected input silently turning the property into one that checks nothing
        Assert.True(checkedCases > ITERATIONS / 10, userMessage: $"Only {checkedCases} cases checked");
    }

    // Input the library rejects with one of its own exceptions has nothing to round-trip.
    private static async ValueTask<string?> TryNormaliseAsync(string text)
    {
        try
        {
            ChangeLogDocument parsed = await ChangeLogTestHelper.ParseAsync(content: text);

            return await ChangeLogTestHelper.SerialiseAsync(document: parsed);
        }
        catch (Exception exception) when (PropertyChecks.IsDomainException(exception))
        {
            return null;
        }
    }
}
