using System.Text;
using System.Text.RegularExpressions;

namespace GrammarChat;

public enum TestState { Waiting, Works, Problem }

/// <summary>One line of the self-test.</summary>
/// <param name="Shown">What you see, which may name people.</param>
/// <param name="Report">What the copied report says instead: never a name, a message or a key.</param>
public sealed record TestLine(string Name, TestState State, string Shown, string Report);

/// <summary>Writes the self-test's report. Pure logic with no game code.</summary>
public static class SelfTest
{
    public static string Report(string version, IEnumerable<TestLine> lines, IEnumerable<string> on)
    {
        var text = new StringBuilder($"Grammar Chat {version} self-test\n");
        foreach (var line in lines)
        {
            var mark = line.State switch { TestState.Works => "ok", TestState.Problem => "PROBLEM", _ => "not tried" };
            text.Append($"[{mark}] {line.Name}").Append(line.Report.Length > 0 ? $": {line.Report}" : "").Append('\n');
        }

        return text.Append("Turned on: ").Append(string.Join(", ", on)).Append('\n').ToString();
    }

    /// <summary>A failed answer of an AI service may repeat part of your key, so only its error number is kept.</summary>
    public static string SafeError(string message) =>
        Regex.Match(message, @"returned (\d{3})\b") is { Success: true } code ? $"failed, error {code.Groups[1].Value}"
        : message.Contains("time", StringComparison.OrdinalIgnoreCase) && message.Contains("out", StringComparison.OrdinalIgnoreCase) ? "failed, timed out" : "failed";
}
