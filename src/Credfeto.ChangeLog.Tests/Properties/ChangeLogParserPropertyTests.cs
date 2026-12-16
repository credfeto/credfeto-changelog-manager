using System.Threading;
using System.Threading.Tasks;
using Credfeto.ChangeLog.Tests.TestHelpers;
using CsCheck;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class ChangeLogParserPropertyTests : TestBase
{
    private const long ITERATIONS = 1000;

    private readonly ITestOutputHelper _output;

    public ChangeLogParserPropertyTests(ITestOutputHelper output)
    {
        this._output = output;
    }

    [Fact]
    public async Task ParseNeverThrowsAnUnexpectedExceptionOrHangsForAnyInputAsync()
    {
        using CancellationTokenSource cancellationTokenSource = new();

        await ChangeLogGenerators.ArbitraryText.SampleAsync(
            assert: async text =>
            {
                await PropertyChecks.AssertCompletesWithExpectedOutcomeAsync(
                    action: async () => await ChangeLogTestHelper.ParseAsync(content: text),
                    cancellationToken: cancellationTokenSource.Token
                );
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }
}
