using System.Linq;
using System.Text;
using Credfeto.ChangeLog.Extensions;
using CsCheck;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.ChangeLog.Tests.Properties;

public sealed class TextBlockToLinesPropertyTests : TestBase
{
    private const long ITERATIONS = 1000;
    private const int MAX_LINES = 20;

    private readonly ITestOutputHelper _output;

    public TextBlockToLinesPropertyTests(ITestOutputHelper output)
    {
        this._output = output;
    }

    [Fact]
    public void GitLineNumberCountsOnlyTheNewLinesBeforeTheLine()
    {
        // Lines are never empty, so adjacent separators cannot merge into a different separator
        Gen<(string[] Lines, string[] Endings)> gen = Gen.Select(
            Gen.String[Gen.Char['a', 'y'], 1, 8].Array[1, MAX_LINES],
            ChangeLogGenerators.LineEnding.Array[MAX_LINES]
        );

        gen.Sample(
            sample =>
            {
                (string text, int[] lineStarts) = Build(lines: sample.Lines, endings: sample.Endings);
                Assert.Equal(expected: lineStarts.Length, actual: text.SplitToLines().Count);

                for (int lineNumber = 1; lineNumber <= lineStarts.Length; ++lineNumber)
                {
                    int lineStart = lineStarts[lineNumber - 1];
                    int expected = 1 + text[..lineStart].Count(c => c == '\n');

                    Assert.Equal(expected: expected, actual: text.ToGitLineNumber(lineNumber));
                }
            },
            writeLine: this._output.WriteLine,
            iter: ITERATIONS
        );
    }

    // Returns the text and the offset at which each SplitToLines line starts; every two-character ending except "\r\n"
    // ("\n\r" and "\r\r") is two breaks with an empty line between
    private static (string Text, int[] LineStarts) Build(string[] lines, string[] endings)
    {
        StringBuilder text = new();
        int[] lineStarts = new int[lines.Length * 2];
        int lineCount = 0;

        for (int index = 0; index < lines.Length; ++index)
        {
            if (index > 0)
            {
                string ending = endings[index - 1];

                if (ending.Length == 2 && !(ending[0] == '\r' && ending[1] == '\n'))
                {
                    text.Append(ending[0]);
                    lineStarts[lineCount++] = text.Length;
                    text.Append(ending[1]);
                }
                else
                {
                    text.Append(ending);
                }
            }

            lineStarts[lineCount++] = text.Length;
            text.Append(lines[index]);
        }

        return (text.ToString(), lineStarts[..lineCount]);
    }
}
