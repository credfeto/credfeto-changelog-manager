using System;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Models;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogRoundTripPropertyTests : TestBase, IDisposable
{
    private const long ITERATIONS = 500;

    private readonly ITestOutputHelper _output;
    private readonly IChangeLogParser _parser;
    private readonly IChangeLogSerialiser _serialiser;
    private readonly ServiceProvider _serviceProvider;

    public ChangeLogRoundTripPropertyTests(ITestOutputHelper output)
    {
        this._output = output;
        ServiceCollection services = new();
        services.AddChangeLog();
        this._serviceProvider = services.BuildServiceProvider();
        this._parser = this._serviceProvider.GetRequiredService<IChangeLogParser>();
        this._serialiser = this._serviceProvider.GetRequiredService<IChangeLogSerialiser>();
    }

    public void Dispose()
    {
        this._serviceProvider.Dispose();
    }

    [Fact]
    public async Task ParsingTheSerialisedDocumentGivesTheSameDocumentAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        await ChangeLogGenerators.CanonicalWithMixedLineEndings.SampleAsync(
            assert: async sample =>
            {
                ChangeLogDocument parsed = await this.ParseAsync(
                    text: sample.Text,
                    cancellationToken: cancellationTokenSource.Token
                );
                string serialised = await this.SerialiseAsync(
                    document: parsed,
                    cancellationToken: cancellationTokenSource.Token
                );
                ChangeLogDocument reparsed = await this.ParseAsync(
                    text: serialised,
                    cancellationToken: cancellationTokenSource.Token
                );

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
    public async Task SerialisingACanonicalChangeLogReproducesItExactlyAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        await ChangeLogGenerators.Canonical.SampleAsync(
            assert: async model =>
            {
                string text = CanonicalChangeLogRenderer.Render(
                    lines: CanonicalChangeLogRenderer.ToLines(model),
                    ending: Environment.NewLine
                );

                ChangeLogDocument parsed = await this.ParseAsync(
                    text: text,
                    cancellationToken: cancellationTokenSource.Token
                );
                string serialised = await this.SerialiseAsync(
                    document: parsed,
                    cancellationToken: cancellationTokenSource.Token
                );

                Assert.Equal(expected: text, actual: serialised);
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }

    [Fact]
    public async Task SerialisingIsStableAfterTheFirstNormalisationAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();
        int checkedCases = 0;

        await ChangeLogGenerators.ShapedText.SampleAsync(
            assert: async text =>
            {
                string? once = await this.TryNormaliseAsync(
                    text: text,
                    cancellationToken: cancellationTokenSource.Token
                );

                if (once is null)
                {
                    return;
                }

                string? twice = await this.TryNormaliseAsync(
                    text: once,
                    cancellationToken: cancellationTokenSource.Token
                );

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
    private async ValueTask<string?> TryNormaliseAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            ChangeLogDocument parsed = await this.ParseAsync(text: text, cancellationToken: cancellationToken);

            return await this.SerialiseAsync(document: parsed, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (PropertyChecks.IsDomainException(exception))
        {
            return null;
        }
    }

    private ValueTask<ChangeLogDocument> ParseAsync(string text, CancellationToken cancellationToken)
    {
        return this._parser.ParseAsync(
            content: text,
            language: ChangeLogTestHelper.EnglishLanguage,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<string> SerialiseAsync(ChangeLogDocument document, CancellationToken cancellationToken)
    {
        return this._serialiser.SerialiseAsync(
            document: document,
            language: ChangeLogTestHelper.EnglishLanguage,
            cancellationToken: cancellationToken
        );
    }
}
